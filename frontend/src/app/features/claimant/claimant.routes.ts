import { Component } from '@angular/core';
import { Routes } from '@angular/router';

/** Temporary placeholder - replaced in Step 9b. */
@Component({ template: `<h2>My claims</h2><p class="muted">Coming in Step 9b.</p>` })
class ClaimantHome {}

export const CLAIMANT_ROUTES: Routes = [
  { path: '', component: ClaimantHome },
];
