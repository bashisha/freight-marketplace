import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonInput, IonItem, IonLabel, IonList, IonListHeader, IonNote,
  IonSelect, IonSelectOption, IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { CodeName, TruckView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';

/** The owner's trucks: add one (plate, type, capacity), then upload its registration and insurance. */
@Component({
  selector: 'app-trucks',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonList, IonListHeader, IonItem, IonLabel, IonInput,
    IonSelect, IonSelectOption, IonButton, IonNote, RouterLink, TranslatePipe,
  ],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button defaultHref="/c/setup" /></ion-buttons>
        <ion-title>{{ 'trucks.title' | translate }}</ion-title>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      <ion-list>
        @for (t of trucks(); track t.id) {
          <ion-item [routerLink]="['/c/documents']" [queryParams]="{ type: 'TruckRegistration', truckId: t.id }" detail>
            <ion-label><h3>{{ t.plateNumber }}</h3><p>{{ 'truck.' + t.truckTypeCode | translate }} · {{ t.capacityTonnes }} t</p></ion-label>
          </ion-item>
        }
      </ion-list>
      <ion-list>
        <ion-list-header>{{ 'trucks.add' | translate }}</ion-list-header>
        <ion-item><ion-input [label]="'trucks.plate' | translate" labelPlacement="stacked" maxlength="20"
          [value]="plate()" (ionInput)="plate.set($any($event).detail.value ?? '')" /></ion-item>
        <ion-item>
          <ion-select [label]="'postLoad.truckType' | translate" labelPlacement="stacked" interface="action-sheet"
            [value]="typeCode()" (ionChange)="typeCode.set($any($event).detail.value)">
            @for (t of truckTypes(); track t.code) { <ion-select-option [value]="t.code">{{ 'truck.' + t.code | translate }}</ion-select-option> }
          </ion-select>
        </ion-item>
        <ion-item><ion-input type="number" inputmode="decimal" [label]="'trucks.capacity' | translate" labelPlacement="stacked"
          [value]="capacity()" (ionInput)="capacity.set(+($any($event).detail.value ?? 0))" /></ion-item>
      </ion-list>
      @if (error()) { <ion-note color="danger" role="alert" style="display:block">{{ error() }}</ion-note> }
      <ion-button expand="block" [disabled]="!plate().trim() || !typeCode() || !(capacity() > 0) || busy()" (click)="add()">{{ 'trucks.addButton' | translate }}</ion-button>
    </ion-content>
  `,
})
export class TrucksPage implements OnInit {
  private readonly api = inject(ApiService);
  readonly trucks = signal<TruckView[]>([]);
  readonly truckTypes = signal<CodeName[]>([]);
  readonly plate = signal('');
  readonly typeCode = signal('');
  readonly capacity = signal(0);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    const [trucks, types] = await Promise.all([
      firstValueFrom(this.api.myTrucks()).catch(() => []),
      firstValueFrom(this.api.truckTypes()).catch(() => []),
    ]);
    this.trucks.set(trucks);
    this.truckTypes.set(types);
  }

  async add(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.addTruck({ plateNumber: this.plate().trim(), truckTypeCode: this.typeCode(), capacityTonnes: this.capacity() }));
      this.plate.set('');
      this.trucks.set(await firstValueFrom(this.api.myTrucks()));
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
