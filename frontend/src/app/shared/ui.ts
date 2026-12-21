import { Component, computed, input } from '@angular/core';
import { ClaimStatus, STATUS_LABEL } from '../core/models';

@Component({
  selector: 'app-status',
  template: `<span class="badge" [class]="'badge s-' + status()">{{ label() }}</span>`,
})
export class StatusBadge {
  status = input.required<ClaimStatus>();
  label = computed(() => STATUS_LABEL[this.status()]);
}

/** Generates an idempotency key for a form submission. */
export function newKey(): string {
  return crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(36).slice(2)}`;
}
