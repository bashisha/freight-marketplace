import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { SessionService } from '../../core/session.service';

/** The signed-in person's own account: who they are, and changing their password. */
@Component({
  selector: 'adm-account',
  imports: [MatButtonModule],
  template: `
    <h1>My account</h1>
    @if (session.me(); as me) { <p>{{ me.name }} · {{ me.email }} · {{ me.role }}</p> }
    <h3>Change password</h3>
    <div class="form">
      <label>Current password <input name="current" type="password" autocomplete="current-password" (input)="current.set($any($event.target).value)" /></label>
      <label>New password <input name="next" type="password" autocomplete="new-password" (input)="next.set($any($event.target).value)" /></label>
      <label>Repeat the new password <input name="repeat" type="password" autocomplete="new-password" (input)="repeat.set($any($event.target).value)" /></label>
      <p class="muted">At least 12 characters, with upper- and lower-case letters, a digit and a symbol.</p>
      @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
      @if (done()) { <p role="status">Password changed.</p> }
      <button mat-flat-button type="button" [disabled]="busy()" (click)="change()">Change password</button>
    </div>
  `,
  styles: `.form { display: grid; gap: 10px; max-width: 360px; } label { display: grid; gap: 4px; } input { padding: 6px 8px; font: inherit; }`,
})
export class AccountPage {
  private readonly api = inject(ApiService);
  readonly session = inject(SessionService);
  readonly current = signal('');
  readonly next = signal('');
  readonly repeat = signal('');
  readonly error = signal<string | null>(null);
  readonly done = signal(false);
  readonly busy = signal(false);

  async change(): Promise<void> {
    this.done.set(false);
    if (this.next() !== this.repeat()) return this.error.set("The new passwords don't match.");
    this.error.set(null);
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.changePassword(this.current(), this.next()), { defaultValue: undefined });
      this.done.set(true);
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    } finally {
      this.busy.set(false);
    }
  }
}
