import { Component, inject, OnInit, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ApiService, ClaimQuery } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/http';
import { ClaimStatus, ClaimSummary, STATUS_LABEL } from '../../core/models';
import { MoneyPipe, StatusBadge } from '../../shared/ui';

/** The handler's work queue. Oldest first, so nothing silently breaches SLA at the bottom of an inbox. */
@Component({
  selector: 'app-queue',
  imports: [MoneyPipe, DatePipe, FormsModule, StatusBadge],
  template: `
    <div class="head"><h2>Work queue</h2><span class="muted">{{ total() }} claims</span></div>
    <div class="tabs">
      @for (t of tabs; track t.value) {
        <button [class.active]="q.scope === t.value" (click)="q.scope = t.value; reload()">{{ t.label }}</button>
      }
    </div>
    <div class="filters">
      <select [(ngModel)]="q.status" (change)="reload()">
        <option value="">Any open status</option>
        @for (s of statuses; track s) { <option [value]="s">{{ label[s] }}</option> }
      </select>
      @if (auth.hasRole('Manager')) {
        <select [(ngModel)]="q.market" (change)="reload()">
          <option value="">All markets</option>
          @for (m of markets; track m) { <option [value]="m">{{ m }}</option> }
        </select>
      }
      <input [(ngModel)]="q.search" (keyup.enter)="reload()" placeholder="Search claim no. or claimant" />
      <button (click)="reload()">Refresh</button>
    </div>
    @if (error()) { <p class="error">{{ error() }}</p> }
    <table class="table">
      <thead><tr><th>Claim</th><th>Status</th><th>Market</th><th>Claimant</th><th>Handler</th><th>Age</th><th class="num">Reserve</th></tr></thead>
      <tbody>
        @for (c of claims(); track c.id) {
          <tr class="clickable" (click)="open(c.id)" [class.breach]="c.status === 'Submitted' && c.ageDays > 2">
            <td><strong>{{ c.claimNumber }}</strong><div class="muted small">{{ c.type }} · {{ c.submittedAt | date: 'd MMM' }}</div></td>
            <td><app-status [status]="c.status" /></td>
            <td>{{ c.market }}</td>
            <td>{{ c.claimantName }}</td>
            <td>{{ c.assignedHandlerName ?? '—' }}</td>
            <td>{{ c.ageDays }}d</td>
            <td class="num">{{ c.reserve | money: c.currency }}</td>
          </tr>
        } @empty { <tr><td colspan="7" class="muted">Nothing here.</td></tr> }
      </tbody>
    </table>
    <p class="muted small">Rows in red: unassigned for more than 2 days (SLA breach).</p>
  `,
})
export class Queue implements OnInit {
  private api = inject(ApiService);
  private router = inject(Router);
  auth = inject(AuthService);

  tabs = [
    { value: 'unassigned' as const, label: 'Unassigned' },
    { value: 'mine' as const, label: 'Assigned to me' },
    { value: 'all' as const, label: 'All' },
  ];
  statuses: ClaimStatus[] = ['Submitted', 'InReview', 'AwaitingInformation', 'Approved', 'Rejected', 'Settled'];
  label = STATUS_LABEL;
  markets = ['MY', 'SG', 'HK', 'TH', 'ID', 'PH'];

  q: ClaimQuery = { scope: 'unassigned', status: '', market: '', search: '', pageSize: 100 };
  claims = signal<ClaimSummary[]>([]);
  total = signal(0);
  error = signal('');

  ngOnInit() { this.reload(); }

  reload() {
    this.error.set('');
    // default view = open work only; pick a status explicitly to see closed claims
    this.api.claims({ ...this.q, openOnly: !this.q.status }).subscribe({
      next: r => { this.claims.set(r.items); this.total.set(r.total); },
      error: e => this.error.set(errorMessage(e)),
    });
  }

  open(id: string) { this.router.navigate(['/staff/claims', id]); }
}
