import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { CurrencyPipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { ApiService } from '../../core/api.service';
import { errorMessage } from '../../core/http';
import { Policy } from '../../core/models';
import { newKey } from '../../shared/ui';

@Component({
  selector: 'app-new-claim',
  imports: [ReactiveFormsModule, CurrencyPipe],
  template: `
    <h2>Report an incident</h2>
    <form class="card form" [formGroup]="form" (ngSubmit)="submit()">
      <label>Policy
        <select formControlName="policyId">
          <option value="">Select a policy…</option>
          @for (p of policies(); track p.id) {
            <option [value]="p.id">{{ p.policyNumber }} - {{ p.productType }} - {{ p.insuredItem }}</option>
          }
        </select>
      </label>
      @if (selected(); as p) {
        <p class="muted small">Covered up to {{ p.sumInsured | currency: p.currency : 'code' }}, excess {{ p.excess | currency: p.currency : 'code' }}.</p>
      }
      <label>Date of incident <input type="date" formControlName="incidentDate" [max]="today" /></label>
      <label>Where did it happen? <input formControlName="incidentLocation" maxlength="200" /></label>
      <label>What happened? <textarea rows="5" formControlName="description" maxlength="4000"></textarea></label>
      <label>Estimated loss @if (selected(); as p) { ({{ p.currency }}) }
        <input type="number" min="1" step="0.01" formControlName="estimatedLoss" />
      </label>
      @if (error()) { <p class="error">{{ error() }}</p> }
      <button class="primary" [disabled]="form.invalid || busy()">{{ busy() ? 'Submitting…' : 'Submit claim' }}</button>
    </form>
  `,
})
export class NewClaim implements OnInit {
  private api = inject(ApiService);
  private router = inject(Router);
  private fb = inject(FormBuilder);

  today = new Date().toISOString().slice(0, 10);
  policies = signal<Policy[]>([]);
  busy = signal(false);
  error = signal('');
  /** One key per form instance: double-clicks and retries resolve to the same claim server-side. */
  private idempotencyKey = newKey();

  form = this.fb.nonNullable.group({
    policyId: ['', Validators.required],
    incidentDate: [this.today, Validators.required],
    incidentLocation: ['', [Validators.required, Validators.maxLength(200)]],
    description: ['', [Validators.required, Validators.maxLength(4000)]],
    estimatedLoss: [0, [Validators.required, Validators.min(1)]],
  });
  private policyId = toSignal(this.form.controls.policyId.valueChanges, { initialValue: '' });
  selected = computed(() => this.policies().find(p => p.id === this.policyId()));

  ngOnInit() {
    this.api.myPolicies().subscribe({ next: p => this.policies.set(p), error: e => this.error.set(errorMessage(e)) });
  }

  submit() {
    const p = this.selected();
    if (!p || this.form.invalid) return;
    this.busy.set(true);
    this.error.set('');
    const v = this.form.getRawValue();
    this.api.submitClaim({ ...v, type: p.productType }, this.idempotencyKey).subscribe({
      next: c => this.router.navigate(['/claimant/claims', c.id]),
      error: e => { this.error.set(errorMessage(e)); this.busy.set(false); },
    });
  }
}
