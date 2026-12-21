import { Component } from '@angular/core';
import { Routes } from '@angular/router';

/** Temporary placeholder - replaced in Step 10. */
@Component({ template: `<h2>Work queue</h2><p class="muted">Coming in Step 10.</p>` })
class StaffHome {}

export const STAFF_ROUTES: Routes = [
  { path: '', component: StaffHome },
];
