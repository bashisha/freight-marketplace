import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Router } from '@angular/router';

import { ApiError } from '../../core/api-error';
import { SessionService } from '../../core/session.service';

const MESSAGES: Record<string, string> = {
  totp_setup_required: "Two-step sign-in isn't set up yet. Open the setup link an Admin gave you.",
  login_locked: 'Too many wrong attempts. Wait 15 minutes, then try again.',
};

/** Email, password and the 6-digit code from the authenticator app. */
@Component({
  selector: 'adm-login',
  imports: [MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <mat-card class="card">
      <mat-card-header><mat-card-title>Freight staff sign-in</mat-card-title></mat-card-header>
      <mat-card-content>
        @if (session.notice(); as notice) { <p class="notice">{{ notice }}</p> }
        <mat-form-field appearance="outline">
          <mat-label>Email</mat-label>
          <input matInput name="email" type="email" autocomplete="username" [value]="email()" (input)="email.set(value($event))" />
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>Password</mat-label>
          <input matInput name="password" type="password" autocomplete="current-password" (input)="password.set(value($event))" />
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label>Code from your authenticator app</mat-label>
          <input matInput name="code" inputmode="numeric" maxlength="6" autocomplete="one-time-code"
                 (input)="code.set(value($event))" (keydown.enter)="signIn()" />
        </mat-form-field>
        @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
      </mat-card-content>
      <mat-card-actions>
        <button mat-flat-button type="button" [disabled]="busy()" (click)="signIn()">Sign in</button>
      </mat-card-actions>
    </mat-card>
  `,
  styles: `
    .card { max-width: 420px; margin: 10vh auto; }
    mat-form-field { display: block; }
    .notice { background: #fff4e5; padding: 8px 12px; border-radius: 4px; }
    .error { color: #b3261e; }
  `,
})
export class LoginPage {
  readonly session = inject(SessionService);
  private readonly router = inject(Router);
  readonly email = signal(this.session.prefillEmail());
  readonly password = signal('');
  readonly code = signal('');
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);

  value(e: Event): string {
    return (e.target as HTMLInputElement).value;
  }

  async signIn(): Promise<void> {
    if (this.busy()) return;
    this.error.set(null);
    this.busy.set(true);
    try {
      await this.session.signIn(this.email().trim(), this.password(), this.code().trim());
      await this.router.navigate(['/queue']);
    } catch (e) {
      const err = ApiError.from(e);
      this.error.set(MESSAGES[err.code] ?? err.message);
    } finally {
      this.busy.set(false);
    }
  }
}
