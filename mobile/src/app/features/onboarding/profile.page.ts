import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import {
  IonButton, IonContent, IonHeader, IonInput, IonItem, IonLabel, IonList, IonNote, IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { ApiService } from '../../core/api/api.service';
import { SessionService } from '../../core/auth/session.service';
import { RoleService } from '../../core/context/role.service';
import { PushService } from '../../core/device/push.service';
import { clearUserData } from '../../core/storage/local-data';

@Component({
  selector: 'app-profile',
  standalone: true,
  imports: [IonHeader, IonToolbar, IonTitle, IonContent, IonList, IonItem, IonLabel, IonInput, IonButton, IonNote, TranslatePipe],
  template: `
    <ion-header><ion-toolbar><ion-title>{{ 'profile.title' | translate }}</ion-title></ion-toolbar></ion-header>
    <ion-content class="ion-padding">
      <ion-list>
        <ion-item>
          <ion-input [label]="'profile.name' | translate" labelPlacement="stacked" maxlength="100"
            [value]="displayName()" (ionInput)="displayName.set($any($event).detail.value ?? '')" />
        </ion-item>
        <ion-item><ion-label>{{ 'profile.phone' | translate }}</ion-label><ion-note slot="end">{{ session.user()?.phone }}</ion-note></ion-item>
        <ion-item><ion-label>{{ 'profile.language' | translate }}</ion-label><ion-note slot="end">ትግርኛ</ion-note></ion-item>
      </ion-list>
      @if (message()) { <ion-note [color]="messageIsError() ? 'danger' : 'success'" role="status">{{ message() }}</ion-note> }
      <ion-button expand="block" (click)="save()" [disabled]="!displayName().trim()">{{ 'common.save' | translate }}</ion-button>
      <ion-button expand="block" fill="outline" (click)="switchArea()">
        {{ (otherArea() === 'shipper' ? 'profile.useAsShipper' : 'profile.useAsCarrier') | translate }}
      </ion-button>
      <ion-button expand="block" color="danger" fill="clear" (click)="signOut()">{{ 'profile.signOut' | translate }}</ion-button>
    </ion-content>
  `,
})
export class ProfilePage implements OnInit {
  readonly session = inject(SessionService);
  private readonly roles = inject(RoleService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly translate = inject(TranslateService);
  private readonly push = inject(PushService);

  readonly displayName = signal(this.session.user()?.displayName ?? '');
  readonly message = signal<string | null>(null);
  readonly messageIsError = signal(false);
  readonly otherArea = computed(() => (this.roles.area() === 'shipper' ? 'carrier' : 'shipper'));

  async ngOnInit(): Promise<void> {
    if (!this.session.user()) {
      const me = await this.session.loadMe().catch(() => null);
      if (me?.displayName) this.displayName.set(me.displayName);
    }
  }

  async save(): Promise<void> {
    const name = this.displayName().trim();
    try {
      await firstValueFrom(this.api.updateMe(name), { defaultValue: undefined });
      await this.session.loadMe();
      this.show('profile.saved', false);
    } catch (e) {
      this.message.set(e instanceof ApiError ? e.message : String(e));
      this.messageIsError.set(true);
    }
  }

  /** Every user can use both areas; the carrier area starts with setup if they aren't in a carrier yet. */
  async switchArea(): Promise<void> {
    const next = this.otherArea();
    await this.roles.setArea(next);
    const target = next === 'shipper' ? ['/s'] : this.roles.isCarrier() ? ['/c'] : ['/c/setup'];
    await this.router.navigate(target, { replaceUrl: true });
  }

  /** Signs out on the server when possible, and always locally (works offline). */
  async signOut(): Promise<void> {
    await this.push.unregister();
    const refresh = this.session.currentRefreshToken();
    if (refresh) await firstValueFrom(this.api.logout(refresh), { defaultValue: undefined }).catch(() => undefined);
    await clearUserData();
    this.roles.reset();
    await this.session.signOut('user');
  }

  private show(key: string, isError: boolean): void {
    this.message.set(this.translate.instant(key) as string);
    this.messageIsError.set(isError);
  }
}
