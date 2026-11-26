import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';

import { ActiveJob } from '../../core/api.types';

export interface SuspendDialogData {
  title: string;
  /** What happens, in plain words. */
  effect: string;
  /** A stronger warning shown in red (lock-out). */
  warning?: string;
  confirm: string;
  /** Loads still in progress, shown before confirming, with what happens to them. */
  jobs?: { load: () => Promise<ActiveJob[]>; heading: string };
}

const ROLE: Record<string, string> = { driver: 'as driver', owner: 'as carrier owner', shipper: 'as shipper', member: 'as carrier member' };

/** Suspend or lock out: says what happens and which jobs are affected, and requires a reason (it goes in the audit log). */
@Component({
  selector: 'adm-suspend-dialog',
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ data.title }}</h2>
    <mat-dialog-content>
      <p>{{ data.effect }}</p>
      @if (data.warning) { <p class="warning">{{ data.warning }}</p> }
      @if (data.jobs) {
        <h4>{{ data.jobs.heading }}</h4>
        @if (jobs() === null) { <p class="muted">Checking active jobs…</p> }
        @else {
          <ul>
            @for (j of jobs(); track j.loadId) { <li>{{ j.pickupLandmark }} → {{ j.dropoffLandmark }} · {{ j.status }} · {{ role(j.role) }}</li> }
            @empty { <li class="muted">No active jobs.</li> }
          </ul>
        }
      }
      <label class="reason">Reason (kept in the audit log)
        <textarea name="reason" rows="3" (input)="reason.set($any($event.target).value)"></textarea>
      </label>
      @if (missing()) { <p class="error" role="alert">Give a reason.</p> }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="ref.close()">Cancel</button>
      <button mat-flat-button color="warn" type="button" (click)="confirm()">{{ data.confirm }}</button>
    </mat-dialog-actions>
  `,
  styles: `
    .warning { color: #b3261e; font-weight: 600; }
    .reason { display: grid; gap: 4px; margin-top: 8px; }
    textarea { width: 100%; min-width: 420px; font: inherit; }
  `,
})
export class SuspendDialogComponent {
  readonly data = inject<SuspendDialogData>(MAT_DIALOG_DATA);
  readonly ref = inject<MatDialogRef<SuspendDialogComponent, string>>(MatDialogRef);
  readonly jobs = signal<ActiveJob[] | null>(null);
  readonly reason = signal('');
  readonly missing = signal(false);

  constructor() {
    this.data.jobs?.load().then((j) => this.jobs.set(j), () => this.jobs.set([]));
  }

  role(r: string): string {
    return ROLE[r] ?? r;
  }

  confirm(): void {
    const reason = this.reason().trim();
    if (!reason) return this.missing.set(true);
    this.ref.close(reason);
  }
}
