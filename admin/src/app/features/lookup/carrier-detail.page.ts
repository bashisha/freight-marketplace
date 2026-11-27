import { Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatSnackBarModule } from '@angular/material/snack-bar';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom, map } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { CarrierDetail } from '../../core/api.types';
import { eat, etb } from '../../core/format';
import { SessionService } from '../../core/session.service';
import { SuspensionService } from './suspension.service';

/** A carrier: members, trucks, documents, payout accounts, recent bids and jobs; Admins can suspend it or a truck. */
@Component({
  selector: 'adm-carrier-detail',
  imports: [MatButtonModule, MatSnackBarModule, RouterLink],
  template: `
    <p><a routerLink="/people">← Users &amp; carriers</a></p>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (c(); as c) {
      <h1>{{ c.name }} @if (c.isSuspended) { <span class="tag">Suspended</span> }</h1>
      <p class="muted">{{ c.isCompany ? 'Company' : 'Individual' }} · since {{ eat(c.createdAt) }}</p>
      @if (session.isAdmin()) {
        <div class="actions">
          @if (c.isSuspended) { <button mat-stroked-button type="button" (click)="unsuspend(c.id)">Unsuspend carrier</button> }
          @else { <button mat-stroked-button color="warn" type="button" (click)="suspend(c.id)">Suspend carrier…</button> }
        </div>
      }

      <h3>Members</h3>
      <table class="dense">
        <thead><tr><th>Name</th><th>Phone</th><th>Role</th><th>Status</th></tr></thead>
        <tbody>
          @for (m of c.members; track m.userId) {
            <tr><td><a [routerLink]="['/people/users', m.userId]">{{ m.name ?? '—' }}</a></td><td>{{ m.phone ?? '—' }}</td>
              <td>{{ m.isOwner ? 'Owner' : 'Member' }}{{ m.isDriver ? ', drives' : '' }}{{ m.canBid && !m.isOwner ? ', may bid' : '' }}</td>
              <td>{{ m.accessBlocked ? 'Locked out' : m.isSuspended ? 'Suspended' : '' }}</td></tr>
          }
        </tbody>
      </table>

      <h3>Trucks</h3>
      <table class="dense">
        <thead><tr><th>Plate</th><th>Type</th><th>Capacity</th><th>Last seen</th><th>Status</th><th></th></tr></thead>
        <tbody>
          @for (t of c.trucks; track t.id) {
            <tr><td>{{ t.plateNumber }}</td><td>{{ t.truckType }}</td><td>{{ t.capacityTonnes }} t</td><td>{{ eat(t.lastLocationAt) }}</td>
              <td>{{ t.isSuspended ? 'Suspended' : '' }}</td>
              <td>@if (session.isAdmin()) {
                @if (t.isSuspended) { <button mat-button type="button" (click)="unsuspendTruck(t.id)">Unsuspend truck</button> }
                @else { <button mat-button color="warn" type="button" (click)="suspendTruck(t.id)">Suspend truck…</button> }
              }</td></tr>
          } @empty { <tr><td colspan="6" class="muted">No trucks.</td></tr> }
        </tbody>
      </table>

      <h3>Documents</h3>
      @for (d of c.documents; track d.id) {
        <div>{{ d.type }} · {{ d.status }}@if (d.expiresOn) { · expires {{ d.expiresOn }} }@if (d.rejectReason) { · "{{ d.rejectReason }}" }</div>
      } @empty { <p class="muted">None.</p> }

      <h3>Payout accounts</h3>
      @for (a of c.payoutAccounts; track a.id) {
        <div>{{ a.kind }} {{ a.bankCode ?? '' }} <code>{{ a.accountNumber }}</code> · {{ a.accountName }} · {{ a.status }}@if (a.activeFrom) { · active from {{ eat(a.activeFrom) }} }</div>
      } @empty { <p class="muted">None.</p> }

      <h3>Recent bids</h3>
      @for (b of c.recentBids; track b.id) { <div><a [routerLink]="['/loads', b.loadId]">{{ etb(b.amount) }}</a> · {{ b.status }} · {{ eat(b.createdAt) }}</div> }
      @empty { <p class="muted">None.</p> }
      <h3>Jobs won</h3>
      @for (l of c.recentLoads; track l.id) { <div><a [routerLink]="['/loads', l.id]">{{ l.pickupLandmark }} → {{ l.dropoffLandmark }}</a> · {{ l.status }} · {{ etb(l.amount) }}</div> }
      @empty { <p class="muted">None.</p> }
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
  styles: `
    table { border-collapse: collapse; margin-bottom: 8px; }
    th, td { text-align: left; padding: 5px 10px; border-bottom: 1px solid #eee; }
    .actions { display: flex; gap: 8px; margin: 12px 0; }
    .tag { font-size: 13px; background: #fff4e5; padding: 2px 8px; border-radius: 10px; vertical-align: middle; }
  `,
})
export class CarrierDetailPage {
  private readonly api = inject(ApiService);
  private readonly suspensions = inject(SuspensionService);
  readonly session = inject(SessionService);
  readonly eat = eat;
  readonly etb = etb;
  readonly c = signal<CarrierDetail | null>(null);
  readonly error = signal<string | null>(null);
  private readonly id = toSignal(inject(ActivatedRoute).paramMap.pipe(map((p) => p.get('id') ?? '')), { initialValue: '' });

  constructor() {
    void this.load();
  }

  async suspend(id: string): Promise<void> {
    if (await this.suspensions.suspendCarrier(id)) await this.load();
  }

  async unsuspend(id: string): Promise<void> {
    if (await this.suspensions.lift(this.api.unsuspendCarrier(id), 'Carrier suspension lifted')) await this.load();
  }

  async suspendTruck(id: string): Promise<void> {
    if (await this.suspensions.suspendTruck(id)) await this.load();
  }

  async unsuspendTruck(id: string): Promise<void> {
    if (await this.suspensions.lift(this.api.unsuspendTruck(id), 'Truck suspension lifted')) await this.load();
  }

  private async load(): Promise<void> {
    try {
      this.c.set(await firstValueFrom(this.api.carrier(this.id())));
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }
}
