import { Routes } from '@angular/router';

import { DocumentReviewPage } from './document-review.page';
import { PayoutAccountReviewPage } from './payout-account-review.page';
import { QueuePage } from './queue.page';

export const queueRoutes: Routes = [
  { path: 'queue', component: QueuePage, title: 'Queue · Freight staff' },
  { path: 'queue/documents/:id', component: DocumentReviewPage, title: 'Document · Freight staff' },
  { path: 'queue/payout-accounts/:id', component: PayoutAccountReviewPage, title: 'Payout account · Freight staff' },
];
