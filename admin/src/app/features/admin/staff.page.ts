import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { firstValueFrom, Observable } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { StaffRole, StaffRow } from '../../core/api.types';
import { eat } from '../../core/format';
import { SessionService } from '../../core/session.service';
import { ConfirmDialogComponent, ConfirmDialogData, LinkDialogComponent, LinkDialogData } from './dialogs';

/** Name, email and role for a new staff member; closes with what the API returned (including the one-time link). */
@Component({
  selector: 'adm-add-staff-dialog',
  imports: [MatDialogModule, MatButtonModule],
  template: `
    <h2 mat-dialog-title>Add staff</h2>
    <mat-dialog-content class="form">
      <label>Name <input name="name" (input)="name.set($any($event.target).value)" /></label>
      <label>Email <input name="email" type="email" (input)="email.set($any($event.target).value)" /></label>
      <label>Role
        <select name="role" [value]="role()" (change)="role.set($any($event.target).value)">
          <option value="Support">Support — verification, disputes, look-ups</option>
          <option value="Admin">Admin — everything, including money and staff</option>
        </select>
      </label>
      @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" (click)="ref.close()">Cancel</button>
      <button mat-flat-button type="button" [disabled]="busy()" (click)="add()">Add</button>
    </mat-dialog-actions>
  `,
  styles: `.form { display: grid; gap: 12px; min-width: 380px; } label { display: grid; gap: 4px; } input, select { padding: 6px 8px; font: inherit; }`,
})
export class AddStaffDialogComponent {
  private readonly api = inject(ApiService);
  readonly ref = inject<MatDialogRef<AddStaffDialogComponent, { name: string; setupUrl: string }>>(MatDialogRef);
  readonly name = signal('');
  readonly email = signal('');
  readonly role = signal<StaffRole>('Support');
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);

  async add(): Promise<void> {
    const name = this.name().trim();
    const email = this.email().trim();
    if (!name || !email.includes('@')) return this.error.set('Enter a name and an email address.');
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.api.addStaff(email, name, this.role()));
      this.ref.close({ name, setupUrl: res.setupUrl });
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    } finally {
      this.busy.set(false);
    }
  }
}

/** Staff accounts: add (one-time setup link), change role, disable/enable, reset the authenticator. Never yourself. */
@Component({
  selector: 'adm-staff',
  imports: [MatButtonModule, MatSnackBarModule],
  template: `
    <h1>Staff</h1>
    <button mat-flat-button type="button" (click)="add()">Add staff…</button>
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    <table class="dense">
      <thead><tr><th>Name</th><th>Email</th><th>Role</th><th>Status</th><th>Last sign-in</th><th></th></tr></thead>
      <tbody>
        @for (s of rows(); track s.id) {
          <tr class="staff">
            <td>{{ s.name }}@if (s.id === meId) { (you) }</td><td>{{ s.email }}</td><td>{{ s.role }}</td>
            <td>{{ s.status === 'SetupPending' ? 'Setup not finished' : s.status }}</td><td>{{ eat(s.lastSignInAt) }}</td>
            <td class="actions">
              <button mat-button type="button" [disabled]="s.id === meId" (click)="changeRole(s)">{{ s.role === 'Admin' ? 'Make Support' : 'Make Admin' }}</button>
              @if (s.status === 'Disabled') {
                <button mat-button type="button" (click)="enable(s)">Enable</button>
              } @else {
                <button mat-button color="warn" type="button" [disabled]="s.id === meId" (click)="disable(s)">Disable</button>
              }
              <button mat-button type="button" [disabled]="s.id === meId" (click)="reset2fa(s)">Reset 2FA</button>
            </td>
          </tr>
        } @empty { <tr><td colspan="6" class="muted">No staff yet.</td></tr> }
      </tbody>
    </table>
  `,
  styles: `
    table { border-collapse: collapse; margin-top: 12px; }
    th, td { text-align: left; padding: 5px 10px; border-bottom: 1px solid #eee; }
    .actions { white-space: nowrap; }
  `,
})
export class StaffPage {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  readonly meId = inject(SessionService).me()?.id;
  readonly eat = eat;
  readonly rows = signal<StaffRow[]>([]);
  readonly error = signal<string | null>(null);

  constructor() {
    void this.load();
  }

  async add(): Promise<void> {
    const added = await firstValueFrom(this.dialog.open(AddStaffDialogComponent).afterClosed());
    if (!added) return;
    await this.showLink({ title: 'Staff member added', who: added.name, url: added.setupUrl });
    await this.load();
  }

  async changeRole(s: StaffRow): Promise<void> {
    const role: StaffRole = s.role === 'Admin' ? 'Support' : 'Admin';
    if (await this.confirm({ title: `Make ${s.name} ${role}?`, lines: [role === 'Admin'
      ? 'Admins can change money settings, retry payouts, suspend people and manage staff.'
      : 'Support staff can verify documents, resolve disputes and look things up.'], confirm: `Make ${role}` }))
      await this.run(this.api.changeRole(s.id, role), `${s.name} is now ${role}`);
  }

  async disable(s: StaffRow): Promise<void> {
    if (await this.confirm({ title: `Disable ${s.name}?`, lines: ["They are signed out at once and can't sign in until enabled again."], confirm: 'Disable', danger: true }))
      await this.run(this.api.disableStaff(s.id), `${s.name} disabled`);
  }

  async enable(s: StaffRow): Promise<void> {
    await this.run(this.api.enableStaff(s.id), `${s.name} enabled`);
  }

  async reset2fa(s: StaffRow): Promise<void> {
    if (!await this.confirm({ title: `Reset two-step sign-in for ${s.name}?`, lines: ['Use this when they lost their phone. They are signed out and must set up again from a new link.'], confirm: 'Reset' }))
      return;
    try {
      const res = await firstValueFrom(this.api.reset2fa(s.id));
      await this.showLink({ title: 'New setup link', who: s.name, url: res.setupUrl });
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
    await this.load();
  }

  private confirm(data: ConfirmDialogData): Promise<boolean | undefined> {
    return firstValueFrom(this.dialog.open<ConfirmDialogComponent, ConfirmDialogData, boolean>(ConfirmDialogComponent, { data }).afterClosed());
  }

  private showLink(data: LinkDialogData): Promise<unknown> {
    return firstValueFrom(this.dialog.open<LinkDialogComponent, LinkDialogData>(LinkDialogComponent, { data, disableClose: true }).afterClosed());
  }

  private async run(call: Observable<void>, done: string): Promise<void> {
    this.error.set(null);
    try {
      await firstValueFrom(call, { defaultValue: undefined });
      this.snack.open(done, undefined, { duration: 2500 });
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
    await this.load();
  }

  private async load(): Promise<void> {
    try {
      this.rows.set(await firstValueFrom(this.api.staff()));
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }
}

