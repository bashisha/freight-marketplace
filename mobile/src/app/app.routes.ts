import type { Routes } from '@angular/router';

import { authGuard } from './core/auth/auth.guard';

const placeholder = () => import('./shared/placeholder.page').then((m) => m.PlaceholderPage);
const profile = () => import('./features/onboarding/profile.page').then((m) => m.ProfilePage);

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
    path: 'start',
    canActivate: [authGuard],
    loadComponent: () => import('./features/onboarding/welcome.page').then((m) => m.WelcomePage),
  },
  {
    // Shipper area
    path: 's',
    canActivate: [authGuard],
    loadComponent: () => import('./features/shipper/shipper.tabs').then((m) => m.ShipperTabs),
    children: [
      { path: 'loads', loadComponent: placeholder },
      { path: 'post', loadComponent: placeholder },
      { path: 'profile', loadComponent: profile },
      { path: '', redirectTo: 'loads', pathMatch: 'full' },
    ],
  },
  {
    // Carrier area
    path: 'c',
    canActivate: [authGuard],
    loadComponent: () => import('./features/carrier/carrier.tabs').then((m) => m.CarrierTabs),
    children: [
      { path: 'find', loadComponent: placeholder },
      { path: 'bids', loadComponent: placeholder },
      { path: 'setup', loadComponent: placeholder },
      { path: 'profile', loadComponent: profile },
      { path: '', redirectTo: 'find', pathMatch: 'full' },
    ],
  },
  { path: '', redirectTo: 'start', pathMatch: 'full' },
  { path: '**', redirectTo: 'start' },
];
