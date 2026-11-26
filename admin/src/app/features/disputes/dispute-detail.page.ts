import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom, map } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { DisputeDetail, Link } from '../../core/api.types';
import { eat, etb } from '../../core/format';
import { FileViewerComponent } from '../queue/file-viewer.component';
import { EvidenceMapComponent } from './evidence-map.component';
import { ResolveDecision, ResolveDialogComponent, ResolveDialogData } from './resolve-dialog.component';

const EVENTS: Record<string, string> = {
  Posted: 'Posted', Awarded: 'Awarded', Paid: 'Paid', PickedUp: 'Picked up', Delivered: 'Delivered',
  DisputeOpened: 'Dispute opened', DisputeResolved: 'Dispute resolved', Completed: 'Completed',
};

interface Evidence { label: string; open: () => Promise<Link> }

/** Everything needed to decide a dispute fairly, and the decision itself. */
@Component({
  selector: 'adm-dispute-detail',
  imports: [MatButtonModule, MatSnackBarModule, RouterLink, DecimalPipe, FileViewerComponent, EvidenceMapComponent],
  template: `
    <p><a routerLink="/disputes">← Disputes</a></p>
    @if (banner()) { <p class="banner" role="status">{{ banner() }}</p> }
    @if (d(); as d) {
      <h1>Dispute · {{ d.dispute.reason }} · {{ d.dispute.status }}</h1>
      <div class="grid">
        <section>
          <h3>What they said</h3>
          <p class="said">{{ d.dispute.description }}</p>
          <p class="muted">Opened {{ eat(d.dispute.createdAt) }} by {{ d.dispute.openedBy?.name ?? 'unknown' }} · load was {{ d.dispute.statusBefore }}</p>
          @if (d.dispute.status !== 'Open') {
            <p><strong>Outcome:</strong> {{ d.dispute.outcome }} · {{ eat(d.dispute.resolvedAt) }}</p>
            @if (d.dispute.resolutionNote) { <blockquote>{{ d.dispute.resolutionNote }}</blockquote> }
          }

          <h3>Timeline</h3>
          <ol class="timeline">
            @for (t of d.timeline; track t.event + t.at) { <li><span>{{ eat(t.at) }}</span> {{ label(t.event) }}</li> }
          </ol>

          <h3>Money</h3>
          <dl>
            <dt>Held</dt><dd>{{ etb(d.amounts.held) }}</dd>
            <dt>If released to the carrier</dt><dd>{{ etb(d.amounts.releaseToCarrier) }} (after commission and fees)</dd>
            <dt>If refunded to the shipper</dt><dd>{{ etb(d.amounts.refundToShipper) }}</dd>
          </dl>

          <h3>People</h3>
          <dl>
            <dt>Shipper</dt><dd>{{ d.shipper?.name ?? '—' }} · {{ d.shipper?.phone ?? '—' }}</dd>
            @if (d.carrier; as c) {
              <dt>Carrier</dt><dd>{{ c.name }} · owner {{ c.ownerName ?? '—' }} {{ c.ownerPhone ?? '' }}</dd>
              <dt>Driver</dt><dd>{{ c.driverName ?? '—' }} · {{ c.driverPhone ?? '—' }}</dd>
            }
          </dl>
          <p><a [routerLink]="['/loads', d.load.id]">Open the load</a> · {{ d.load.pickupLandmark }} → {{ d.load.dropoffLandmark }}</p>

          @if (d.dispute.status === 'Open') {
            @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
            <button mat-flat-button type="button" [disabled]="busy()" (click)="resolve()">Resolve…</button>
          }
        </section>

        <section>
          <h3>Where</h3>
          <adm-evidence-map [pickup]="{ lat: d.load.pickupLat, lng: d.load.pickupLng }"
                            [dropoff]="{ lat: d.load.dropoffLat, lng: d.load.dropoffLng }" [checkpoints]="d.checkpoints" />
          @if (d.dropoffDistanceKm !== null) {
            <p>Delivered {{ d.dropoffDistanceKm | number: '1.0-2' }} km from the drop-off point.</p>
          } @else {
            <p class="muted">No delivery photo yet.</p>
          }

          <h3>Evidence</h3>
          <div class="evidence">
            @for (e of evidence(); track e.label) {
              <button mat-stroked-button type="button" [class.on]="shown() === e.label" (click)="show(e)">{{ e.label }}</button>
            } @empty { <p class="muted">No photos.</p> }
          </div>
          @if (viewerUrl()) { <adm-file-viewer [url]="viewerUrl()!" /> }
        </section>
      </div>
    } @else if (!banner()) {
      <p class="muted">Loading…</p>
    }
  `,
  styles: `
    .grid { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 32px; }
    .said { font-size: 16px; white-space: pre-wrap; }
    dl { display: grid; grid-template-columns: max-content 1fr; gap: 4px 12px; }
    dt { color: #5f6368; }
    .timeline { padding-left: 18px; }
    .timeline span { color: #5f6368; margin-right: 8px; }
    .evidence { display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 12px; }
    .evidence .on { background: #e8f0fe; }
    .banner { background: #fff4e5; padding: 8px 12px; border-radius: 4px; }
    blockquote { margin: 8px 0; padding-left: 12px; border-left: 3px solid #ccc; }
  `,
})
export class DisputeDetailPage {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  private readonly id = toSignal(inject(ActivatedRoute).paramMap.pipe(map((p) => p.get('id') ?? '')), { initialValue: '' });

  readonly eat = eat;
  readonly etb = etb;
  readonly d = signal<DisputeDetail | null>(null);
  readonly banner = signal<string | null>(null);
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);
  readonly viewerUrl = signal<string | null>(null);
  readonly shown = signal<string | null>(null);

  readonly evidence = computed<Evidence[]>(() => {
    const d = this.d();
    if (!d) return [];
    const list: Evidence[] = [];
    for (let i = 0; i < d.dispute.photoCount; i++)
      list.push({ label: `Dispute photo ${i + 1}`, open: () => firstValueFrom(this.api.disputePhoto(d.dispute.id, i)) });
    for (const c of d.checkpoints)
      for (let i = 0; i < (c.photoCount ?? 0); i++)
        list.push({ label: `${c.kind} photo ${i + 1}`, open: () => firstValueFrom(this.api.checkpointPhoto(d.load.id, c.kind, i)) });
    return list;
  });

  constructor() {
    void this.load();
  }

  label(event: string): string {
    return EVENTS[event] ?? event;
  }

  /** Each photo is fetched (and audited) only when someone asks to see it. */
  async show(e: Evidence): Promise<void> {
    this.shown.set(e.label);
    try {
      this.viewerUrl.set((await e.open()).url);
    } catch (err) {
      this.error.set(ApiError.from(err).message);
    }
  }

  async resolve(): Promise<void> {
    const d = this.d();
    if (!d || this.busy()) return;
    const data: ResolveDialogData = {
      releaseToCarrier: d.amounts.releaseToCarrier, refundToShipper: d.amounts.refundToShipper,
      carrierName: d.carrier?.name ?? 'the carrier', shipperName: d.shipper?.name ?? 'the shipper',
    };
    const decision = await firstValueFrom(
      this.dialog.open<ResolveDialogComponent, ResolveDialogData, ResolveDecision>(ResolveDialogComponent, { data }).afterClosed());
    if (!decision) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.resolveDispute(d.dispute.id, decision.outcome, decision.note), { defaultValue: undefined });
      this.snack.open('Dispute resolved', undefined, { duration: 2500 });
    } catch (e) {
      const err = ApiError.from(e);
      // Someone else resolved it, or the load moved on: say so, nothing was changed by this attempt.
      if (err.code === 'already_handled' || err.code === 'load_not_disputed') this.banner.set(err.message);
      else this.error.set(err.message);
    } finally {
      this.busy.set(false);
      await this.load();
    }
  }

  private async load(): Promise<void> {
    try {
      this.d.set(await firstValueFrom(this.api.dispute(this.id())));
    } catch (e) {
      this.banner.set(ApiError.from(e).message);
    }
  }
}
