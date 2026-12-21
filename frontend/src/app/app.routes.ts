import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { AuthService } from './core/auth.service';
import { roleGuard } from './core/http';
import { Shell } from './shared/shell';

/**
 * One Angular app, two audiences:
 *  - /claimant/** and /staff/** are separate lazy-loaded bundles.
 *  - canMatch + roleGuard means a claimant's browser never even downloads the staff bundle.
 *  - Shared pieces (auth, API client, claim detail view, layout) live in core/ and shared/.
 */
export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./features/login/login').then(m => m.Login) },
  {
    path: '',
    component: Shell,
    canMatch: [roleGuard('Claimant', 'Handler', 'Manager')],
    children: [
      {
        path: 'claimant',
        canMatch: [roleGuard('Claimant')],
        loadChildren: () => import('./features/claimant/claimant.routes').then(m => m.CLAIMANT_ROUTES),
      },
      {
        path: 'staff',
        canMatch: [roleGuard('Handler', 'Manager')],
        loadChildren: () => import('./features/staff/staff.routes').then(m => m.STAFF_ROUTES),
      },
      { path: '', pathMatch: 'full', redirectTo: () => inject(AuthService).homeUrl() },
    ],
  },
  { path: '**', redirectTo: 'login' },
];
