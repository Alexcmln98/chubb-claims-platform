import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { NotificationService } from '../core/notification.service';

/** Layout shared by both audiences. Navigation is the only thing that changes per role. */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, DatePipe],
  providers: [NotificationService], // lives as long as the signed-in session
  template: `
    <header class="topbar">
      <div class="brand">CHUBB <span>APAC Claims</span></div>
      <nav>
        @if (auth.hasRole('Claimant')) {
          <a routerLink="/claimant" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">My claims</a>
          <a routerLink="/claimant/new" routerLinkActive="active">Report an incident</a>
        } @else {
          <a routerLink="/staff" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }">Work queue</a>
          <a routerLink="/staff/dashboard" routerLinkActive="active">Workload &amp; exposure</a>
        }
      </nav>
      <div class="right">
        <button class="bell" (click)="toggle()" [attr.aria-label]="notes.unread() + ' unread notifications'">
          🔔 @if (notes.unread()) { <span class="count">{{ notes.unread() }}</span> }
        </button>
        <span class="who">{{ auth.user()?.displayName }} · {{ auth.user()?.role }}@if (auth.user()?.market) { · {{ auth.user()?.market }} }</span>
        <button class="link" (click)="auth.logout()">Sign out</button>
      </div>
      @if (open()) {
        <div class="panel">
          <div class="panel-head">
            <strong>Notifications</strong>
            <button class="link" (click)="notes.markAllRead()">Mark all read</button>
          </div>
          @for (n of notes.items(); track n.id) {
            <a class="note" [class.unread]="!n.isRead" (click)="go(n.claimId)">
              <div>{{ n.message }}</div>
              <small>{{ n.createdAt | date: 'd MMM, HH:mm' }}</small>
            </a>
          } @empty { <p class="muted pad">Nothing yet.</p> }
        </div>
      }
    </header>
    <main class="container"><router-outlet /></main>
  `,
})
export class Shell {
  auth = inject(AuthService);
  notes = inject(NotificationService);
  private router = inject(Router);
  open = signal(false);

  toggle() { this.open.update(v => !v); }
  go(claimId: string) {
    this.open.set(false);
    this.router.navigate([this.auth.isStaff() ? '/staff/claims' : '/claimant/claims', claimId]);
  }
}
