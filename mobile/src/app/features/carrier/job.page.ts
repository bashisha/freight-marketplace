import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, Input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonItem, IonLabel, IonList, IonListHeader, IonNote, IonTitle,
  IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { Contacts, DeliveryCheckpoint, LoadView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { LatLng, LocationService } from '../../core/device/location.service';
import { OutboxService } from '../../core/offline/outbox.service';
import { MapPickerComponent } from '../../shared/map-picker/map-picker.component';
import { StatusChipComponent } from '../../shared/status-chip/status-chip.component';

/** An awarded load from the carrier's side: shipper contacts, pickup, delivery, and what happens next. */
@Component({
  selector: 'app-job',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonList, IonListHeader, IonItem, IonLabel, IonButton,
    IonNote, RouterLink, DatePipe, DecimalPipe, TranslatePipe, MapPickerComponent, StatusChipComponent,
  ],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button defaultHref="/c/bids" /></ion-buttons>
        <ion-title>{{ 'job.title' | translate }}</ion-title>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      @if (error()) { <ion-note color="danger" role="alert" style="display:block">{{ error() }}</ion-note> }
      @if (load(); as l) {
        <app-status-chip [status]="l.status" />
        <app-map-picker [readonly]="true" [value]="{ lat: l.pickupLat, lng: l.pickupLng }" [pins]="[{ lat: l.dropoffLat, lng: l.dropoffLng }]" />
        <ion-list>
          <ion-item><ion-label><p>{{ 'loadDetail.from' | translate }}</p><h3>{{ l.pickupLandmark }}</h3></ion-label></ion-item>
          <ion-item><ion-label><p>{{ 'loadDetail.to' | translate }}</p><h3>{{ l.dropoffLandmark }}</h3></ion-label>
            <ion-note slot="end">{{ l.distanceKm | number: '1.0-0' }} km</ion-note></ion-item>
          <ion-item><ion-label><p>{{ 'loadDetail.pickup' | translate }}</p>
            <h3>{{ l.pickupWindowStart | date: 'EEE d MMM, HH:mm' }} – {{ l.pickupWindowEnd | date: 'HH:mm' }}</h3></ion-label></ion-item>
          <ion-item><ion-label><p>{{ 'loadDetail.cargo' | translate }}</p>
            <h3>{{ l.cargoOther || ('cargo.' + l.cargoTypeCode | translate) }} · {{ l.weightTonnes }} t</h3></ion-label></ion-item>
        </ion-list>

        @if (contacts(); as c) {
          <ion-list>
            <ion-list-header>{{ 'job.shipper' | translate }}</ion-list-header>
            @for (s of c.shipper; track s.phone) {
              <ion-item [href]="'tel:' + s.phone"><ion-label>{{ s.name || ('job.shipper' | translate) }}</ion-label><ion-note slot="end">{{ s.phone }}</ion-note></ion-item>
            }
          </ion-list>
        }

        @if (queued(); as q) {
          <ion-note [color]="q.status === 'failed' ? 'danger' : 'warning'" role="status" style="display:block">
            {{ (q.status === 'failed' ? 'job.outboxFailed' : 'deliver.queued') | translate }} @if (q.error) { — {{ q.error }} }
          </ion-note>
          @if (q.status === 'failed') {
            <ion-button size="small" fill="outline" (click)="retryQueued()">{{ 'common.retry' | translate }}</ion-button>
            <ion-button size="small" fill="clear" color="danger" (click)="discardQueued()">{{ 'job.discard' | translate }}</ion-button>
          }
        }

        @switch (l.status) {
          @case ('AwardedPaid') {
            @if (needsMapPick()) {
              <p>{{ 'job.noGps' | translate }}</p>
              <app-map-picker (picked)="pickUpAt($event)" />
            }
            <ion-button expand="block" [disabled]="busy()" (click)="pickUp()">{{ 'job.pickedUp' | translate }}</ion-button>
          }
          @case ('InTransit') {
            @if (queued()?.status !== 'pending') { <ion-button expand="block" [routerLink]="['/c/job', l.id, 'deliver']">{{ 'job.deliver' | translate }}</ion-button> }
          }
          @case ('Delivered') { <p>{{ 'job.waitingConfirm' | translate }}</p> }
          @case ('Completed') { <p>{{ 'job.completed' | translate }}</p> }
          @case ('Disputed') { <p>{{ 'job.disputed' | translate }}</p> }
        }
        @if (['AwardedPaid', 'InTransit', 'Delivered'].includes(l.status)) {
          <ion-button expand="block" fill="clear" color="danger" [routerLink]="['/c/job', l.id, 'dispute']">{{ 'loadDetail.problem' | translate }}</ion-button>
        }
      }
    </ion-content>
  `,
})
export class JobPage implements ViewWillEnter {
  private readonly api = inject(ApiService);
  private readonly location = inject(LocationService);
  private readonly outbox = inject(OutboxService);

  /** Route parameter. */
  @Input() id = '';
  readonly load = signal<LoadView | null>(null);
  readonly contacts = signal<Contacts | null>(null);
  readonly checkpoints = signal<DeliveryCheckpoint[]>([]);
  readonly needsMapPick = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly queued = computed(() => this.outbox.pending().find((i) => i.loadId === this.id) ?? null);

  ionViewWillEnter(): void {
    void this.refresh();
  }

  async refresh(): Promise<void> {
    this.error.set(null);
    try {
      const [load, contacts, checkpoints] = await Promise.all([
        firstValueFrom(this.api.load(this.id)),
        firstValueFrom(this.api.contacts(this.id)).catch(() => null),
        firstValueFrom(this.api.delivery(this.id)).catch(() => []),
      ]);
      this.load.set(load);
      this.contacts.set(contacts);
      this.checkpoints.set(checkpoints);
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    }
  }

  /** A rejected delivery proof can be dropped, so the driver can deliver again. */
  async discardQueued(): Promise<void> {
    const item = this.queued();
    if (item) await this.outbox.discard(item.id);
  }

  async retryQueued(): Promise<void> {
    const item = this.queued();
    if (item) await this.outbox.retry(item.id);
    await this.refresh();
  }

  async pickUp(): Promise<void> {
    const here = await this.location.current();
    if (!here) {
      this.needsMapPick.set(true);
      return;
    }
    await this.pickUpAt(here);
  }

  async pickUpAt(p: LatLng): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.pickup(this.id, p.lat, p.lng), { defaultValue: undefined });
      this.needsMapPick.set(false);
      await this.refresh();
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
