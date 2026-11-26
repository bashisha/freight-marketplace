import { Routes } from '@angular/router';

import { authGuard, roleGuard } from './core/guards';
import { LoginPage } from './features/auth/login.page';
import { SetupPage } from './features/auth/setup.page';
import { PlaceholderPage } from './features/placeholder/placeholder.page';
import { ShellComponent } from './shell/shell.component';

const admin = [roleGuard('Admin')];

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
      { path: 'loads', component: PlaceholderPage, data: { title: 'Loads' }, title: 'Loads · Freight staff' },
      { path: 'people', component: PlaceholderPage, data: { title: 'Users & carriers' }, title: 'People · Freight staff' },
      { path: 'account', component: PlaceholderPage, data: { title: 'My account' }, title: 'Account · Freight staff' },
      { path: 'money', component: PlaceholderPage, canActivate: admin, data: { title: 'Money' }, title: 'Money · Freight staff' },
      { path: 'audit', component: PlaceholderPage, canActivate: admin, data: { title: 'Audit log' }, title: 'Audit · Freight staff' },
      { path: 'settings', component: PlaceholderPage, canActivate: admin, data: { title: 'Settings' }, title: 'Settings · Freight staff' },
      { path: 'staff', component: PlaceholderPage, canActivate: admin, data: { title: 'Staff' }, title: 'Staff · Freight staff' },
    ],
  },
  { path: '**', redirectTo: '' },
];
