import type { Routes } from '@angular/router';

import { authGuard } from './core/auth/auth.guard';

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
      { path: 'loads', loadComponent: () => import('./features/shipper/my-loads.page').then((m) => m.MyLoadsPage) },
      { path: 'post', loadComponent: () => import('./features/shipper/post-load.page').then((m) => m.PostLoadPage) },
      { path: 'load/:id', loadComponent: () => import('./features/shipper/load-detail.page').then((m) => m.LoadDetailPage) },
      { path: 'load/:id/bids', loadComponent: () => import('./features/shipper/bids.page').then((m) => m.BidsPage) },
      { path: 'load/:id/dispute', loadComponent: () => import('./shared/dispute/dispute.page').then((m) => m.DisputePage) },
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
      { path: 'find', loadComponent: () => import('./features/carrier/find-loads.page').then((m) => m.FindLoadsPage) },
      { path: 'bids', loadComponent: () => import('./features/carrier/my-bids.page').then((m) => m.MyBidsPage) },
      { path: 'load/:id', loadComponent: () => import('./features/carrier/load-for-carrier.page').then((m) => m.LoadForCarrierPage) },
      { path: 'job/:id', loadComponent: () => import('./features/carrier/job.page').then((m) => m.JobPage) },
      { path: 'job/:id/deliver', loadComponent: () => import('./features/carrier/deliver.page').then((m) => m.DeliverPage) },
      { path: 'job/:id/dispute', loadComponent: () => import('./shared/dispute/dispute.page').then((m) => m.DisputePage) },
      { path: 'setup', loadComponent: () => import('./features/carrier/setup.page').then((m) => m.SetupPage) },
      { path: 'trucks', loadComponent: () => import('./features/carrier/trucks.page').then((m) => m.TrucksPage) },
      { path: 'documents', loadComponent: () => import('./features/carrier/documents.page').then((m) => m.DocumentsPage) },
      { path: 'drivers', loadComponent: () => import('./features/carrier/drivers.page').then((m) => m.DriversPage) },
      { path: 'payout', loadComponent: () => import('./features/carrier/payout-account.page').then((m) => m.PayoutAccountPage) },
      { path: 'profile', loadComponent: profile },
      { path: '', redirectTo: 'find', pathMatch: 'full' },
    ],
  },
  { path: '', redirectTo: 'start', pathMatch: 'full' },
  { path: '**', redirectTo: 'start' },
];
