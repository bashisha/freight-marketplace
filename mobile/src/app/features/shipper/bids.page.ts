import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, Input, signal } from '@angular/core';
import { Router } from '@angular/router';
import {
  AlertController, IonBackButton, IonBadge, IonButton, IonButtons, IonCard, IonCardContent, IonCardHeader, IonCardSubtitle,
  IonCardTitle, IonContent, IonHeader, IonNote, IonSegment, IonSegmentButton, IonLabel, IonTitle, IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { BidView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { PaymentReturnService } from '../../core/payments/payment-return.service';

/** All live bids on one of the shipper's loads. Only the shipper sees this list (bid privacy is enforced by the API). */
@Component({
  selector: 'app-bids',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonSegment, IonSegmentButton, IonLabel, IonCard,
    IonCardHeader, IonCardTitle, IonCardSubtitle, IonCardContent, IonBadge, IonButton, IonNote, DecimalPipe, DatePipe, TranslatePipe,
  ],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button [defaultHref]="'/s/load/' + loadId" /></ion-buttons>
        <ion-title>{{ 'bids.title' | translate }}</ion-title>
      </ion-toolbar>
      <ion-toolbar>
        <ion-segment [value]="sort()" (ionChange)="setSort($any($event).detail.value)">
          <ion-segment-button value="price"><ion-label>{{ 'bids.byPrice' | translate }}</ion-label></ion-segment-button>
          <ion-segment-button value="completed"><ion-label>{{ 'bids.byExperience' | translate }}</ion-label></ion-segment-button>
        </ion-segment>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      @if (error()) { <ion-note color="danger" role="alert">{{ error() }}</ion-note> }
      @if (loaded() && bids().length === 0) { <p>{{ 'bids.none' | translate }}</p> }
      @for (b of bids(); track b.bidId) {
        <ion-card>
          <ion-card-header>
            <ion-card-title>ETB {{ b.amount | number: '1.0-0' }}</ion-card-title>
            <ion-card-subtitle>{{ b.carrier.name }}</ion-card-subtitle>
          </ion-card-header>
          <ion-card-content>
            <p>{{ b.driver.displayName || ('bids.driver' | translate) }}
              @if (b.driver.verified) { <ion-badge color="success">{{ 'bids.verified' | translate }}</ion-badge> }</p>
            <p>{{ 'truck.' + b.truck.type | translate }} · {{ b.truck.capacityTonnes }} t · {{ b.truck.plate }}</p>
            <p>{{ 'bids.completed' | translate: { count: b.driver.completedLoads } }}
              ({{ 'bids.carrierCompleted' | translate: { count: b.carrier.completedLoads } }})</p>
            @if (b.note) { <p><em>“{{ b.note }}”</em></p> }
            <p><small>{{ b.createdAt | date: 'd MMM, HH:mm' }}</small></p>
            <ion-button expand="block" [disabled]="busy()" (click)="award(b)">{{ 'bids.award' | translate }}</ion-button>
          </ion-card-content>
        </ion-card>
      }
    </ion-content>
  `,
})
export class BidsPage implements ViewWillEnter {
  private readonly api = inject(ApiService);
  private readonly payments = inject(PaymentReturnService);
  private readonly router = inject(Router);
  private readonly alerts = inject(AlertController);
  private readonly translate = inject(TranslateService);

  /** Route parameter. */
  @Input('id') loadId = '';
  readonly bids = signal<BidView[]>([]);
  readonly sort = signal<'price' | 'completed'>('price');
  readonly loaded = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  ionViewWillEnter(): void {
    void this.refresh();
  }

  async refresh(): Promise<void> {
    this.error.set(null);
    try {
      this.bids.set(await firstValueFrom(this.api.bidsForLoad(this.loadId, this.sort())));
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.loaded.set(true);
    }
  }

  async setSort(sort: 'price' | 'completed'): Promise<void> {
    this.sort.set(sort);
    await this.refresh();
  }

  /** Awards the bid and opens Chapa checkout. Asks first unless `confirmed`. */
  async award(bid: BidView, confirmed = false): Promise<void> {
    if (!confirmed) {
      const alert = await this.alerts.create({
        header: this.translate.instant('bids.awardConfirmTitle'),
        message: this.translate.instant('bids.awardConfirm', { amount: bid.amount.toLocaleString('en-US'), carrier: bid.carrier.name }),
        buttons: [
          { text: this.translate.instant('common.cancel'), role: 'cancel' },
          { text: this.translate.instant('bids.payNow'), role: 'confirm' },
        ],
      });
      await alert.present();
      if ((await alert.onDidDismiss()).role !== 'confirm') return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      await this.payments.startCheckout(this.loadId, bid.bidId);
      await this.router.navigate(['/s/load', this.loadId], { replaceUrl: true });
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
