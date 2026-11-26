import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  IonButton, IonCheckbox, IonContent, IonHeader, IonIcon, IonInput, IonItem, IonLabel, IonList, IonListHeader, IonNote,
  IonTitle, IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { addIcons } from 'ionicons';
import { alertCircle, checkmarkCircle, closeCircle, timeOutline } from 'ionicons/icons';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { DocumentItem, PayoutAccountItem } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { SessionService } from '../../core/auth/session.service';
import { RoleService } from '../../core/context/role.service';
import { buildChecklist, CheckState } from './checklist';

const ICONS: Record<CheckState, { name: string; color: string }> = {
  approved: { name: 'checkmark-circle', color: 'success' },
  pending: { name: 'time-outline', color: 'warning' },
  rejected: { name: 'close-circle', color: 'danger' },
  missing: { name: 'alert-circle', color: 'medium' },
};

/** Carrier home: create the carrier, then a checklist of everything needed before bidding, with links to fix each. */
@Component({
  selector: 'app-carrier-setup',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonTitle, IonContent, IonList, IonListHeader, IonItem, IonLabel, IonInput, IonCheckbox, IonButton,
    IonNote, IonIcon, RouterLink, TranslatePipe,
  ],
  template: `
    <ion-header><ion-toolbar><ion-title>{{ (roles.carrier()?.name ?? ('setup.title' | translate)) }}</ion-title></ion-toolbar></ion-header>
    <ion-content class="ion-padding">
      @if (error()) { <ion-note color="danger" role="alert">{{ error() }}</ion-note> }
      @if (!roles.isCarrier()) {
        <p>{{ 'setup.intro' | translate }}</p>
        <ion-list>
          <ion-item><ion-input [label]="'setup.name' | translate" labelPlacement="stacked" maxlength="120"
            [value]="name()" (ionInput)="name.set($any($event).detail.value ?? '')" /></ion-item>
          <ion-item><ion-checkbox [checked]="isCompany()" (ionChange)="isCompany.set($any($event).detail.checked)">{{ 'setup.isCompany' | translate }}</ion-checkbox></ion-item>
          <ion-item><ion-checkbox [checked]="ownerAlsoDrives()" (ionChange)="ownerAlsoDrives.set($any($event).detail.checked)">{{ 'setup.alsoDrive' | translate }}</ion-checkbox></ion-item>
        </ion-list>
        <ion-button expand="block" [disabled]="!name().trim() || busy()" (click)="create()">{{ 'setup.create' | translate }}</ion-button>
      } @else {
        <p>{{ (ready() ? 'setup.ready' : 'setup.todo') | translate }}</p>
        <ion-list>
          @for (item of items(); track item.key) {
            <ion-item [routerLink]="item.link" [queryParams]="item.queryParams" detail>
              <ion-icon slot="start" [name]="icons[item.state].name" [color]="icons[item.state].color" />
              <ion-label class="ion-text-wrap">
                <h3>{{ item.label | translate }} @if (item.detail) { · {{ item.detail }} }</h3>
                <p>{{ 'checklist.state.' + item.state | translate }} @if (item.reason) { — {{ item.reason }} }</p>
              </ion-label>
            </ion-item>
          }
        </ion-list>
        <ion-list>
          <ion-list-header>{{ 'setup.manage' | translate }}</ion-list-header>
          @if (roles.isOwner()) { <ion-item routerLink="/c/trucks" detail><ion-label>{{ 'setup.trucks' | translate }}</ion-label></ion-item> }
          <ion-item routerLink="/c/documents" detail><ion-label>{{ 'setup.documents' | translate }}</ion-label></ion-item>
          <ion-item routerLink="/c/drivers" detail><ion-label>{{ 'setup.drivers' | translate }}</ion-label></ion-item>
          @if (roles.isOwner()) { <ion-item routerLink="/c/payout" detail><ion-label>{{ 'setup.payout' | translate }}</ion-label></ion-item> }
        </ion-list>
      }
    </ion-content>
  `,
})
export class SetupPage implements ViewWillEnter {
  readonly roles = inject(RoleService);
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);

  readonly icons = ICONS;
  readonly name = signal('');
  readonly isCompany = signal(false);
  readonly ownerAlsoDrives = signal(true);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  private readonly docs = signal<DocumentItem[]>([]);
  private readonly payoutAccounts = signal<PayoutAccountItem[]>([]);

  readonly items = computed(() => {
    const carrier = this.roles.carrier();
    return carrier
      ? buildChecklist({ userId: this.session.userId(), carrier, docs: this.docs(), payoutAccounts: this.payoutAccounts(), today: new Date() })
      : [];
  });
  readonly ready = computed(() => this.items().length > 0 && this.items().every((i) => i.state === 'approved'));

  constructor() {
    addIcons({ checkmarkCircle, timeOutline, closeCircle, alertCircle });
  }

  ionViewWillEnter(): void {
    void this.refresh();
  }

  async refresh(): Promise<void> {
    this.error.set(null);
    try {
      await this.roles.refresh();
      if (!this.roles.isCarrier()) return;
      const [docs, accounts] = await Promise.all([
        firstValueFrom(this.api.myDocuments()),
        this.roles.isOwner() ? firstValueFrom(this.api.payoutAccounts()) : Promise.resolve([]),
      ]);
      this.docs.set(docs);
      this.payoutAccounts.set(accounts);
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    }
  }

  async create(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.createCarrier({ name: this.name().trim(), isCompany: this.isCompany(), ownerAlsoDrives: this.ownerAlsoDrives() }));
      await this.roles.setArea('carrier');
      await this.refresh();
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
