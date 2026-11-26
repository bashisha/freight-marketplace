import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  IonContent, IonHeader, IonItem, IonLabel, IonList, IonNote, IonRefresher, IonRefresherContent, IonSegment, IonSegmentButton,
  IonTitle, IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { CarrierBidItem } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { StatusChipComponent } from '../../shared/status-chip/status-chip.component';

export type BidSegment = 'active' | 'won' | 'closed';

/** The carrier's bids: still open, won (jobs to run), and closed. */
@Component({
  selector: 'app-my-bids',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonTitle, IonContent, IonSegment, IonSegmentButton, IonLabel, IonList, IonItem, IonNote, IonRefresher,
    IonRefresherContent, RouterLink, DatePipe, DecimalPipe, TranslatePipe, StatusChipComponent,
  ],
  template: `
    <ion-header>
      <ion-toolbar><ion-title>{{ 'tabs.myBids' | translate }}</ion-title></ion-toolbar>
      <ion-toolbar>
        <ion-segment [value]="segment()" (ionChange)="setSegment($any($event).detail.value)">
          <ion-segment-button value="active"><ion-label>{{ 'myBids.active' | translate }}</ion-label></ion-segment-button>
          <ion-segment-button value="won"><ion-label>{{ 'myBids.won' | translate }}</ion-label></ion-segment-button>
          <ion-segment-button value="closed"><ion-label>{{ 'myBids.closed' | translate }}</ion-label></ion-segment-button>
        </ion-segment>
      </ion-toolbar>
    </ion-header>
    <ion-content>
      <ion-refresher slot="fixed" (ionRefresh)="load().then(() => $any($event).target.complete())"><ion-refresher-content /></ion-refresher>
      @if (error()) { <ion-note color="danger" class="ion-padding" style="display:block" role="alert">{{ error() }}</ion-note> }
      @if (loaded() && bids().length === 0) { <p class="ion-padding">{{ 'myBids.none' | translate }}</p> }
      <ion-list>
        @for (b of bids(); track b.bidId) {
          <ion-item [routerLink]="linkFor(b)" detail>
            <ion-label>
              <h3>{{ b.pickupLandmark }} → {{ b.dropoffLandmark }}</h3>
              <p>ETB {{ b.amount | number: '1.0-0' }} · {{ b.truckPlate }} · {{ b.pickupWindowStart | date: 'EEE d MMM' }}</p>
            </ion-label>
            <app-status-chip slot="end" [status]="b.loadStatus" />
          </ion-item>
        }
      </ion-list>
    </ion-content>
  `,
})
export class MyBidsPage implements ViewWillEnter {
  private readonly api = inject(ApiService);
  private readonly route = inject(ActivatedRoute, { optional: true });
  readonly segment = signal<BidSegment>('active');
  readonly bids = signal<CarrierBidItem[]>([]);
  readonly loaded = signal(false);
  readonly error = signal<string | null>(null);

  ionViewWillEnter(): void {
    const wanted = this.route?.snapshot.queryParamMap.get('segment');
    if (wanted === 'active' || wanted === 'won' || wanted === 'closed') this.segment.set(wanted);
    void this.load();
  }

  async setSegment(segment: BidSegment): Promise<void> {
    this.segment.set(segment);
    await this.load();
  }

  async load(): Promise<void> {
    this.error.set(null);
    try {
      this.bids.set(await firstValueFrom(this.api.carrierBids(this.segment())));
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.loaded.set(true);
    }
  }

  /** Won bids open the job (pickup, delivery); everything else the load. */
  linkFor(b: CarrierBidItem): string[] {
    return this.segment() === 'won' ? ['/c/job', b.loadId] : ['/c/load', b.loadId];
  }
}
