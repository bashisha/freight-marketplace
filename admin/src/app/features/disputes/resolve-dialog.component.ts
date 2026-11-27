import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';

import { DisputeOutcome } from '../../core/api.types';
import { etb } from '../../core/format';

export interface ResolveDialogData {
  releaseToCarrier: number;
  refundToShipper: number;
  carrierName: string;
  shipperName: string;
}
export interface ResolveDecision { outcome: DisputeOutcome; note: string }

/** Choose release or refund and explain (both parties see the note); then a confirm step repeats who gets how much. */
@Component({
  selector: 'adm-resolve-dialog',
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>Resolve dispute</h2>
    <mat-dialog-content>
      @if (step() === 'choose') {
        <fieldset class="choices">
          <legend>Outcome</legend>
          <label><input type="radio" name="outcome" value="FullRelease" [checked]="outcome() === 'FullRelease'" (change)="outcome.set('FullRelease')" />
            Release to carrier — {{ etb(data.releaseToCarrier) }} to {{ data.carrierName }}</label>
          <label><input type="radio" name="outcome" value="FullRefund" [checked]="outcome() === 'FullRefund'" (change)="outcome.set('FullRefund')" />
            Refund shipper — {{ etb(data.refundToShipper) }} to {{ data.shipperName }}</label>
        </fieldset>
        <label class="note">Note (the shipper and the carrier will both see this)
          <textarea name="note" rows="4" [value]="note()" (input)="note.set($any($event.target).value)"></textarea>
        </label>
        @if (problem()) { <p class="error" role="alert">{{ problem() }}</p> }
      } @else {
        <p class="sentence">{{ sentence() }}</p>
        <blockquote>{{ note().trim() }}</blockquote>
        <p class="muted">Money moves as soon as you confirm. This can't be undone from here.</p>
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      @if (step() === 'choose') {
        <button mat-button type="button" (click)="ref.close()">Cancel</button>
        <button mat-flat-button type="button" (click)="continue()">Continue</button>
      } @else {
        <button mat-button type="button" (click)="step.set('choose')">Back</button>
        <button mat-flat-button color="warn" type="button" (click)="confirm()">Confirm</button>
      }
    </mat-dialog-actions>
  `,
  styles: `
    .choices { border: none; padding: 0; margin: 0 0 12px; display: grid; gap: 6px; }
    .note { display: grid; gap: 4px; }
    textarea { width: 100%; min-width: 420px; font: inherit; }
    .sentence { font-size: 18px; font-weight: 600; }
    blockquote { margin: 8px 0; padding-left: 12px; border-left: 3px solid #ccc; color: #444; }
  `,
})
export class ResolveDialogComponent {
  readonly data = inject<ResolveDialogData>(MAT_DIALOG_DATA);
  readonly ref = inject<MatDialogRef<ResolveDialogComponent, ResolveDecision>>(MatDialogRef);
  readonly etb = etb;
  readonly step = signal<'choose' | 'confirm'>('choose');
  readonly outcome = signal<DisputeOutcome | null>(null);
  readonly note = signal('');
  readonly problem = signal<string | null>(null);

  readonly sentence = computed(() => this.outcome() === 'FullRelease'
    ? `Release ${etb(this.data.releaseToCarrier)} to ${this.data.carrierName}?`
    : `Refund ${etb(this.data.refundToShipper)} to ${this.data.shipperName}?`);

  continue(): void {
    if (!this.outcome()) return this.problem.set('Choose release or refund.');
    if (!this.note().trim()) return this.problem.set('Write a note: both parties will see it.');
    this.problem.set(null);
    this.step.set('confirm');
  }

  confirm(): void {
    this.ref.close({ outcome: this.outcome()!, note: this.note().trim() });
  }
}
