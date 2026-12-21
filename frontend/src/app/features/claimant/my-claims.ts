import { Component, inject, OnInit, signal } from '@angular/core';
import { CurrencyPipe, DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { errorMessage } from '../../core/http';
import { ClaimSummary } from '../../core/models';
import { StatusBadge } from '../../shared/ui';

@Component({
  selector: 'app-my-claims',
  imports: [CurrencyPipe, DatePipe, RouterLink, StatusBadge],
  template: `
    <div class="head">
      <h2>My claims</h2>
      <a routerLink="/claimant/new" class="button primary">Report an incident</a>
    </div>
    @if (error()) { <p class="error">{{ error() }}</p> }
    @for (c of claims(); track c.id) {
      <a class="card claim-card" [routerLink]="['/claimant/claims', c.id]" [class.attention]="c.hasOpenInfoRequest">
        <div>
          <strong>{{ c.claimNumber }}</strong> <app-status [status]="c.status" />
          <div class="muted">{{ c.type }} · incident {{ c.incidentDate | date: 'd MMM y' }} · submitted {{ c.submittedAt | date: 'd MMM y' }}</div>
        </div>
        <div class="right-text">
          {{ c.estimatedLoss | currency: c.currency : 'code' }}
          @if (c.hasOpenInfoRequest) { <div class="attention-text">Action needed: we need more information</div> }
        </div>
      </a>
    } @empty {
      @if (loaded()) { <p class="muted">You have no claims yet.</p> }
    }
  `,
})
export class MyClaims implements OnInit {
  private api = inject(ApiService);
  claims = signal<ClaimSummary[]>([]);
  loaded = signal(false);
  error = signal('');

  ngOnInit() {
    this.api.claims({ pageSize: 100 }).subscribe({
      next: r => { this.claims.set(r.items); this.loaded.set(true); },
      error: e => this.error.set(errorMessage(e)),
    });
  }
}
