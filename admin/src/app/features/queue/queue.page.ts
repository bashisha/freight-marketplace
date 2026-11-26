import { Component, DestroyRef, inject } from '@angular/core';
import { MatTabsModule } from '@angular/material/tabs';
import { Router } from '@angular/router';

import { eat } from '../../core/format';
import { poll } from '../../core/poll';
import { QueueStore } from './queue.store';

export const DOCUMENT_TYPES = ['NationalId', 'DriverLicense', 'TruckRegistration', 'TruckInsurance', 'BusinessLicense'];

/** Everything waiting for verification, oldest first. Shared by the whole shift: the first person to act wins. */
@Component({
  selector: 'adm-queue',
  imports: [MatTabsModule],
  template: `
    <h1>Verification queue</h1>
    @if (store.error()) { <p class="error" role="alert">{{ store.error() }}</p> }
    <mat-tab-group animationDuration="0ms">
      <mat-tab [label]="'Documents (' + store.documents().length + ')'">
        <label class="filter">Type
          <select name="type" [value]="store.type()" (change)="filter($any($event.target).value)">
            <option value="">All</option>
            @for (t of types; track t) { <option [value]="t">{{ t }}</option> }
          </select>
        </label>
        <table class="dense">
          <thead><tr><th>Uploaded</th><th>Type</th><th>Person</th><th>Carrier</th><th>Truck</th><th>Expires</th></tr></thead>
          <tbody>
            @for (d of store.documents(); track d.id) {
              <tr class="row" tabindex="0" (click)="open('documents', d.id)" (keydown.enter)="open('documents', d.id)">
                <td>{{ eat(d.createdAt) }}</td><td>{{ d.type }}</td><td>{{ d.ownerName ?? '—' }} · {{ d.ownerPhone ?? '' }}</td>
                <td>{{ d.carrierName ?? '—' }}</td><td>{{ d.truckPlate ?? '—' }}</td><td>{{ d.expiresOn ?? '—' }}</td>
              </tr>
            } @empty {
              <tr><td colspan="6" class="muted">{{ store.loaded() ? 'Nothing waiting.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </mat-tab>
      <mat-tab [label]="'Payout accounts (' + store.payoutAccounts().length + ')'">
        <table class="dense">
          <thead><tr><th>Submitted</th><th>Carrier</th><th>Owner</th><th>Name on account</th><th>Type</th></tr></thead>
          <tbody>
            @for (a of store.payoutAccounts(); track a.id) {
              <tr class="row" tabindex="0" (click)="open('payout-accounts', a.id)" (keydown.enter)="open('payout-accounts', a.id)">
                <td>{{ eat(a.createdAt) }}</td><td>{{ a.carrierName }}</td><td>{{ a.ownerName ?? '—' }}</td><td>{{ a.accountName }}</td><td>{{ a.kind }}</td>
              </tr>
            } @empty {
              <tr><td colspan="5" class="muted">{{ store.loaded() ? 'Nothing waiting.' : 'Loading…' }}</td></tr>
            }
          </tbody>
        </table>
      </mat-tab>
    </mat-tab-group>
  `,
  styles: `
    .filter { display: inline-flex; gap: 8px; align-items: center; margin: 12px 0; }
    table { border-collapse: collapse; }
    th, td { text-align: left; padding: 6px 10px; border-bottom: 1px solid #eee; }
    tr.row { cursor: pointer; }
    tr.row:hover, tr.row:focus { background: #f3f6fc; outline: none; }
  `,
})
export class QueuePage {
  readonly store = inject(QueueStore);
  private readonly router = inject(Router);
  readonly types = DOCUMENT_TYPES;
  readonly eat = eat;

  constructor() {
    poll(() => void this.store.load(), inject(DestroyRef));
  }

  filter(type: string): void {
    this.store.type.set(type);
    void this.store.load();
  }

  open(kind: 'documents' | 'payout-accounts', id: string): void {
    void this.router.navigate(['/queue', kind, id]);
  }
}
