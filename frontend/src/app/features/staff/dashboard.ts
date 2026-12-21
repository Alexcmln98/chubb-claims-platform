import { MoneyPipe } from '../../shared/ui';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { DatePipe, KeyValuePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { ApiService } from '../../core/api.service';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/http';
import { Exposure, STATUS_LABEL, ClaimStatus, Workload } from '../../core/models';

/** Team workload + outstanding liability. Managers can switch market; handlers see their own. */
@Component({
  selector: 'app-dashboard',
  imports: [MoneyPipe, DatePipe, KeyValuePipe, FormsModule, RouterLink],
  template: `
    <div class="head">
      <h2>Workload &amp; exposure</h2>
      @if (auth.hasRole('Manager')) {
        <select [(ngModel)]="market" (change)="load()">
          <option value="">All markets</option>
          @for (m of markets; track m) { <option [value]="m">{{ m }}</option> }
        </select>
      }
    </div>
    @if (error()) { <p class="error">{{ error() }}</p> }

    @if (workload(); as w) {
      <div class="tiles">
        <div class="tile"><div class="value">{{ w.unassigned }}</div><div class="muted">Unassigned</div></div>
        <div class="tile" [class.alert]="w.slaBreaches > 0"><div class="value">{{ w.slaBreaches }}</div><div class="muted">SLA breaches (&gt;2d unassigned)</div></div>
        <div class="tile"><div class="value">{{ w.oldestUnassignedDays }}d</div><div class="muted">Oldest unassigned</div></div>
        <div class="tile"><div class="value">{{ openTotal() }}</div><div class="muted">Open claims</div></div>
      </div>

      <div class="grid2">
        <section class="card">
          <h3>Open claims by status</h3>
          @for (s of w.byStatus | keyvalue; track s.key) {
            <div class="bar-row"><span>{{ label(s.key) }}</span>
              <div class="bar"><div [style.width.%]="pct(s.value)"></div></div><span class="num">{{ s.value }}</span></div>
          }
        </section>
        <section class="card">
          <h3>Ageing (open claims)</h3>
          @for (a of w.ageing; track a.bucket) {
            <div class="bar-row"><span>{{ a.bucket }}</span>
              <div class="bar"><div [style.width.%]="pct(a.count)"></div></div><span class="num">{{ a.count }}</span></div>
          }
        </section>
      </div>

      <section class="card">
        <h3>Handler workload</h3>
        <table class="table">
          <thead><tr><th>Handler</th><th>Mkt</th><th class="num">Open</th><th class="num">In review</th><th class="num">Awaiting info</th>
            <th class="num">Approved, unpaid</th><th class="num">Oldest</th><th class="num">Reserve held</th><th class="num">Closed 30d</th><th class="num">Avg days to decision</th></tr></thead>
          <tbody>
            @for (h of w.handlers; track h.handlerId) {
              <tr><td>{{ h.handlerName }}</td><td>{{ h.market ?? '—' }}</td><td class="num">{{ h.open }}</td><td class="num">{{ h.inReview }}</td>
                <td class="num">{{ h.awaitingInformation }}</td><td class="num">{{ h.approvedUnpaid }}</td><td class="num">{{ h.oldestOpenDays }}d</td>
                <td class="num">@for (r of h.reserve; track r.currency) { <div>{{ r.amount | money: r.currency }}</div> }</td>
                <td class="num">{{ h.closedLast30Days }}</td><td class="num">{{ h.avgDaysToDecision ?? '—' }}</td></tr>
            } @empty { <tr><td colspan="10" class="muted">No assigned claims.</td></tr> }
          </tbody>
        </table>
      </section>
    }

    @if (exposure(); as x) {
      <section class="card">
        <h3>Outstanding liability <small class="muted">as at {{ x.asAt | date: 'd MMM y, HH:mm' }}</small></h3>
        <div class="tiles">
          @for (t of x.totalByCurrency; track t.currency) {
            <div class="tile"><div class="value">{{ t.amount | money: t.currency : 0 }}</div><div class="muted">{{ t.currency }} reserve</div></div>
          }
        </div>
        <p class="muted small">Shown per currency. Totals across markets need an FX rate source, which isn't in this build.</p>
        <table class="table">
          <thead><tr><th>Market</th><th>Line</th><th class="num">Open claims</th><th class="num">Outstanding reserve</th><th class="num">of which approved, unpaid</th></tr></thead>
          <tbody>
            @for (l of x.lines; track $index) {
              <tr><td>{{ l.market }}</td><td>{{ l.type }}</td><td class="num">{{ l.openClaims }}</td>
                <td class="num">{{ l.outstandingReserve | money: l.currency }}</td>
                <td class="num">{{ l.approvedUnpaid | money: l.currency }}</td></tr>
            }
          </tbody>
        </table>
        <h4>Largest open reserves</h4>
        <table class="table">
          @for (c of x.largestOpen; track c.id) {
            <tr><td><a [routerLink]="['/staff/claims', c.id]">{{ c.claimNumber }}</a></td><td>{{ c.claimantName }}</td>
              <td>{{ c.assignedHandlerName ?? 'Unassigned' }}</td><td class="num">{{ c.reserve | money: c.currency }}</td></tr>
          }
        </table>
      </section>
    }
  `,
})
export class Dashboard implements OnInit {
  private api = inject(ApiService);
  auth = inject(AuthService);
  markets = ['MY', 'SG', 'HK', 'TH', 'ID', 'PH'];
  market = '';
  workload = signal<Workload | null>(null);
  exposure = signal<Exposure | null>(null);
  error = signal('');
  openTotal = computed(() => Object.values(this.workload()?.byStatus ?? {}).reduce((a, b) => a + b, 0));

  ngOnInit() { this.load(); }

  load() {
    this.error.set('');
    forkJoin([this.api.workload(this.market), this.api.exposure(this.market)]).subscribe({
      next: ([w, x]) => { this.workload.set(w); this.exposure.set(x); },
      error: e => this.error.set(errorMessage(e)),
    });
  }

  label(s: string) { return STATUS_LABEL[s as ClaimStatus] ?? s; }
  pct(n: number) { return this.openTotal() ? (n / this.openTotal()) * 100 : 0; }
}
