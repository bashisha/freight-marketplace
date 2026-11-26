import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { AuditRow, StaffRow } from '../../core/api.types';
import { eat } from '../../core/format';

/** Where each audited item lives in this app (items with no page of their own show as text). */
const LINKS: Record<string, string> = { Dispute: '/disputes', Load: '/loads', Carrier: '/people/carriers', User: '/people/users' };
const ENTITY_TYPES = ['Dispute', 'Load', 'Document', 'PayoutAccount', 'Payout', 'Refund', 'OrphanedPayment', 'Carrier', 'Truck', 'User', 'TruckType', 'CargoType'];
const PAGE = 100;

/** Every staff action and money movement, by person, item and date (days are East Africa Time). */
@Component({
  selector: 'adm-audit',
  imports: [MatButtonModule, RouterLink],
  template: `
    <h1>Audit log</h1>
    <div class="filters">
      <label>Person
        <select name="actor" [value]="actor()" (change)="actor.set($any($event.target).value)">
          <option value="">Anyone (incl. the system)</option>
          @for (s of staff(); track s.id) { <option [value]="s.id">{{ s.name }}</option> }
        </select>
      </label>
      <label>Item
        <select name="entityType" [value]="entityType()" (change)="entityType.set($any($event.target).value)">
          <option value="">Any</option>
          @for (t of types; track t) { <option [value]="t">{{ t }}</option> }
        </select>
      </label>
      <label>From <input name="from" type="date" [value]="from()" (input)="from.set($any($event.target).value)" /></label>
      <label>To <input name="to" type="date" [value]="to()" (input)="to.set($any($event.target).value)" /></label>
      <button mat-flat-button type="button" (click)="filter()">Filter</button>
    </div>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    <table class="dense">
      <thead><tr><th>When</th><th>Who</th><th>What</th><th>Item</th><th>Details</th></tr></thead>
      <tbody>
        @for (a of rows(); track a.id) {
          <tr class="audit">
            <td>{{ eat(a.createdAt) }}</td><td>{{ a.actorName ?? (a.actorUserId ? 'Unknown' : 'System') }}</td><td>{{ a.action }}</td>
            <td>@if (link(a); as l) { <a [routerLink]="l">{{ a.entityType }}</a> } @else { {{ a.entityType }} }</td>
            <td class="details">{{ a.detailsJson ?? '' }}</td>
          </tr>
        } @empty { <tr><td colspan="5" class="muted">Nothing found.</td></tr> }
      </tbody>
    </table>
    <div class="pager">
      <span class="muted">{{ total() }} entries</span>
      <button mat-button type="button" [disabled]="page() === 1" (click)="go(page() - 1)">Newer</button>
      <button mat-button type="button" [disabled]="page() * pageSize >= total()" (click)="go(page() + 1)">Older</button>
    </div>
  `,
  styles: `
    .filters { display: flex; gap: 12px; align-items: end; flex-wrap: wrap; margin-bottom: 12px; }
    .filters label { display: grid; gap: 2px; font-size: 12px; color: #5f6368; }
    table { border-collapse: collapse; }
    th, td { text-align: left; padding: 5px 10px; border-bottom: 1px solid #eee; vertical-align: top; }
    .details { font-family: monospace; font-size: 12px; max-width: 420px; word-break: break-word; }
    .pager { display: flex; gap: 8px; align-items: center; margin-top: 8px; }
  `,
})
export class AuditPage {
  private readonly api = inject(ApiService);
  readonly eat = eat;
  readonly types = ENTITY_TYPES;
  readonly pageSize = PAGE;
  readonly staff = signal<StaffRow[]>([]);
  readonly actor = signal('');
  readonly entityType = signal('');
  readonly from = signal('');
  readonly to = signal('');
  readonly rows = signal<AuditRow[]>([]);
  readonly total = signal(0);
  readonly page = signal(1);
  readonly error = signal<string | null>(null);

  constructor() {
    firstValueFrom(this.api.staff()).then((s) => this.staff.set(s), () => undefined);
    void this.load();
  }

  link(a: AuditRow): string | null {
    return LINKS[a.entityType] ? `${LINKS[a.entityType]}/${a.entityId}` : null;
  }

  filter(): void {
    this.page.set(1);
    void this.load();
  }

  go(page: number): void {
    this.page.set(page);
    void this.load();
  }

  private async load(): Promise<void> {
    try {
      const res = await firstValueFrom(this.api.audit({
        actor: this.actor() || undefined, entityType: this.entityType() || undefined,
        from: this.from() ? eatDayStart(this.from()) : undefined, to: this.to() ? eatDayEnd(this.to()) : undefined,
        page: this.page(), pageSize: PAGE,
      }));
      this.rows.set(res.items);
      this.total.set(res.total);
      this.error.set(null);
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }
}

/** A calendar day in East Africa Time (UTC+3) as UTC instants. */
function eatDayStart(day: string): string {
  return new Date(`${day}T00:00:00.000+03:00`).toISOString();
}

function eatDayEnd(day: string): string {
  return new Date(`${day}T23:59:59.999+03:00`).toISOString();
}
