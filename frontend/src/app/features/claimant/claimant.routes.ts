import { Routes } from '@angular/router';

export const CLAIMANT_ROUTES: Routes = [
  { path: '', loadComponent: () => import('./my-claims').then(m => m.MyClaims) },
  { path: 'new', loadComponent: () => import('./new-claim').then(m => m.NewClaim) },
  { path: 'claims/:id', loadComponent: () => import('../../shared/claim-page').then(m => m.ClaimPage) },
];
