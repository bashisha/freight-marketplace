import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { CarrierRow, UserRow } from '../../core/api.types';

/** Find people (by phone, name, email) and carriers (by name, owner phone, truck plate). */
@Component({
  selector: 'adm-people',
  imports: [MatButtonModule],
  template: `
    <h1>Users &amp; carriers</h1>
    <div class="search">
      <input name="query" placeholder="Phone, name, email, carrier name or truck plate" [value]="query()"
             (input)="query.set($any($event.target).value)" (keydown.enter)="search()" />
      <button mat-flat-button type="button" (click)="search()">Search</button>
    </div>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (searched()) {
      <h3>People ({{ usersTotal() }})</h3>
      <table class="dense">
        <thead><tr><th>Name</th><th>Phone</th><th>Carrier</th><th>Role</th><th>Status</th></tr></thead>
        <tbody>
          @for (u of users(); track u.id) {
            <tr class="row user" tabindex="0" (click)="openUser(u.id)" (keydown.enter)="openUser(u.id)">
              <td>{{ u.displayName ?? '—' }}</td><td>{{ u.phone ?? u.email ?? '—' }}</td><td>{{ u.carrierName ?? '—' }}</td>
              <td>{{ u.isOwner ? 'Owner' : u.isDriver ? 'Driver' : '' }}</td>
              <td>{{ u.accessBlocked ? 'Locked out' : u.isSuspended ? 'Suspended' : '' }}</td>
            </tr>
          } @empty { <tr><td colspan="5" class="muted">No people found.</td></tr> }
        </tbody>
      </table>
      <h3>Carriers ({{ carriersTotal() }})</h3>
      <table class="dense">
        <thead><tr><th>Carrier</th><th>Owner</th><th>Phone</th><th>Trucks</th><th>Status</th></tr></thead>
        <tbody>
          @for (c of carriers(); track c.id) {
            <tr class="row carrier" tabindex="0" (click)="openCarrier(c.id)" (keydown.enter)="openCarrier(c.id)">
              <td>{{ c.name }}</td><td>{{ c.ownerName ?? '—' }}</td><td>{{ c.ownerPhone ?? '—' }}</td><td>{{ c.truckCount }}</td>
              <td>{{ c.isSuspended ? 'Suspended' : '' }}</td>
            </tr>
          } @empty { <tr><td colspan="5" class="muted">No carriers found.</td></tr> }
        </tbody>
      </table>
    }
  `,
  styles: `
    .search { display: flex; gap: 8px; margin-bottom: 12px; }
    .search input { flex: 1; max-width: 480px; padding: 6px 8px; font: inherit; }
    table { border-collapse: collapse; }
    th, td { text-align: left; padding: 6px 10px; border-bottom: 1px solid #eee; }
    tr.row { cursor: pointer; }
    tr.row:hover, tr.row:focus { background: #f3f6fc; outline: none; }
  `,
})
export class PeoplePage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  readonly query = signal('');
  readonly searched = signal(false);
  readonly users = signal<UserRow[]>([]);
  readonly usersTotal = signal(0);
  readonly carriers = signal<CarrierRow[]>([]);
  readonly carriersTotal = signal(0);
  readonly error = signal<string | null>(null);

  async search(): Promise<void> {
    const q = this.query().trim();
    if (!q) return;
    try {
      const [users, carriers] = await Promise.all([
        firstValueFrom(this.api.users(q, { pageSize: 50 })), firstValueFrom(this.api.carriers(q, { pageSize: 50 })),
      ]);
      this.users.set(users.items);
      this.usersTotal.set(users.total);
      this.carriers.set(carriers.items);
      this.carriersTotal.set(carriers.total);
      this.searched.set(true);
      this.error.set(null);
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }

  openUser(id: string): void {
    void this.router.navigate(['/people/users', id]);
  }

  openCarrier(id: string): void {
    void this.router.navigate(['/people/carriers', id]);
  }
}
