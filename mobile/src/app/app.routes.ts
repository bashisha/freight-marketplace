import type { Routes } from '@angular/router';

import { authGuard } from './core/auth/auth.guard';

export const routes: Routes = [
  {
    path: 'auth',
    children: [
      { path: 'phone', loadComponent: () => import('./features/auth/phone.page').then((m) => m.PhonePage) },
      { path: 'code', loadComponent: () => import('./features/auth/code.page').then((m) => m.CodePage) },
      { path: '', redirectTo: 'phone', pathMatch: 'full' },
    ],
  },
  {
    // Replaced by the start screen (role areas) in Task 4.
    path: 'start',
    canActivate: [authGuard],
    loadComponent: () => import('./home/home.page').then((m) => m.HomePage),
  },
  { path: '', redirectTo: 'start', pathMatch: 'full' },
  { path: '**', redirectTo: 'start' },
];
