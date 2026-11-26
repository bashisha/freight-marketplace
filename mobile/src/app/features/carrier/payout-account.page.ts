import { DatePipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import {
  IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonInput, IonItem, IonLabel, IonList, IonListHeader, IonNote,
  IonSegment, IonSegmentButton, IonSelect, IonSelectOption, IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { PayoutAccountItem, PayoutBank, PayoutKind } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { SessionService } from '../../core/auth/session.service';

/** Where the carrier gets paid. A change needs an SMS code and staff review, and waits 72 hours before use. */
@Component({
  selector: 'app-payout-account',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonSegment, IonSegmentButton, IonList, IonListHeader,
    IonItem, IonLabel, IonInput, IonSelect, IonSelectOption, IonButton, IonNote, DatePipe, TranslatePipe,
  ],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button defaultHref="/c/setup" /></ion-buttons>
        <ion-title>{{ 'payout.title' | translate }}</ion-title>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      <p>{{ 'payout.intro' | translate }}</p>
      <ion-segment [value]="kind()" (ionChange)="setKind($any($event).detail.value)">
        <ion-segment-button value="Telebirr"><ion-label>telebirr</ion-label></ion-segment-button>
        <ion-segment-button value="Bank"><ion-label>{{ 'payout.bank' | translate }}</ion-label></ion-segment-button>
      </ion-segment>
      <ion-list>
        @if (kind() === 'Bank') {
          <ion-item>
            <ion-select [label]="'payout.bank' | translate" labelPlacement="stacked" [value]="bankCode()" (ionChange)="bankCode.set($any($event).detail.value)">
              @for (b of banks(); track b.code) { <ion-select-option [value]="b.code">{{ b.name }}</ion-select-option> }
            </ion-select>
          </ion-item>
        }
        <ion-item>
          <ion-input [label]="(kind() === 'Telebirr' ? 'payout.telebirrNumber' : 'payout.accountNumber') | translate" labelPlacement="stacked"
            [type]="kind() === 'Telebirr' ? 'tel' : 'text'" inputmode="numeric"
            [value]="accountNumber()" (ionInput)="accountNumber.set($any($event).detail.value ?? '')" />
        </ion-item>
        <ion-item>
          <ion-input [label]="'payout.accountName' | translate" labelPlacement="stacked" maxlength="120"
            [value]="accountName()" (ionInput)="accountName.set($any($event).detail.value ?? '')" />
        </ion-item>
        <ion-item>
          <ion-input [label]="'payout.code' | translate" labelPlacement="stacked" inputmode="numeric" maxlength="6"
            [value]="otpCode()" (ionInput)="otpCode.set($any($event).detail.value ?? '')" />
          <ion-button slot="end" fill="clear" [disabled]="busy()" (click)="sendCode()">{{ 'payout.sendCode' | translate }}</ion-button>
        </ion-item>
      </ion-list>
      <p><small>{{ 'payout.holdNote' | translate }}</small></p>
      @if (error()) { <ion-note color="danger" role="alert" style="display:block">{{ error() }}</ion-note> }
      @if (message()) { <ion-note color="success" role="status" style="display:block">{{ message() }}</ion-note> }
      <ion-button expand="block" [disabled]="busy()" (click)="submit()">{{ 'payout.submit' | translate }}</ion-button>

      @if (accounts().length) {
        <ion-list>
          <ion-list-header>{{ 'payout.accounts' | translate }}</ion-list-header>
          @for (a of accounts(); track a.id) {
            <ion-item>
              <ion-label class="ion-text-wrap">
                <h3>{{ a.kind === 'Telebirr' ? 'telebirr' : a.bankCode }} · {{ a.accountNumber }}</h3>
                <p>{{ a.accountName }} · {{ 'checklist.state.' + a.status.toLowerCase() | translate }}
                  @if (a.rejectReason) { — {{ a.rejectReason }} }
                  @if (a.activeFrom) { · {{ 'payout.activeFrom' | translate: { date: (a.activeFrom | date: 'd MMM, HH:mm') } }} }</p>
              </ion-label>
            </ion-item>
          }
        </ion-list>
      }
    </ion-content>
  `,
})
export class PayoutAccountPage implements OnInit {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  private readonly translate = inject(TranslateService);

  readonly kind = signal<PayoutKind>('Telebirr');
  readonly bankCode = signal<string | null>(null);
  readonly accountNumber = signal('');
  readonly accountName = signal('');
  readonly otpCode = signal('');
  readonly banks = signal<PayoutBank[]>([]);
  readonly accounts = signal<PayoutAccountItem[]>([]);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly message = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    this.accountNumber.set(this.session.user()?.phone ?? '');
    this.accountName.set(this.session.user()?.displayName ?? '');
    const [banks, accounts] = await Promise.all([
      firstValueFrom(this.api.payoutBanks()).catch(() => []),
      firstValueFrom(this.api.payoutAccounts()).catch(() => []),
    ]);
    this.banks.set(banks);
    this.accounts.set(accounts);
  }

  setKind(kind: PayoutKind): void {
    this.kind.set(kind);
    this.accountNumber.set(kind === 'Telebirr' ? (this.session.user()?.phone ?? '') : '');
  }

  async sendCode(): Promise<void> {
    await this.run(async () => {
      await firstValueFrom(this.api.requestPayoutOtp(), { defaultValue: undefined });
      this.message.set(this.translate.instant('payout.codeSent'));
    });
  }

  async submit(): Promise<void> {
    const missing = this.kind() === 'Bank' && !this.bankCode() ? 'payout.errors.bank'
      : !this.accountNumber().trim() || !this.accountName().trim() ? 'payout.errors.details'
      : !/^\d{6}$/.test(this.otpCode().trim()) ? 'payout.errors.code' : null;
    if (missing) {
      this.error.set(this.translate.instant(missing));
      return;
    }
    await this.run(async () => {
      await firstValueFrom(this.api.submitPayoutAccount({
        kind: this.kind(), bankCode: this.kind() === 'Bank' ? this.bankCode() : null,
        accountNumber: this.accountNumber().trim(), accountName: this.accountName().trim(), otpCode: this.otpCode().trim(),
      }));
      this.otpCode.set('');
      this.message.set(this.translate.instant('payout.submitted'));
      this.accounts.set(await firstValueFrom(this.api.payoutAccounts()).catch(() => this.accounts()));
    });
  }

  private async run(work: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    try {
      await work();
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
