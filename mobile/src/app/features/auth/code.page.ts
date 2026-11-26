import { Component, inject, OnDestroy, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import {
  IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonInput, IonNote, IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { ApiService } from '../../core/api/api.service';
import { SessionService } from '../../core/auth/session.service';

export const RESEND_AFTER_MS = 60_000;

@Component({
  selector: 'app-code',
  standalone: true,
  imports: [IonHeader, IonToolbar, IonTitle, IonButtons, IonBackButton, IonContent, IonInput, IonButton, IonNote, TranslatePipe],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button defaultHref="/auth/phone" /></ion-buttons>
        <ion-title>{{ 'auth.codeTitle' | translate }}</ion-title>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      <p>{{ 'auth.codeSentTo' | translate: { phone: phone } }}</p>
      <ion-input
        type="text" inputmode="numeric" autocomplete="one-time-code" maxlength="6" fill="outline" class="code"
        [label]="'auth.codeLabel' | translate" labelPlacement="stacked"
        [value]="code()" [disabled]="busy()" (ionInput)="onCode($any($event).detail.value ?? '')" />
      @if (error()) { <ion-note color="danger" class="error" role="alert">{{ error() }}</ion-note> }
      <ion-button fill="clear" [disabled]="!canResend()" (click)="resend()">{{ 'auth.resend' | translate }}</ion-button>
    </ion-content>
  `,
  styles: [`.error { display: block; margin-top: 8px; } .code { font-size: 1.4rem; } :host ::ng-deep .code input { letter-spacing: 0.4em; }`],
})
export class CodePage implements OnDestroy {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);
  private timer: ReturnType<typeof setTimeout> | undefined;

  readonly phone = inject(ActivatedRoute).snapshot.queryParamMap.get('phone') ?? '';
  readonly code = signal('');
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly canResend = signal(false);

  constructor() {
    this.startResendTimer();
  }

  /** Called on every keystroke; submits automatically on the sixth digit. */
  async onCode(value: string): Promise<void> {
    const digits = value.replace(/\D/g, '').slice(0, 6);
    this.code.set(digits);
    if (digits.length === 6) await this.submit(digits);
  }

  async resend(): Promise<void> {
    if (!this.canResend()) return;
    this.error.set(null);
    try {
      await firstValueFrom(this.api.requestOtp(this.phone), { defaultValue: undefined });
      this.startResendTimer();
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    }
  }

  ngOnDestroy(): void {
    clearTimeout(this.timer);
  }

  private async submit(code: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      const tokens = await firstValueFrom(this.api.verifyOtp(this.phone, code));
      await this.session.setTokens(tokens);
      await this.session.loadMe();
      await this.router.navigate(['/start'], { replaceUrl: true });
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
      this.code.set('');
    } finally {
      this.busy.set(false);
    }
  }

  private startResendTimer(): void {
    this.canResend.set(false);
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.canResend.set(true), RESEND_AFTER_MS);
  }
}
