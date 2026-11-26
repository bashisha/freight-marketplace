import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { LoadRow } from '../../core/api.types';
import { eat } from '../../core/format';

const STATUSES = ['Open', 'AwardedPaymentPending', 'AwardedPaid', 'InTransit', 'Delivered', 'Disputed', 'Completed', 'Refunded', 'Cancelled', 'Expired'];
/** A load id, bid id or payment reference rather than a place name. */
const REFERENCE = /^\S+-\S+$/; // ids and payment references: no spaces, at least one dash
const PAGE = 50;

/** Find a load by place, status, or a pasted load/bid/payment reference. */
@Component({
  selector: 'adm-loads',
  imports: [MatButtonModule],
  template: `
    <h1>Loads</h1>
    <div class="search">
      <input name="query" placeholder="Place, load id, bid id or payment reference" [value]="query()" (input)="query.set($any($event.target).value)"
             (keydown.enter)="search()" />
      <select name="status" [value]="status()" (change)="status.set($any($event.target).value)">
        <option value="">Any status</option>
        @for (s of statuses; track s) { <option [value]="s">{{ s }}</option> }
      </select>
      <button mat-flat-button type="button" (click)="search()">Search</button>
    </div>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    <table class="dense">
      <thead><tr><th>Posted</th><th>From → to</th><th>Status</th><th>Tonnes</th><th>Bids</th></tr></thead>
      <tbody>
        @for (l of rows(); track l.id) {
          <tr class="row" tabindex="0" (click)="open(l.id)" (keydown.enter)="open(l.id)">
            <td>{{ eat(l.createdAt) }}</td><td>{{ l.pickupLandmark }} → {{ l.dropoffLandmark }}</td><td>{{ l.status }}</td>
            <td>{{ l.weightTonnes }}</td><td>{{ l.bidCount }}</td>
          </tr>
        } @empty { <tr><td colspan="5" class="muted">No loads found.</td></tr> }
      </tbody>
    </table>
    <div class="pager">
      <span class="muted">{{ total() }} found</span>
      <button mat-button type="button" [disabled]="page() === 1" (click)="go(page() - 1)">Previous</button>
      <button mat-button type="button" [disabled]="page() * pageSize >= total()" (click)="go(page() + 1)">Next</button>
    </div>
  `,
  styles: `
    .search { display: flex; gap: 8px; margin-bottom: 12px; }
    .search input { flex: 1; max-width: 480px; padding: 6px 8px; font: inherit; }
    table { border-collapse: collapse; }
    th, td { text-align: left; padding: 6px 10px; border-bottom: 1px solid #eee; }
    tr.row { cursor: pointer; }
    tr.row:hover, tr.row:focus { background: #f3f6fc; outline: none; }
    .pager { display: flex; gap: 8px; align-items: center; margin-top: 8px; }
  `,
})
export class LoadsPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  readonly eat = eat;
  readonly statuses = STATUSES;
  readonly pageSize = PAGE;
  readonly query = signal('');
  readonly status = signal('');
  readonly rows = signal<LoadRow[]>([]);
  readonly total = signal(0);
  readonly page = signal(1);
  readonly error = signal<string | null>(null);

  constructor() {
    void this.load();
  }

  search(): void {
    this.page.set(1);
    void this.load(true);
  }

  go(page: number): void {
    this.page.set(page);
    void this.load();
  }

  open(id: string): void {
    void this.router.navigate(['/loads', id]);
  }

  private async load(fromSearch = false): Promise<void> {
    const q = this.query().trim();
    try {
      const res = await firstValueFrom(this.api.loads({ query: q, status: this.status(), page: this.page(), pageSize: PAGE }));
      this.rows.set(res.items);
      this.total.set(res.total);
      this.error.set(null);
      if (fromSearch && res.items.length === 1 && REFERENCE.test(q)) this.open(res.items[0].id);
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }
}
