import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { PlatformSettings } from '../../core/api.types';
import { ConfirmDialogComponent, ConfirmDialogData } from './dialogs';

interface Field { key: string; label: string; unit: string; step: string; group: string }

const FIELDS: Field[] = [
  { key: 'commissionPercent', label: 'Commission', unit: '%', step: '0.1', group: 'Money (applies to new awards only)' },
  { key: 'collectionFeePercent', label: 'Chapa collection fee', unit: '%', step: '0.01', group: 'Money (applies to new awards only)' },
  { key: 'transferFeePercent', label: 'Chapa transfer fee', unit: '%', step: '0.01', group: 'Money (applies to new awards only)' },
  { key: 'transferFeeFlat', label: 'Chapa transfer fee (flat)', unit: 'ETB', step: '0.01', group: 'Money (applies to new awards only)' },
  { key: 'defaultRadiusKm', label: 'Search radius (default)', unit: 'km', step: '1', group: 'Finding loads' },
  { key: 'minRadiusKm', label: 'Search radius (minimum)', unit: 'km', step: '1', group: 'Finding loads' },
  { key: 'maxRadiusKm', label: 'Search radius (maximum)', unit: 'km', step: '1', group: 'Finding loads' },
  { key: 'autoReleaseHours', label: 'Auto-release after delivery', unit: 'hours', step: '1', group: 'Time limits' },
  { key: 'paymentTimeoutMinutes', label: 'Time to pay after award', unit: 'minutes', step: '1', group: 'Time limits' },
  { key: 'awardGraceHours', label: 'Award grace after bids close', unit: 'hours', step: '1', group: 'Time limits' },
  { key: 'payoutAccountHoldHours', label: 'Hold on a new payout account', unit: 'hours', step: '1', group: 'Time limits' },
];

/** Platform settings. Saving shows exactly what changes and asks to confirm. */
@Component({
  selector: 'adm-settings',
  imports: [MatButtonModule, MatSnackBarModule, RouterLink],
  template: `
    <h1>Settings</h1>
    <p><a routerLink="/settings/types">Truck and cargo types →</a></p>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (current()) {
      @for (group of groups; track group) {
        <h3>{{ group }}</h3>
        <div class="grid">
          @for (f of fieldsIn(group); track f.key) {
            <label>{{ f.label }} ({{ f.unit }})
              <input type="number" [name]="f.key" [step]="f.step" [value]="draft()[f.key]" (input)="set(f.key, $any($event.target).value)" />
            </label>
          }
        </div>
      }
      <div class="actions">
        <button mat-flat-button type="button" [disabled]="busy()" (click)="save()">Save…</button>
        <button mat-button type="button" (click)="reset()">Undo changes</button>
      </div>
    } @else if (!error()) {
      <p class="muted">Loading…</p>
    }
  `,
  styles: `
    .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 12px; }
    label { display: grid; gap: 4px; font-size: 13px; color: #5f6368; }
    input { padding: 6px 8px; font: inherit; color: #000; }
    .actions { display: flex; gap: 8px; margin-top: 20px; }
  `,
})
export class SettingsPage {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  readonly groups = [...new Set(FIELDS.map((f) => f.group))];
  readonly current = signal<PlatformSettings | null>(null);
  readonly draft = signal<PlatformSettings>({});
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  constructor() {
    void this.load();
  }

  fieldsIn(group: string): Field[] {
    return FIELDS.filter((f) => f.group === group);
  }

  set(key: string, value: string): void {
    this.draft.update((d) => ({ ...d, [key]: value === '' ? NaN : Number(value) }));
  }

  reset(): void {
    this.draft.set({ ...this.current()! });
  }

  async save(): Promise<void> {
    const before = this.current()!;
    const after = this.draft();
    const changed = FIELDS.filter((f) => after[f.key] !== before[f.key]);
    if (changed.some((f) => Number.isNaN(after[f.key]))) return this.error.set('Fill in every field with a number.');
    if (!changed.length) return void this.snack.open('Nothing changed', undefined, { duration: 2000 });
    const data: ConfirmDialogData = {
      title: 'Save these changes?',
      lines: changed.map((f) => `${f.label}: ${before[f.key]} ${f.unit} → ${after[f.key]} ${f.unit}`),
      footnote: 'Commission and fee changes apply to new awards only; loads already awarded keep their rates.',
      confirm: 'Confirm',
    };
    const ok = await firstValueFrom(this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, { data }).afterClosed());
    if (!ok) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.saveSettings(after), { defaultValue: undefined });
      this.snack.open('Settings saved', undefined, { duration: 2500 });
      await this.load();
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      const s = await firstValueFrom(this.api.settings());
      this.current.set(s);
      this.draft.set({ ...s });
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }
}
