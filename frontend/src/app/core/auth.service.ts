import { computed, inject, Service, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { LoginResponse, User, UserRole } from './models';

const STORAGE_KEY = 'claims.session';

/**
 * Holds the signed-in user as a signal. The role decides which lazy-loaded area of the app
 * the user can enter - but the backend enforces every rule again; the UI is never the security boundary.
 */
@Service()
export class AuthService {
  private http = inject(HttpClient);
  private router = inject(Router);

  private session = signal<LoginResponse | null>(this.restore());
  readonly user = computed(() => this.session()?.user ?? null);
  readonly token = computed(() => this.session()?.token ?? null);
  readonly isStaff = computed(() => this.hasRole('Handler', 'Manager'));

  hasRole(...roles: UserRole[]): boolean {
    const u = this.user();
    return !!u && roles.includes(u.role);
  }

  async login(email: string, password: string): Promise<void> {
    const res = await firstValueFrom(this.http.post<LoginResponse>('/api/auth/login', { email, password }));
    // sessionStorage: survives refresh, not shared across tabs/closed browser. Production: OIDC (Entra) with httpOnly cookies / MSAL.
    sessionStorage.setItem(STORAGE_KEY, JSON.stringify(res));
    this.session.set(res);
    await this.router.navigateByUrl(this.homeUrl());
  }

  logout(): void {
    sessionStorage.removeItem(STORAGE_KEY);
    this.session.set(null);
    this.router.navigateByUrl('/login');
  }

  homeUrl(): string {
    const u = this.user();
    if (!u) return '/login';
    return u.role === 'Claimant' ? '/claimant' : '/staff';
  }

  private restore(): LoginResponse | null {
    try {
      const raw = sessionStorage.getItem(STORAGE_KEY);
      if (!raw) return null;
      const s = JSON.parse(raw) as LoginResponse;
      return new Date(s.expiresAt) > new Date() ? s : null;
    } catch {
      return null;
    }
  }
}
