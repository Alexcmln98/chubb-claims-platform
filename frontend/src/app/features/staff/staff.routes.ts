import { Routes } from '@angular/router';

export const STAFF_ROUTES: Routes = [
  { path: '', loadComponent: () => import('./queue').then(m => m.Queue) },
  { path: 'dashboard', loadComponent: () => import('./dashboard').then(m => m.Dashboard) },
  { path: 'claims/:id', loadComponent: () => import('../../shared/claim-page').then(m => m.ClaimPage) },
];
