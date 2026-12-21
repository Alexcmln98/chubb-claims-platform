import { computed, DestroyRef, inject, Service, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, of, switchMap, timer } from 'rxjs';
import { ApiService } from './api.service';
import { AppNotification } from './models';

/**
 * Notifications are produced asynchronously by the backend's Kafka consumer, so they appear a moment
 * after the action that caused them. We poll every 10s. Trade-off: simple and proxy-friendly;
 * SSE/SignalR push is the next step (see docs).
 */
@Service({ autoProvided: false }) // provided by the Shell, lives as long as the signed-in session
export class NotificationService {
  private api = inject(ApiService);
  readonly items = signal<AppNotification[]>([]);
  readonly unread = computed(() => this.items().filter(n => !n.isRead).length);

  constructor() {
    timer(0, 10_000).pipe(
      switchMap(() => this.api.notifications().pipe(catchError(() => of(null)))),
      takeUntilDestroyed(inject(DestroyRef)),
    ).subscribe(list => { if (list) this.items.set(list); });
  }

  refreshSoon(): void {
    // the event goes outbox -> bus -> consumer, usually < 1s
    setTimeout(() => this.api.notifications().subscribe(l => this.items.set(l)), 1200);
  }

  markAllRead(): void {
    this.api.readAllNotifications().subscribe(() => this.items.update(l => l.map(n => ({ ...n, isRead: true }))));
  }
}
