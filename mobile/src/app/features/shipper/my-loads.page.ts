import { DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  IonContent, IonHeader, IonItem, IonLabel, IonList, IonListHeader, IonNote, IonRefresher, IonRefresherContent, IonTitle,
  IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { LoadStatus, LoadView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { StatusChipComponent } from '../../shared/status-chip/status-chip.component';

const OPEN: LoadStatus[] = ['Draft', 'Open'];
const IN_PROGRESS: LoadStatus[] = ['AwardedPaymentPending', 'AwardedPaid', 'InTransit', 'Delivered', 'Disputed'];

export function groupLoads(loads: LoadView[]) {
  return {
    open: loads.filter((l) => OPEN.includes(l.status)),
    inProgress: loads.filter((l) => IN_PROGRESS.includes(l.status)),
    finished: loads.filter((l) => !OPEN.includes(l.status) && !IN_PROGRESS.includes(l.status)),
  };
}

@Component({
  selector: 'app-my-loads',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonTitle, IonContent, IonList, IonListHeader, IonItem, IonLabel, IonNote, IonRefresher,
    IonRefresherContent, RouterLink, DatePipe, TranslatePipe, StatusChipComponent,
  ],
  template: `
    <ion-header><ion-toolbar><ion-title>{{ 'tabs.myLoads' | translate }}</ion-title></ion-toolbar></ion-header>
    <ion-content>
      <ion-refresher slot="fixed" (ionRefresh)="load().then(() => $any($event).target.complete())"><ion-refresher-content /></ion-refresher>
      @if (error()) { <ion-note color="danger" class="ion-padding" role="alert">{{ error() }}</ion-note> }
      @if (loaded() && groups().open.length + groups().inProgress.length + groups().finished.length === 0) {
        <p class="ion-padding">{{ 'myLoads.empty' | translate }}</p>
      }
      @for (section of sections; track section.key) {
        @if (groups()[section.key].length) {
          <ion-list>
            <ion-list-header>{{ section.title | translate }}</ion-list-header>
            @for (l of groups()[section.key]; track l.id) {
              <ion-item [routerLink]="['/s/load', l.id]" detail>
                <ion-label>
                  <h3>{{ l.pickupLandmark }} → {{ l.dropoffLandmark }}</h3>
                  <p>{{ l.pickupWindowStart | date: 'EEE d MMM, HH:mm' }}
                    @if (l.status === 'Open') { · {{ 'myLoads.bids' | translate: { count: l.bidCount ?? 0 } }} }</p>
                </ion-label>
                <app-status-chip slot="end" [status]="l.status" />
              </ion-item>
            }
          </ion-list>
        }
      }
    </ion-content>
  `,
})
export class MyLoadsPage implements ViewWillEnter {
  private readonly api = inject(ApiService);
  private readonly loads = signal<LoadView[]>([]);
  readonly groups = computed(() => groupLoads(this.loads()));
  readonly loaded = signal(false);
  readonly error = signal<string | null>(null);
  readonly sections = [
    { key: 'open', title: 'myLoads.open' },
    { key: 'inProgress', title: 'myLoads.inProgress' },
    { key: 'finished', title: 'myLoads.finished' },
  ] as const;

  ionViewWillEnter(): void {
    void this.load();
  }

  async load(): Promise<void> {
    this.error.set(null);
    try {
      this.loads.set(await firstValueFrom(this.api.myLoads()));
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.loaded.set(true);
    }
  }
}
