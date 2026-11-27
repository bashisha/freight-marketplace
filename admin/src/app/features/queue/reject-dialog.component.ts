import { Component, computed, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';

export interface RejectDialogData { title: string; confirm: string; reasons: string[] }

export const DOCUMENT_REASONS = ['Unreadable photo', 'Expired', "Name doesn't match", 'Wrong document type', 'Other'];
export const PAYOUT_REASONS = ["Name doesn't match the verified owner", 'Wrong account number', 'Other'];

/**
 * Pick a reason and/or explain; the person sees the result and fixes it. Closes with the text to send, or nothing.
 * Its state lives here, so list refreshes behind it never reset what the person has typed.
 */
@Component({
  selector: 'adm-reject-dialog',
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ data.title }}</h2>
    <mat-dialog-content>
      <fieldset class="reasons">
        <legend>Reason</legend>
        @for (r of data.reasons; track r) {
          <label><input type="radio" name="reason" [value]="r" [checked]="preset() === r" (change)="preset.set(r)" /> {{ r }}</label>
        }
      </fieldset>
      <label class="text">
        Explain (the person will see this){{ textRequired() ? '' : ' — optional' }}
        <textarea name="reasonText" rows="3" (input)="text.set($any($event.target).value)"></textarea>
      </label>
      @if (showError() && !result()) { <p class="error">Choose a reason or explain what is wrong.</p> }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="ref.close()">Cancel</button>
      <button mat-flat-button color="warn" type="button" (click)="confirm()">{{ data.confirm }}</button>
    </mat-dialog-actions>
  `,
  styles: `
    .reasons { border: none; padding: 0; margin: 0 0 12px; display: grid; gap: 4px; }
    .text { display: grid; gap: 4px; }
    textarea { width: 100%; min-width: 380px; font: inherit; }
  `,
})
export class RejectDialogComponent {
  readonly data = inject<RejectDialogData>(MAT_DIALOG_DATA);
  readonly ref = inject<MatDialogRef<RejectDialogComponent, string>>(MatDialogRef);
  readonly preset = signal('');
  readonly text = signal('');
  readonly showError = signal(false);
  readonly textRequired = computed(() => this.preset() === '' || this.preset() === 'Other');

  /** "Expired: renewed one is in the post", a reason alone, or the explanation alone. */
  readonly result = computed(() => {
    const text = this.text().trim();
    const preset = this.preset();
    if (preset && preset !== 'Other') return text ? `${preset}: ${text}` : preset;
    return text;
  });

  confirm(): void {
    if (!this.result()) {
      this.showError.set(true);
      return;
    }
    this.ref.close(this.result());
  }
}
