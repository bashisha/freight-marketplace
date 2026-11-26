import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router } from '@angular/router';
import * as QRCode from 'qrcode';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { SessionService } from '../../core/session.service';

/**
 * First-time (or reset) setup from the one-time link an Admin handed over: choose a password, then connect an
 * authenticator app by scanning the QR code, then confirm with a code. The token is in the link's #fragment.
 */
@Component({
  selector: 'adm-setup',
  imports: [MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <mat-card class="card">
      <mat-card-header><mat-card-title>Set up your staff account</mat-card-title></mat-card-header>
      <mat-card-content>
        @if (!token) {
          <p class="error">This link is incomplete. Copy the whole link from the Admin, including the part after #.</p>
        } @else if (step() === 'password') {
          <p>Choose a password of at least 12 characters, with upper- and lower-case letters, a digit and a symbol.</p>
          <mat-form-field appearance="outline">
            <mat-label>New password</mat-label>
            <input matInput name="password" type="password" autocomplete="new-password" (input)="password.set(value($event))" />
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Repeat the password</mat-label>
            <input matInput name="confirm" type="password" autocomplete="new-password" (input)="confirm.set(value($event))" />
          </mat-form-field>
        } @else {
          <p>Open an authenticator app (Google Authenticator, Microsoft Authenticator…) and scan this code.</p>
          @if (qr()) { <img class="qr" [src]="qr()" alt="QR code for your authenticator app" width="200" height="200" /> }
          <p class="key">Can't scan? Enter this key: <code>{{ key() }}</code></p>
          <mat-form-field appearance="outline">
            <mat-label>6-digit code from the app</mat-label>
            <input matInput name="code" inputmode="numeric" maxlength="6" autocomplete="one-time-code" (input)="code.set(value($event))" />
          </mat-form-field>
        }
        @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
      </mat-card-content>
      @if (token) {
        <mat-card-actions>
          @if (step() === 'password') {
            <button mat-flat-button type="button" [disabled]="busy()" (click)="savePassword()">Continue</button>
          } @else {
            <button mat-flat-button type="button" [disabled]="busy()" (click)="finish()">Finish setup</button>
          }
        </mat-card-actions>
      }
    </mat-card>
  `,
  styles: `
    .card { max-width: 460px; margin: 8vh auto; }
    mat-form-field { display: block; }
    .qr { display: block; margin: 8px auto; }
    .key code { user-select: all; }
    .error { color: #b3261e; }
  `,
})
export class SetupPage {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  readonly token = inject(ActivatedRoute).snapshot.fragment ?? '';

  readonly step = signal<'password' | 'authenticator'>('password');
  readonly password = signal('');
  readonly confirm = signal('');
  readonly code = signal('');
  readonly qr = signal<string | null>(null);
  readonly key = signal('');
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);
  private email = '';

  value(e: Event): string {
    return (e.target as HTMLInputElement).value;
  }

  async savePassword(): Promise<void> {
    if (this.password() !== this.confirm()) {
      this.error.set("The passwords don't match.");
      return;
    }
    await this.run(async () => {
      this.email = (await firstValueFrom(this.api.setupPassword(this.token, this.password()))).email;
      const totp = await firstValueFrom(this.api.totpSetup(this.email, this.password()));
      this.key.set(totp.setupKey);
      const svg = await QRCode.toString(totp.otpAuthUri, { type: 'svg', margin: 1 });
      this.qr.set(`data:image/svg+xml;base64,${btoa(svg)}`);
      this.step.set('authenticator');
    });
  }

  async finish(): Promise<void> {
    await this.run(async () => {
      await firstValueFrom(this.api.totpConfirm(this.email, this.password(), this.code().trim()));
      this.session.notice.set('Setup finished. Sign in with your email, password and a code from the app.');
      this.session.prefillEmail.set(this.email);
      await this.router.navigate(['/login']);
    });
  }

  private async run(work: () => Promise<void>): Promise<void> {
    this.error.set(null);
    this.busy.set(true);
    try {
      await work();
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    } finally {
      this.busy.set(false);
    }
  }
}
