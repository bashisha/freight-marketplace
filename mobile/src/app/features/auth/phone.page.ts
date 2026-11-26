import { Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { IonButton, IonContent, IonHeader, IonInput, IonNote, IonTitle, IonToolbar } from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { ApiService } from '../../core/api/api.service';
import { formatPhoneHint } from '../../core/auth/phone-format';

@Component({
  selector: 'app-phone',
  standalone: true,
  imports: [IonHeader, IonToolbar, IonTitle, IonContent, IonInput, IonButton, IonNote, TranslatePipe],
  template: `
    <ion-header><ion-toolbar><ion-title>{{ 'auth.title' | translate }}</ion-title></ion-toolbar></ion-header>
    <ion-content class="ion-padding">
      <p>{{ 'auth.phoneIntro' | translate }}</p>
      <ion-input
        type="tel" inputmode="tel" autocomplete="tel" fill="outline"
        [label]="'auth.phoneLabel' | translate" labelPlacement="stacked" placeholder="09XX XXX XXX"
        [value]="phone()" (ionInput)="phone.set($any($event).detail.value ?? '')" (keyup.enter)="submit()" />
      @if (error()) { <ion-note color="danger" class="error" role="alert">{{ error() }}</ion-note> }
      <ion-button expand="block" class="ion-margin-top" [disabled]="!valid() || busy()" (click)="submit()">
        {{ 'common.continue' | translate }}
      </ion-button>
    </ion-content>
  `,
  styles: [`.error { display: block; margin-top: 8px; }`],
})
export class PhonePage {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  readonly phone = signal('');
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly normalized = computed(() => formatPhoneHint(this.phone()));
  readonly valid = computed(() => this.normalized() !== null);

  async submit(): Promise<void> {
    const phone = this.normalized();
    if (!phone || this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.requestOtp(phone), { defaultValue: undefined });
      await this.router.navigate(['/auth/code'], { queryParams: { phone } });
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
