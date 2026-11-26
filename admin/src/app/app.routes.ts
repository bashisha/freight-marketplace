import { Routes } from '@angular/router';

import { authGuard } from './core/guards';
import { LoginPage } from './features/auth/login.page';
import { SetupPage } from './features/auth/setup.page';
import { ShellComponent } from './shell/shell.component';

/** Feature areas load on demand; Admin-only areas are guarded in admin.routes (and refused by the API regardless). */
export const routes: Routes = [
  { path: 'login', component: LoginPage, title: 'Sign in · Freight staff' },
  { path: 'setup', component: SetupPage, title: 'Set up · Freight staff' },
  {
    path: '',
    component: ShellComponent,
    canActivate: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'queue' },
      { path: '', loadChildren: () => import('./features/queue/queue.routes').then((m) => m.queueRoutes) },
      { path: '', loadChildren: () => import('./features/disputes/disputes.routes').then((m) => m.disputeRoutes) },
      { path: '', loadChildren: () => import('./features/lookup/lookup.routes').then((m) => m.lookupRoutes) },
      { path: '', loadChildren: () => import('./features/admin/admin.routes').then((m) => m.adminRoutes) },
    ],
  },
  { path: '**', redirectTo: '' },
];
