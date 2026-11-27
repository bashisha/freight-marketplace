import { Component, DestroyRef, inject, signal } from '@angular/core';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { DisputeRow } from '../../core/api.types';
import { eat } from '../../core/format';
import { poll } from '../../core/poll';

/** Open disputes, oldest first (resolved ones on the other tab). */
@Component({
  selector: 'adm-disputes',
  imports: [MatButtonToggleModule],
  template: `
    <h1>Disputes</h1>
    <mat-button-toggle-group [value]="status()" (change)="setStatus($event.value)">
      <mat-button-toggle value="Open">Open</mat-button-toggle>
      <mat-button-toggle value="Resolved">Resolved</mat-button-toggle>
    </mat-button-toggle-group>
    <p class="muted">{{ total() }} {{ status() === 'Open' ? 'open' : 'resolved' }}</p>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    <table class="dense">
      <thead><tr><th>Opened</th><th>Reason</th><th>What they said</th><th>Photos</th><th>Load was</th></tr></thead>
      <tbody>
        @for (r of rows(); track r.id) {
          <tr class="row" tabindex="0" (click)="open(r.id)" (keydown.enter)="open(r.id)">
            <td>{{ eat(r.createdAt) }}</td><td>{{ r.reason }}</td><td class="said">{{ r.description }}</td><td>{{ r.photos }}</td><td>{{ r.statusBefore }}</td>
          </tr>
        } @empty {
          <tr><td colspan="5" class="muted">{{ loaded() ? 'None.' : 'Loading…' }}</td></tr>
        }
      </tbody>
    </table>
  `,
  styles: `
    table { border-collapse: collapse; margin-top: 8px; }
    th, td { text-align: left; padding: 6px 10px; border-bottom: 1px solid #eee; vertical-align: top; }
    .said { max-width: 420px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    tr.row { cursor: pointer; }
    tr.row:hover, tr.row:focus { background: #f3f6fc; outline: none; }
  `,
})
export class DisputesPage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  readonly eat = eat;
  readonly status = signal<'Open' | 'Resolved'>('Open');
  readonly rows = signal<DisputeRow[]>([]);
  readonly total = signal(0);
  readonly loaded = signal(false);
  readonly error = signal<string | null>(null);

  constructor() {
    poll(() => void this.load(), inject(DestroyRef));
  }

  setStatus(status: 'Open' | 'Resolved'): void {
    this.status.set(status);
    void this.load();
  }

  open(id: string): void {
    void this.router.navigate(['/disputes', id]);
  }

  private async load(): Promise<void> {
    try {
      const page = await firstValueFrom(this.api.disputes(this.status(), { pageSize: 200 }));
      this.rows.set(page.items);
      this.total.set(page.total);
      this.error.set(null);
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    } finally {
      this.loaded.set(true);
    }
  }
}
