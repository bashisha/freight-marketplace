import { Component, inject, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import {
  IonButton, IonCard, IonCardContent, IonCardHeader, IonCardTitle, IonContent, IonHeader, IonNote, IonSpinner, IonTitle,
  IonToolbar,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { ApiService } from '../../core/api/api.service';
import { Area, RoleService } from '../../core/context/role.service';

/** First screen after sign-in: sends known users to their area; otherwise shows invitations or the role choice. */
@Component({
  selector: 'app-welcome',
  standalone: true,
  imports: [IonHeader, IonToolbar, IonTitle, IonContent, IonCard, IonCardHeader, IonCardTitle, IonCardContent, IonButton, IonNote, IonSpinner, TranslatePipe],
  template: `
    <ion-header><ion-toolbar><ion-title>{{ 'app.name' | translate }}</ion-title></ion-toolbar></ion-header>
    <ion-content class="ion-padding">
      @if (loading()) {
        <ion-spinner />
      } @else {
        @if (error()) { <ion-note color="danger" role="alert">{{ error() }}</ion-note>
          <ion-button fill="clear" (click)="ngOnInit()">{{ 'common.retry' | translate }}</ion-button> }
        @for (inv of roles.pendingInvitations(); track inv.id) {
          <ion-card>
            <ion-card-header><ion-card-title>{{ 'welcome.invitedBy' | translate: { carrier: inv.carrierName } }}</ion-card-title></ion-card-header>
            <ion-card-content>
              <p>{{ (inv.canBid ? 'welcome.inviteCanBid' : 'welcome.inviteDriver') | translate }}</p>
              <ion-button (click)="accept(inv.id)" [disabled]="busy()">{{ 'welcome.accept' | translate }}</ion-button>
            </ion-card-content>
          </ion-card>
        }
        <h2>{{ 'welcome.question' | translate }}</h2>
        <ion-button expand="block" size="large" (click)="choose('shipper')">{{ 'welcome.shipper' | translate }}</ion-button>
        <ion-button expand="block" size="large" fill="outline" (click)="choose('carrier')">{{ 'welcome.carrier' | translate }}</ion-button>
      }
    </ion-content>
  `,
})
export class WelcomePage implements OnInit {
  readonly roles = inject(RoleService);
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);

  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);
    try {
      await this.roles.refresh();
      const target = this.roles.startRoute();
      if (target) await this.router.navigate(target, { replaceUrl: true });
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.loading.set(false);
    }
  }

  async accept(invitationId: string): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.acceptInvitation(invitationId), { defaultValue: undefined });
      await this.roles.refresh();
      await this.roles.setArea('carrier');
      await this.router.navigate(['/c'], { replaceUrl: true });
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }

  async choose(area: Area): Promise<void> {
    await this.roles.setArea(area);
    await this.router.navigate([area === 'shipper' ? '/s/post' : '/c/setup'], { replaceUrl: true });
  }
}
