import { Routes } from '@angular/router';

import { DisputeDetailPage } from './dispute-detail.page';
import { DisputesPage } from './disputes.page';

export const disputeRoutes: Routes = [
  { path: 'disputes', component: DisputesPage, title: 'Disputes · Freight staff' },
  { path: 'disputes/:id', component: DisputeDetailPage, title: 'Dispute · Freight staff' },
];
