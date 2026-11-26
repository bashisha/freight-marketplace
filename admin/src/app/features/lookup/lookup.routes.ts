import { Routes } from '@angular/router';

import { CarrierDetailPage } from './carrier-detail.page';
import { LoadDetailPage } from './load-detail.page';
import { LoadsPage } from './loads.page';
import { PeoplePage } from './people.page';
import { UserDetailPage } from './user-detail.page';

export const lookupRoutes: Routes = [
  { path: 'loads', component: LoadsPage, title: 'Loads · Freight staff' },
  { path: 'loads/:id', component: LoadDetailPage, title: 'Load · Freight staff' },
  { path: 'people', component: PeoplePage, title: 'Users & carriers · Freight staff' },
  { path: 'people/users/:id', component: UserDetailPage, title: 'Person · Freight staff' },
  { path: 'people/carriers/:id', component: CarrierDetailPage, title: 'Carrier · Freight staff' },
];
