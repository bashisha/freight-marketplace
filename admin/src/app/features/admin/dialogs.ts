import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';

export interface NoteDialogData { title: string; label: string; missing: string; confirm?: string }

/** Asks for a required note (e.g. how a refund was made by hand). Closes with the note, or nothing. */
@Component({
  selector: 'adm-note-dialog',
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ data.title }}</h2>
    <mat-dialog-content>
      <label class="field">{{ data.label }}
        <textarea name="note" rows="3" (input)="note.set($any($event.target).value)"></textarea>
      </label>
      @if (showMissing()) { <p class="error" role="alert">{{ data.missing }}</p> }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="ref.close()">Cancel</button>
      <button mat-flat-button type="button" (click)="save()">{{ data.confirm ?? 'Save' }}</button>
    </mat-dialog-actions>
  `,
  styles: `.field { display: grid; gap: 4px; } textarea { width: 100%; min-width: 400px; font: inherit; }`,
})
export class NoteDialogComponent {
  readonly data = inject<NoteDialogData>(MAT_DIALOG_DATA);
  readonly ref = inject<MatDialogRef<NoteDialogComponent, string>>(MatDialogRef);
  readonly note = signal('');
  readonly showMissing = signal(false);

  save(): void {
    const note = this.note().trim();
    if (!note) return this.showMissing.set(true);
    this.ref.close(note);
  }
}

export interface ConfirmDialogData { title: string; lines: string[]; footnote?: string; confirm: string; danger?: boolean }

/** "Are you sure?" with the specifics spelled out. Closes with true to go ahead. */
@Component({
  selector: 'adm-confirm-dialog',
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ data.title }}</h2>
    <mat-dialog-content>
      @for (line of data.lines; track $index) { <p>{{ line }}</p> }
      @if (data.footnote) { <p class="muted">{{ data.footnote }}</p> }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="ref.close(false)">Cancel</button>
      <button mat-flat-button [color]="data.danger ? 'warn' : 'primary'" type="button" (click)="ref.close(true)">{{ data.confirm }}</button>
    </mat-dialog-actions>
  `,
})
export class ConfirmDialogComponent {
  readonly data = inject<ConfirmDialogData>(MAT_DIALOG_DATA);
  readonly ref = inject<MatDialogRef<ConfirmDialogComponent, boolean>>(MatDialogRef);
}

export interface LinkDialogData { title: string; who: string; url: string }

/** Shows a one-time setup link to hand over. It is not stored anywhere in this app and can't be shown again. */
@Component({
  selector: 'adm-link-dialog',
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>{{ data.title }}</h2>
    <mat-dialog-content>
      <p>Give this link to {{ data.who }}. It works once, for 24 hours. It is shown only once: copy it now.</p>
      <p class="link"><code>{{ data.url }}</code></p>
      @if (copied()) { <p class="muted">Copied.</p> }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-stroked-button type="button" (click)="copy()">Copy link</button>
      <button mat-flat-button type="button" (click)="ref.close()">Done</button>
    </mat-dialog-actions>
  `,
  styles: `.link code { user-select: all; word-break: break-all; background: #f6f6f6; padding: 6px; display: block; }`,
})
export class LinkDialogComponent {
  readonly data = inject<LinkDialogData>(MAT_DIALOG_DATA);
  readonly ref = inject(MatDialogRef<LinkDialogComponent>);
  readonly copied = signal(false);

  async copy(): Promise<void> {
    await navigator.clipboard?.writeText(this.data.url);
    this.copied.set(true);
  }
}
