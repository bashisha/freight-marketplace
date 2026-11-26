import { Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatSnackBarModule } from '@angular/material/snack-bar';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom, map } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { UserDetail } from '../../core/api.types';
import { eat } from '../../core/format';
import { SessionService } from '../../core/session.service';
import { SuspensionService } from './suspension.service';

/** One person: who they are, their carrier, documents and loads; Admins can suspend or lock them out. */
@Component({
  selector: 'adm-user-detail',
  imports: [MatButtonModule, MatSnackBarModule, RouterLink],
  template: `
    <p><a routerLink="/people">← Users &amp; carriers</a></p>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (u(); as u) {
      <h1>{{ u.name ?? 'No name' }}
        @if (u.accessBlocked) { <span class="tag red">Locked out</span> }
        @if (u.isSuspended) { <span class="tag">Suspended</span> }
      </h1>
      <dl>
        <dt>Phone</dt><dd>{{ u.phone ?? '—' }}</dd>
        @if (u.email) { <dt>Email</dt><dd>{{ u.email }}</dd> }
        <dt>Joined</dt><dd>{{ eat(u.createdAt) }}</dd>
        <dt>Carrier</dt>
        <dd>@if (u.carrierId) { <a [routerLink]="['/people/carriers', u.carrierId]">{{ u.carrierName }}</a>
              · {{ u.isOwner ? 'owner' : 'member' }}{{ u.isDriver ? ', drives' : '' }}{{ u.canBid && !u.isOwner ? ', may bid' : '' }} } @else { — }</dd>
      </dl>
      @if (session.isAdmin()) {
        <div class="actions">
          @if (u.isSuspended) { <button mat-stroked-button type="button" (click)="unsuspend(u.id)">Unsuspend</button> }
          @else { <button mat-stroked-button color="warn" type="button" (click)="suspend(u.id)">Suspend…</button> }
          @if (u.accessBlocked) { <button mat-stroked-button type="button" (click)="unlock(u.id)">Unlock</button> }
          @else { <button mat-flat-button color="warn" type="button" (click)="lockOut(u.id)">Lock out…</button> }
        </div>
      }
      <h3>Documents</h3>
      @for (d of u.documents; track d.id) { <div>{{ d.type }} · {{ d.status }}@if (d.expiresOn) { · expires {{ d.expiresOn }} } · {{ eat(d.createdAt) }}</div> }
      @empty { <p class="muted">None.</p> }
      <h3>Loads posted</h3>
      @for (l of u.postedLoads; track l.id) { <div><a [routerLink]="['/loads', l.id]">{{ l.pickupLandmark }} → {{ l.dropoffLandmark }}</a> · {{ l.status }}</div> }
      @empty { <p class="muted">None.</p> }
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
  styles: `
    dl { display: grid; grid-template-columns: max-content 1fr; gap: 4px 12px; }
    dt { color: #5f6368; }
    .actions { display: flex; gap: 8px; margin: 12px 0; }
    .tag { font-size: 13px; background: #fff4e5; padding: 2px 8px; border-radius: 10px; margin-left: 8px; vertical-align: middle; }
    .tag.red { background: #fde7e9; color: #b3261e; }
  `,
})
export class UserDetailPage {
  private readonly api = inject(ApiService);
  private readonly suspensions = inject(SuspensionService);
  readonly session = inject(SessionService);
  readonly eat = eat;
  readonly u = signal<UserDetail | null>(null);
  readonly error = signal<string | null>(null);
  private readonly id = toSignal(inject(ActivatedRoute).paramMap.pipe(map((p) => p.get('id') ?? '')), { initialValue: '' });

  constructor() {
    void this.load();
  }

  async suspend(id: string): Promise<void> {
    if (await this.suspensions.suspendPerson(id)) await this.load();
  }

  async lockOut(id: string): Promise<void> {
    if (await this.suspensions.lockOut(id)) await this.load();
  }

  async unsuspend(id: string): Promise<void> {
    if (await this.suspensions.lift(this.api.unsuspendUser(id), 'Suspension lifted')) await this.load();
  }

  async unlock(id: string): Promise<void> {
    if (await this.suspensions.lift(this.api.unlockUser(id), 'Unlocked')) await this.load();
  }

  private async load(): Promise<void> {
    try {
      this.u.set(await firstValueFrom(this.api.user(this.id())));
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }
}
