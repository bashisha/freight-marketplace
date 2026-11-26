import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { firstValueFrom, Observable } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { OrphanRow, PayoutRow, RefundRow, UnfinishedDispute } from '../../core/api.types';
import { eat, etb } from '../../core/format';
import { NoteDialogComponent, NoteDialogData } from './dialogs';

/** Money that needs a person: failed payouts to retry, refunds to make by hand, payments that fund no load. */
@Component({
  selector: 'adm-money',
  imports: [MatButtonModule, MatSnackBarModule, RouterLink],
  template: `
    <h1>Money</h1>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }

    @if (unfinished().length) {
      <h3 class="alert">Disputes decided, but the money didn't move ({{ unfinished().length }})</h3>
      <p class="muted">The decision was saved, then the release or refund failed. Finish runs it now (once, even if two people click).</p>
      <table class="dense">
        <thead><tr><th>Decided</th><th>Decision</th><th>Load now</th><th>Note</th><th></th></tr></thead>
        <tbody>
          @for (u of unfinished(); track u.id) {
            <tr><td>{{ eat(u.resolvedAt) }}</td>
              <td>{{ u.outcome === 'FullRelease' ? 'Release to the carrier' : 'Refund the shipper' }}</td>
              <td><a [routerLink]="['/loads', u.loadId]">{{ u.loadStatus }}</a></td><td>{{ u.resolutionNote ?? '' }}</td>
              <td><button mat-flat-button type="button" [disabled]="busy()" (click)="finish(u)">Finish</button></td></tr>
          }
        </tbody>
      </table>
    }

    <h3>Failed payouts ({{ failed().length }})</h3>
    <table class="dense">
      <thead><tr><th>Load</th><th>Carrier</th><th>Amount</th><th>Attempts</th><th>Last error</th><th></th></tr></thead>
      <tbody>
        @for (p of failed(); track p.id) {
          <tr><td><a [routerLink]="['/loads', p.loadId]">Open load</a></td><td>{{ p.carrier }}</td><td>{{ etb(p.amount) }}</td><td>{{ p.attempts }}</td>
            <td>{{ p.lastError ?? '' }}</td>
            <td><button mat-stroked-button type="button" [disabled]="busy()" (click)="retry(p)">Retry</button></td></tr>
        } @empty { <tr><td colspan="6" class="muted">None.</td></tr> }
      </tbody>
    </table>

    <h3>Refunds waiting to be made by hand ({{ refunds().length }})</h3>
    <p class="muted">Chapa couldn't refund these automatically. Send the money back (telebirr or bank), then record how.</p>
    <table class="dense">
      <thead><tr><th>Load</th><th>Amount</th><th>Payment reference</th><th>Why</th><th>Since</th><th></th></tr></thead>
      <tbody>
        @for (r of refunds(); track r.id) {
          <tr><td><a [routerLink]="['/loads', r.loadId]">Open load</a></td><td>{{ etb(r.amount) }}</td><td><code>{{ r.txRef }}</code></td>
            <td>{{ r.lastError ?? '' }}</td><td>{{ eat(r.createdAt) }}</td>
            <td><button mat-stroked-button type="button" (click)="markRefunded(r)">Mark refunded…</button></td></tr>
        } @empty { <tr><td colspan="6" class="muted">None.</td></tr> }
      </tbody>
    </table>

    <h3>Payments that fund no load ({{ orphans().length }})</h3>
    <p class="muted">A shipper paid a checkout that had expired or been replaced, or paid the wrong amount. Refund them in the Chapa dashboard, then mark it resolved.</p>
    <table class="dense">
      <thead><tr><th>Payment reference</th><th>Amount</th><th>Why</th><th>Load</th><th>Received</th><th></th></tr></thead>
      <tbody>
        @for (o of orphans(); track o.id) {
          <tr><td><code>{{ o.txRef }}</code></td><td>{{ etb(o.amount) }}</td><td>{{ o.reason === 'amount_mismatch' ? 'Wrong amount' : 'Expired or replaced checkout' }}</td>
            <td>@if (o.loadId) { <a [routerLink]="['/loads', o.loadId]">Open load</a> }</td><td>{{ eat(o.createdAt) }}</td>
            <td><button mat-stroked-button type="button" (click)="resolveOrphan(o)">Mark resolved…</button></td></tr>
        } @empty { <tr><td colspan="6" class="muted">None.</td></tr> }
      </tbody>
    </table>

    <h3>Recent payouts</h3>
    <table class="dense">
      <thead><tr><th>Created</th><th>Carrier</th><th>Amount</th><th>Status</th><th>Sent</th></tr></thead>
      <tbody>
        @for (p of payouts(); track p.id) {
          <tr><td>{{ eat(p.createdAt) }}</td><td>{{ p.carrier }}</td><td>{{ etb(p.amount) }}</td><td>{{ p.status }}</td><td>{{ eat(p.sentAt) }}</td></tr>
        } @empty { <tr><td colspan="5" class="muted">None.</td></tr> }
      </tbody>
    </table>
  `,
  styles: `
    table { border-collapse: collapse; margin-bottom: 8px; }
    th, td { text-align: left; padding: 5px 10px; border-bottom: 1px solid #eee; }
    .alert { color: #b3261e; }
  `,
})
export class MoneyPage {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  readonly eat = eat;
  readonly etb = etb;
  readonly failed = signal<PayoutRow[]>([]);
  readonly payouts = signal<PayoutRow[]>([]);
  readonly refunds = signal<RefundRow[]>([]);
  readonly orphans = signal<OrphanRow[]>([]);
  readonly unfinished = signal<UnfinishedDispute[]>([]);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  constructor() {
    void this.load();
  }

  async finish(u: UnfinishedDispute): Promise<void> {
    await this.act(this.api.finishDispute(u.id), u.outcome === 'FullRelease' ? 'Release sent' : 'Refund sent');
  }

  async retry(p: PayoutRow): Promise<void> {
    await this.act(this.api.retryPayout(p.id), 'Payout sent again');
  }

  async markRefunded(r: RefundRow): Promise<void> {
    const note = await this.askNote({ title: `Mark ${etb(r.amount)} refunded`, label: 'How was the money returned? (transfer reference, bank, date)', missing: 'Say how the refund was made.' });
    if (note) await this.act(this.api.markRefundDone(r.id, note), 'Refund recorded');
  }

  async resolveOrphan(o: OrphanRow): Promise<void> {
    const note = await this.askNote({ title: `Resolve payment ${o.txRef}`, label: 'How was the payment returned? (Chapa refund reference)', missing: 'Say how the payment was returned.' });
    if (note) await this.act(this.api.resolveOrphan(o.id, note), 'Marked resolved');
  }

  private askNote(data: NoteDialogData): Promise<string | undefined> {
    return firstValueFrom(this.dialog.open<NoteDialogComponent, NoteDialogData, string>(NoteDialogComponent, { data }).afterClosed());
  }

  private async act(call: Observable<void>, done: string): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(call, { defaultValue: undefined });
      this.snack.open(done, undefined, { duration: 2500 });
    } catch (e) {
      this.snack.open(ApiError.from(e).message, 'OK');
    } finally {
      this.busy.set(false);
      await this.load();
    }
  }

  private async load(): Promise<void> {
    try {
      const [failed, all, refunds, orphans, unfinished] = await Promise.all([
        firstValueFrom(this.api.payouts('Failed', { pageSize: 200 })), firstValueFrom(this.api.payouts(undefined, { pageSize: 50 })),
        firstValueFrom(this.api.refunds('PendingManual', { pageSize: 200 })), firstValueFrom(this.api.orphanedPayments()),
        firstValueFrom(this.api.unfinishedDisputes()),
      ]);
      this.unfinished.set(unfinished);
      this.failed.set(failed.items);
      this.payouts.set(all.items);
      this.refunds.set(refunds.items);
      this.orphans.set(orphans);
      this.error.set(null);
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }
}
