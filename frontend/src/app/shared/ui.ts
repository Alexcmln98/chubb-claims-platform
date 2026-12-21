import { Component, computed, input, Pipe, PipeTransform } from '@angular/core';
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

/**
 * Formats money as "MYR 60,000.00". Angular's built-in currency pipe with 'code' prints "MYR60,000.00"
 * (no space). Money is always shown WITH its currency - we never display a bare amount.
 */
@Pipe({ name: 'money' })
export class MoneyPipe implements PipeTransform {
  transform(value: number | null | undefined, currency: string, digits = 2): string {
    if (value === null || value === undefined) return '';
    const n = value.toLocaleString('en-US', { minimumFractionDigits: digits, maximumFractionDigits: digits });
    return `${currency} ${n}`;
  }
}
