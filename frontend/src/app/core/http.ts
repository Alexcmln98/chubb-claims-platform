import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanMatchFn, Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from './auth.service';
import { ProblemDetails, UserRole } from './models';

/** Adds the bearer token; on 401 the session is gone, so send the user back to login. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const token = auth.token();
  const authed = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;
  return next(authed).pipe(
    catchError((err: HttpErrorResponse) => {
      if (err.status === 401 && !req.url.endsWith('/auth/login')) auth.logout();
      return throwError(() => err);
    }),
  );
};

/** Route guard: only users with one of these roles can even load the feature bundle. */
export const roleGuard = (...roles: UserRole[]): CanMatchFn => () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.user()) return router.parseUrl('/login');
  return auth.hasRole(...roles) ? true : router.parseUrl(auth.homeUrl());
};

/** Pull a human-readable message out of an API error (ProblemDetails or validation errors). */
export function errorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    const p = err.error as ProblemDetails | null;
    if (p?.errors) return Object.values(p.errors).flat().join(' ');
    if (p?.title) return p.title;
    if (err.status === 0) return 'Cannot reach the server. Is the API running?';
    return `${err.status} ${err.statusText}`;
  }
  return String(err);
}
