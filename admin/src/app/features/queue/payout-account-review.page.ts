import { Component, effect, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatSnackBarModule } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';

import { QueuePayoutAccount } from '../../core/api.types';
import { eat } from '../../core/format';
import { PAYOUT_REASONS } from './reject-dialog.component';
import { ReviewBase } from './review-base';

/** A payout account: the name on the account must match the verified owner or business before any money goes there. */
@Component({
  selector: 'adm-payout-account-review',
  imports: [MatButtonModule, MatSnackBarModule, RouterLink],
  template: `
    <p><a routerLink="/queue">← Queue</a></p>
    @if (item(); as a) {
      <h1>Payout account · {{ a.carrierName }}</h1>
      @if (handledMessage()) {
        <p class="banner" role="status">{{ handledMessage() }}</p>
      } @else if (store.loaded() && !stillWaiting) {
        <p class="banner" role="status">This account is no longer waiting. Someone else handled it.</p>
      }
      <table class="compare">
        <tr><th>Name on the account</th><td class="strong">{{ a.accountName }}</td></tr>
        <tr><th>Verified owner</th><td>{{ a.ownerName ?? '—' }}</td></tr>
        <tr><th>Business</th><td>{{ a.carrierName }}</td></tr>
      </table>
      <dl>
        <dt>Type</dt><dd>{{ a.kind }}</dd>
        @if (a.bankCode) { <dt>Bank code</dt><dd>{{ a.bankCode }}</dd> }
        <dt>Account number</dt><dd><code>{{ a.accountNumber }}</code></dd>
        <dt>Owner phone</dt><dd>{{ a.ownerPhone ?? '—' }}</dd>
        <dt>Submitted</dt><dd>{{ eat(a.createdAt) }}</dd>
      </dl>
      <p class="muted">Approve only if the name on the account matches the verified owner or the business.</p>
      @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
      <div class="actions">
        <button mat-flat-button type="button" [disabled]="busy() || !!handledMessage() || !stillWaiting" (click)="approve()">Approve</button>
        <button mat-stroked-button color="warn" type="button" [disabled]="busy() || !!handledMessage() || !stillWaiting" (click)="reject()">Reject</button>
        <button mat-button type="button" (click)="next(1)">Next</button>
      </div>
    } @else if (store.loaded()) {
      <p>This payout account is no longer in the queue.</p>
    } @else {
      <p class="muted">Loading…</p>
    }
  `,
  styles: `
    .compare { border-collapse: collapse; margin-bottom: 16px; }
    .compare th { text-align: left; font-weight: normal; color: #5f6368; padding: 4px 16px 4px 0; }
    .compare .strong { font-weight: 600; font-size: 16px; }
    dl { display: grid; grid-template-columns: max-content 1fr; gap: 4px 12px; }
    dt { color: #5f6368; }
    .actions { display: flex; gap: 8px; margin-top: 16px; }
    .banner { background: #fff4e5; padding: 8px 12px; border-radius: 4px; }
  `,
})
export class PayoutAccountReviewPage extends ReviewBase {
  protected readonly kind = 'payoutAccounts' as const;
  protected readonly path = '/queue/payout-accounts';
  protected readonly rejectData = { title: 'Reject payout account', confirm: 'Reject payout account', reasons: PAYOUT_REASONS };
  readonly eat = eat;
  readonly item = signal<QueuePayoutAccount | undefined>(undefined);

  constructor() {
    super();
    effect(() => {
      this.id();
      untracked(() => {
        this.resetForItem();
        this.item.set(undefined);
      });
    });
    effect(() => {
      const found = this.store.find('payoutAccounts', this.id());
      if (found) untracked(() => this.item.set(found));
    });
  }

  protected approveCall(id: string) { return this.api.approvePayoutAccount(id); }
  protected rejectCall(id: string, reason: string) { return this.api.rejectPayoutAccount(id, reason); }
}
