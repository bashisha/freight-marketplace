import { Component, computed, inject, signal } from '@angular/core';
import {
  IonBackButton, IonButton, IonButtons, IonCheckbox, IonContent, IonHeader, IonInput, IonItem, IonLabel, IonList, IonListHeader,
  IonNote, IonTitle, IonToggle, IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { CarrierView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { formatPhoneHint } from '../../core/auth/phone-format';
import { SessionService } from '../../core/auth/session.service';

/** The carrier's people. Owners invite drivers, decide who may bid, and remove people; everyone else can look. */
@Component({
  selector: 'app-drivers',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonList, IonListHeader, IonItem, IonLabel, IonInput,
    IonCheckbox, IonToggle, IonButton, IonNote, TranslatePipe,
  ],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button defaultHref="/c/setup" /></ion-buttons>
        <ion-title>{{ 'drivers.title' | translate }}</ion-title>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      @if (error()) { <ion-note color="danger" role="alert" style="display:block">{{ error() }}</ion-note> }
      @if (message()) { <ion-note color="success" role="status" style="display:block">{{ message() }}</ion-note> }
      <ion-list>
        @for (m of carrier()?.members ?? []; track m.userId) {
          <ion-item>
            <ion-label>
              <h3>{{ m.displayName || m.phone }}</h3>
              <p>{{ (m.isOwner ? 'drivers.owner' : 'drivers.driver') | translate }} @if (!m.isOwner && m.canBid) { · {{ 'drivers.canBid' | translate }} }</p>
            </ion-label>
            @if (isOwner() && !m.isOwner) {
              <ion-toggle slot="end" [checked]="m.canBid" (ionChange)="toggleCanBid(m.userId, $any($event).detail.checked)"
                [attr.aria-label]="'drivers.canBid' | translate" />
              <ion-button slot="end" fill="clear" color="danger" (click)="remove(m.userId)">{{ 'drivers.remove' | translate }}</ion-button>
            }
          </ion-item>
        }
      </ion-list>
      @if (isOwner()) {
        <ion-list>
          <ion-list-header>{{ 'drivers.invite' | translate }}</ion-list-header>
          <ion-item><ion-input type="tel" [label]="'auth.phoneLabel' | translate" labelPlacement="stacked" placeholder="09XX XXX XXX"
            [value]="invitePhone()" (ionInput)="invitePhone.set($any($event).detail.value ?? '')" /></ion-item>
          <ion-item><ion-checkbox [checked]="inviteCanBid()" (ionChange)="inviteCanBid.set($any($event).detail.checked)">{{ 'drivers.inviteCanBid' | translate }}</ion-checkbox></ion-item>
        </ion-list>
        <p><small>{{ 'drivers.inviteHelp' | translate }}</small></p>
        <ion-button expand="block" [disabled]="!formatPhone(invitePhone()) || busy()" (click)="invite()">{{ 'drivers.sendInvite' | translate }}</ion-button>
      }
    </ion-content>
  `,
})
export class DriversPage implements ViewWillEnter {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);
  private readonly translate = inject(TranslateService);

  readonly carrier = signal<CarrierView | null>(null);
  readonly isOwner = computed(() => !!this.carrier()?.members.find((m) => m.userId === this.session.userId())?.isOwner);
  readonly invitePhone = signal('');
  readonly inviteCanBid = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly message = signal<string | null>(null);
  readonly formatPhone = formatPhoneHint;

  ionViewWillEnter(): void {
    void this.refresh();
  }

  async refresh(): Promise<void> {
    try {
      this.carrier.set(await firstValueFrom(this.api.myCarrier()));
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    }
  }

  async toggleCanBid(userId: string, canBid: boolean): Promise<void> {
    await this.run(() => firstValueFrom(this.api.setCanBid(userId, canBid), { defaultValue: undefined }));
  }

  async remove(userId: string): Promise<void> {
    await this.run(() => firstValueFrom(this.api.removeMember(userId), { defaultValue: undefined }));
  }

  async invite(): Promise<void> {
    const phone = formatPhoneHint(this.invitePhone());
    if (!phone) return;
    await this.run(async () => {
      await firstValueFrom(this.api.inviteDriver(phone, this.inviteCanBid()));
      this.invitePhone.set('');
      this.message.set(this.translate.instant('drivers.invited'));
    });
  }

  private async run(work: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    try {
      await work();
      await this.refresh();
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
