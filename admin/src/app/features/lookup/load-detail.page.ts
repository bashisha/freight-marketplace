import { JsonPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom, map } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { AdminLoadDetail } from '../../core/api.types';
import { eat, etb } from '../../core/format';

/** A load's whole history, including every bid (staff only), every payment and every money movement. */
@Component({
  selector: 'adm-load-detail',
  imports: [RouterLink, JsonPipe],
  template: `
    <p><a routerLink="/loads">← Loads</a></p>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (d(); as d) {
      <h1>{{ d.load.pickupLandmark }} → {{ d.load.dropoffLandmark }} · {{ d.load.status }}</h1>
      <dl>
        <dt>Load id</dt><dd><code>{{ d.load.id }}</code></dd>
        <dt>Cargo</dt><dd>{{ d.load.cargoTypeCode }} · {{ d.load.weightTonnes }} t · {{ d.load.requiredTruckTypeCode }}</dd>
        <dt>Distance</dt><dd>{{ d.load.distanceKm }} km</dd>
        <dt>Pickup window</dt><dd>{{ eat(d.load.pickupWindowStart) }} – {{ eat(d.load.pickupWindowEnd) }}</dd>
        <dt>Bids close</dt><dd>{{ eat(d.load.bidDeadline) }}</dd>
        <dt>Target price</dt><dd>{{ d.load.targetPrice === null ? 'None' : etb(d.load.targetPrice) }}</dd>
        @if (d.lockedRates['lockedCommissionPercent'] !== null && d.lockedRates['lockedCommissionPercent'] !== undefined) {
          <dt>Commission (locked at award)</dt><dd>{{ d.lockedRates['lockedCommissionPercent'] }}%</dd>
        }
      </dl>

      <h3>Bids ({{ d.bids.length }})</h3>
      <table class="dense">
        <thead><tr><th>Placed</th><th>Carrier</th><th>Truck</th><th>Amount</th><th>Status</th><th>Note</th></tr></thead>
        <tbody>
          @for (b of d.bids; track b.id) {
            <tr class="bid"><td>{{ eat(b.createdAt) }}</td><td>{{ b.carrier }}</td><td>{{ b.truck }}</td><td>{{ etb(b.amount) }}</td><td>{{ b.status }}</td><td>{{ b.note ?? '' }}</td></tr>
          } @empty { <tr><td colspan="6" class="muted">No bids.</td></tr> }
        </tbody>
      </table>

      <h3>Payments</h3>
      <table class="dense">
        <thead><tr><th>When</th><th>Reference</th><th>Amount</th><th>Status</th><th>Chapa reference</th></tr></thead>
        <tbody>
          @for (p of d.payments; track p.txRef) {
            <tr><td>{{ eat(p.createdAt) }}</td><td><code>{{ p.txRef }}</code></td><td>{{ etb(p.amount) }}</td><td>{{ p.status }}</td><td>{{ p.providerRef ?? '—' }}</td></tr>
          } @empty { <tr><td colspan="5" class="muted">None.</td></tr> }
        </tbody>
      </table>

      <h3>Money movements (ledger)</h3>
      <table class="dense">
        <thead><tr><th>When</th><th>Type</th><th>Amount</th><th>Reference</th></tr></thead>
        <tbody>
          @for (e of d.ledger; track $index) {
            <tr><td>{{ eat(e.createdAt) }}</td><td>{{ e.type }}</td><td>{{ etb(e.amount) }}</td><td>{{ e.externalRef ?? '' }}</td></tr>
          } @empty { <tr><td colspan="4" class="muted">None.</td></tr> }
        </tbody>
      </table>

      @if (d.payouts.length) { <h3>Payouts</h3><pre>{{ d.payouts | json }}</pre> }
      @if (d.refunds.length) { <h3>Refunds</h3><pre>{{ d.refunds | json }}</pre> }
      @if (d.disputes.length) {
        <h3>Disputes</h3>
        @for (x of d.disputes; track $index) { <p><a [routerLink]="['/disputes', x['id']]">Dispute {{ x['status'] }} · {{ x['reason'] }}</a></p> }
      }
      @if (d.checkpoints.length) {
        <h3>Pickup and delivery</h3>
        @for (c of d.checkpoints; track c.kind) { <p>{{ c.kind }} · {{ eat(c.capturedAt) }} · {{ c.lat }}, {{ c.lng }} · {{ c.photos ?? c.photoCount ?? 0 }} photo(s)</p> }
      }
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
  styles: `
    dl { display: grid; grid-template-columns: max-content 1fr; gap: 4px 12px; }
    dt { color: #5f6368; }
    table { border-collapse: collapse; margin-bottom: 8px; }
    th, td { text-align: left; padding: 5px 10px; border-bottom: 1px solid #eee; }
    pre { background: #f6f6f6; padding: 8px; overflow: auto; font-size: 12px; }
  `,
})
export class LoadDetailPage {
  private readonly api = inject(ApiService);
  readonly eat = eat;
  readonly etb = etb;
  readonly d = signal<AdminLoadDetail | null>(null);
  readonly error = signal<string | null>(null);
  private readonly id = toSignal(inject(ActivatedRoute).paramMap.pipe(map((p) => p.get('id') ?? '')), { initialValue: '' });

  constructor() {
    firstValueFrom(this.api.load(this.id())).then((d) => this.d.set(d), (e) => this.error.set(ApiError.from(e).message));
  }
}
