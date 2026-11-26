import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Router } from '@angular/router';
import * as QRCode from 'qrcode';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { SessionService } from '../../core/session.service';

const MESSAGES: Record<string, string> = {
  login_locked: 'Too many wrong attempts. Wait 15 minutes, then try again.',
};

/**
 * Email, password and the 6-digit code from the authenticator app. If the password is right but the authenticator was
 * never connected (the setup tab was closed after choosing a password), this page finishes that step instead of
 * sending the person back to a setup link that is already used.
 */
@Component({
  selector: 'adm-login',
  imports: [MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <mat-card class="card">
      <mat-card-header><mat-card-title>Freight staff sign-in</mat-card-title></mat-card-header>
      <mat-card-content>
        @if (session.notice(); as notice) { <p class="notice">{{ notice }}</p> }
        @if (!qr()) {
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
        } @else {
          <p>Your authenticator app isn't connected yet. Scan this code with it (Google Authenticator, Microsoft Authenticator…).</p>
          <img class="qr" [src]="qr()" alt="QR code for your authenticator app" width="200" height="200" />
          <p class="key">Can't scan? Enter this key: <code>{{ key() }}</code></p>
          <mat-form-field appearance="outline">
            <mat-label>6-digit code from the app</mat-label>
            <input matInput name="setupCode" inputmode="numeric" maxlength="6" autocomplete="one-time-code" (input)="setupCode.set(value($event))" />
          </mat-form-field>
        }
        @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
      </mat-card-content>
      <mat-card-actions>
        @if (!qr()) {
          <button mat-flat-button type="button" [disabled]="busy()" (click)="signIn()">Sign in</button>
        } @else {
          <button mat-flat-button type="button" [disabled]="busy()" (click)="finishSetup()">Finish setup</button>
        }
      </mat-card-actions>
    </mat-card>
  `,
  styles: `
    .card { max-width: 420px; margin: 10vh auto; }
    mat-form-field { display: block; }
    .notice { background: #fff4e5; padding: 8px 12px; border-radius: 4px; }
    .qr { display: block; margin: 8px auto; }
    .key code { user-select: all; }
    .error { color: #b3261e; }
  `,
})
export class LoginPage {
  readonly session = inject(SessionService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  readonly email = signal(this.session.prefillEmail());
  readonly password = signal('');
  readonly code = signal('');
  readonly setupCode = signal('');
  readonly qr = signal<string | null>(null);
  readonly key = signal('');
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);

  value(e: Event): string {
    return (e.target as HTMLInputElement).value;
  }

  async signIn(): Promise<void> {
    await this.run(async () => {
      try {
        await this.session.signIn(this.email().trim(), this.password(), this.code().trim());
        await this.router.navigate(['/queue']);
      } catch (e) {
        if (ApiError.from(e).code !== 'totp_setup_required') throw e;
        await this.startAuthenticatorSetup();
      }
    });
  }

  async finishSetup(): Promise<void> {
    await this.run(async () => {
      const email = this.email().trim();
      const code = this.setupCode().trim();
      await firstValueFrom(this.api.totpConfirm(email, this.password(), code), { defaultValue: undefined });
      await this.session.signIn(email, this.password(), code);
      await this.router.navigate(['/queue']);
    });
  }

  private async startAuthenticatorSetup(): Promise<void> {
    const totp = await firstValueFrom(this.api.totpSetup(this.email().trim(), this.password()));
    this.key.set(totp.setupKey);
    this.qr.set(`data:image/svg+xml;base64,${btoa(await QRCode.toString(totp.otpAuthUri, { type: 'svg', margin: 1 }))}`);
  }

  private async run(work: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.error.set(null);
    this.busy.set(true);
    try {
      await work();
    } catch (e) {
      const err = ApiError.from(e);
      this.error.set(MESSAGES[err.code] ?? err.message);
    } finally {
      this.busy.set(false);
    }
  }
}
