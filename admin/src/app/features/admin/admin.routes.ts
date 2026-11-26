import { Routes } from '@angular/router';

import { roleGuard } from '../../core/guards';
import { AccountPage } from './account.page';
import { AuditPage } from './audit.page';
import { MoneyPage } from './money.page';
import { SettingsPage } from './settings.page';
import { StaffPage } from './staff.page';
import { TypesPage } from './types.page';

const admin = [roleGuard('Admin')];

export const adminRoutes: Routes = [
  { path: 'money', component: MoneyPage, canActivate: admin, title: 'Money · Freight staff' },
  { path: 'audit', component: AuditPage, canActivate: admin, title: 'Audit · Freight staff' },
  { path: 'settings', component: SettingsPage, canActivate: admin, title: 'Settings · Freight staff' },
  { path: 'settings/types', component: TypesPage, canActivate: admin, title: 'Types · Freight staff' },
  { path: 'staff', component: StaffPage, canActivate: admin, title: 'Staff · Freight staff' },
  { path: 'account', component: AccountPage, title: 'My account · Freight staff' },
];
