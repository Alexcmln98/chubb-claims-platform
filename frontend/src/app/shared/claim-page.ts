import { Component, computed, inject, input, OnChanges, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { errorMessage } from '../core/http';
import { ClaimAction, ClaimDetail, Handler } from '../core/models';
import { NotificationService } from '../core/notification.service';
import { MoneyPipe, StatusBadge } from './ui';

/**
 * One claim page for both audiences. What you can DO is driven entirely by `allowedActions`
 * from the API - the UI doesn't re-implement the state machine. Staff-only fields (reserve,
 * internal notes) simply arrive as null for claimants.
 */
@Component({
  selector: 'app-claim-page',
  imports: [MoneyPipe, DatePipe, FormsModule, RouterLink, StatusBadge],
  template: `
    <a [routerLink]="backLink()" class="link">← Back</a>
    @if (error()) { <p class="error">{{ error() }} <button class="link" (click)="load()">Reload</button></p> }
    @if (claim(); as c) {
      <div class="head">
        <div>
          <h2>{{ c.claimNumber }} <app-status [status]="c.status" /></h2>
          <p class="muted">{{ c.type }} · Policy {{ c.policyNumber }} · {{ c.market }} · Claimant: {{ c.claimantName }}</p>
        </div>
        <div class="muted right-text">
          Handler: <strong>{{ c.assignedHandlerName ?? 'Unassigned' }}</strong><br />
          Last updated {{ c.updatedAt | date: 'd MMM y, HH:mm' }}
        </div>
      </div>

      <div class="grid2">
        <section class="card">
          <h3>Incident</h3>
          <dl>
            <dt>Date</dt><dd>{{ c.incidentDate | date: 'd MMM y' }}</dd>
            <dt>Location</dt><dd>{{ c.incidentLocation }}</dd>
            <dt>What happened</dt><dd>{{ c.description }}</dd>
            <dt>Estimated loss</dt><dd>{{ c.estimatedLoss | money: c.currency }}</dd>
          </dl>
        </section>
        <section class="card">
          <h3>Financials</h3>
          <dl>
            <dt>Sum insured</dt><dd>{{ c.sumInsured | money: c.currency }}</dd>
            <dt>Excess</dt><dd>{{ c.excess | money: c.currency }}</dd>
            @if (c.reserve !== null) { <dt>Reserve (outstanding)</dt><dd><strong>{{ c.reserve | money: c.currency }}</strong></dd> }
            @if (c.approvedAmount !== null) { <dt>Approved</dt><dd>{{ c.approvedAmount | money: c.currency }}</dd> }
            @if (c.paidAmount !== null) { <dt>Paid</dt><dd>{{ c.paidAmount | money: c.currency }} (ref {{ c.paymentReference }})</dd> }
            @if (c.decisionReason) { <dt>Decision note</dt><dd>{{ c.decisionReason }}</dd> }
          </dl>
        </section>
      </div>

      @if (c.informationRequests.length) {
        <section class="card">
          <h3>Information requests</h3>
          @for (r of c.informationRequests; track r.id) {
            <div class="inforeq" [class.open]="!r.respondedAt">
              <p><strong>Q:</strong> {{ r.question }} <small class="muted">({{ r.requestedAt | date: 'd MMM, HH:mm' }})</small></p>
              @if (r.response) {
                <p><strong>A:</strong> {{ r.response }} <small class="muted">({{ r.respondedAt | date: 'd MMM, HH:mm' }})</small></p>
              } @else if (can('respond')) {
                <textarea [(ngModel)]="form.response" rows="3" placeholder="Your answer…"></textarea>
                <button class="primary" [disabled]="busy() || !form.response.trim()"
                        (click)="run(api.respond(c.id, r.id, form.response))">Send response</button>
              } @else { <p class="muted">Waiting for claimant.</p> }
            </div>
          }
        </section>
      }

      @if (staffActions().length) {
        <section class="card actions">
          <h3>Actions</h3>
          @if (can('pickup')) {
            <button class="primary" [disabled]="busy()" (click)="run(api.assign(c.id))">Pick up this claim</button>
          }
          @if (can('assign')) {
            <div class="row">
              <select [(ngModel)]="form.handlerId">
                <option value="">Assign to…</option>
                @for (h of handlers(); track h.id) {
                  <option [value]="h.id">{{ h.displayName }} ({{ h.market ?? 'Regional' }}, {{ h.openClaims }} open)</option>
                }
              </select>
              <button [disabled]="busy() || !form.handlerId" (click)="run(api.assign(c.id, form.handlerId))">Assign</button>
            </div>
          }
          @if (can('setReserve')) {
            <div class="row">
              <input type="number" min="0" [(ngModel)]="form.reserve" placeholder="Reserve amount" />
              <input [(ngModel)]="form.reserveReason" placeholder="Reason (internal)" />
              <button [disabled]="busy() || form.reserve === null" (click)="run(api.setReserve(c.id, form.reserve!, form.reserveReason))">Update reserve</button>
            </div>
          }
          @if (can('requestInfo')) {
            <div class="row">
              <input class="grow" [(ngModel)]="form.question" placeholder="What do you need from the claimant?" />
              <button [disabled]="busy() || !form.question.trim()" (click)="run(api.requestInfo(c.id, form.question))">Request information</button>
            </div>
          }
          @if (can('approve')) {
            <div class="row">
              <input type="number" min="0" [(ngModel)]="form.amount" placeholder="Approved amount" />
              <input class="grow" [(ngModel)]="form.note" placeholder="Note to claimant (optional)" />
              <button class="ok" [disabled]="busy() || !form.amount" (click)="run(api.approve(c.id, form.amount!, form.note))">Approve</button>
            </div>
            <p class="muted small">Your authority limit: {{ auth.user()?.authorityLimit | money: c.currency }}</p>
          }
          @if (can('reject')) {
            <div class="row">
              <input class="grow" [(ngModel)]="form.reason" placeholder="Reason for declining (sent to claimant)" />
              <button class="danger" [disabled]="busy() || !form.reason.trim()" (click)="run(api.reject(c.id, form.reason))">Reject</button>
            </div>
          }
          @if (can('settle')) {
            <div class="row">
              <input class="grow" [(ngModel)]="form.paymentRef" placeholder="Payment reference" />
              <button class="ok" [disabled]="busy() || !form.paymentRef.trim()" (click)="run(api.settle(c.id, form.paymentRef))">Mark as settled</button>
            </div>
          }
          @if (actionError()) { <p class="error">{{ actionError() }}</p> }
        </section>
      }

      <section class="card">
        <h3>Timeline</h3>
        <ul class="timeline">
          @for (a of c.activity; track $index) {
            <li><span class="muted">{{ a.at | date: 'd MMM y, HH:mm' }}</span> <strong>{{ a.action }}</strong> by {{ a.actorName }}
              @if (a.detail) { <div class="muted">{{ a.detail }}</div> }</li>
          }
        </ul>
      </section>
    } @else if (!error()) { <p class="muted">Loading…</p> }
  `,
})
export class ClaimPage implements OnChanges {
  id = input.required<string>(); // from route param via withComponentInputBinding
  api = inject(ApiService);
  auth = inject(AuthService);
  private notes = inject(NotificationService, { optional: true });

  claim = signal<ClaimDetail | null>(null);
  handlers = signal<Handler[]>([]);
  busy = signal(false);
  error = signal('');
  actionError = signal('');
  form = this.emptyForm();

  staffActions = computed(() => (this.claim()?.allowedActions ?? []).filter(a => a !== 'respond'));
  backLink = computed(() => (this.auth.isStaff() ? '/staff' : '/claimant'));

  ngOnChanges() { this.load(); }

  can(a: ClaimAction) { return this.claim()?.allowedActions.includes(a) ?? false; }

  load() {
    this.error.set('');
    this.api.claim(this.id()).subscribe({
      next: c => {
        this.claim.set(c);
        this.form.amount ??= c.reserve;
        if (c.allowedActions.includes('assign') && !this.handlers().length) this.api.handlers().subscribe(h => this.handlers.set(h));
      },
      error: e => this.error.set(errorMessage(e)),
    });
  }

  /** Every action returns the fresh claim, so the page re-renders from server truth. */
  run(call: Observable<ClaimDetail>) {
    this.busy.set(true);
    this.actionError.set('');
    call.subscribe({
      next: c => { this.claim.set(c); this.form = this.emptyForm(); this.busy.set(false); this.notes?.refreshSoon(); },
      error: e => {
        this.actionError.set(errorMessage(e));
        this.busy.set(false);
                // 409 = concurrent edit, 422 = rule broken (often because the claim moved on) -> show the latest state
        if (e?.status === 409 || e?.status === 422) this.load();
      },
    });
  }

  private emptyForm() {
    return {
      response: '', handlerId: '', reserve: null as number | null, reserveReason: '', question: '',
      amount: null as number | null, note: '', reason: '', paymentRef: '',
    };
  }
}
