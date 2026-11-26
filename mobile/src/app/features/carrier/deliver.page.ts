import { Component, inject, Input, signal } from '@angular/core';
import { Router } from '@angular/router';
import {
  IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonNote, IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { ApiService } from '../../core/api/api.service';
import { LatLng, LocationService } from '../../core/device/location.service';
import { PhotoService } from '../../core/device/photo.service';
import { OutboxService } from '../../core/offline/outbox.service';
import { MapPickerComponent } from '../../shared/map-picker/map-picker.component';

export const MAX_DELIVERY_PHOTOS = 5;

/** Proof of delivery: 1–5 photos, the time of the first photo and the place. Sent now, or queued until there's signal. */
@Component({
  selector: 'app-deliver',
  standalone: true,
  imports: [IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonButton, IonNote, TranslatePipe, MapPickerComponent],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button [defaultHref]="'/c/job/' + loadId" /></ion-buttons>
        <ion-title>{{ 'deliver.title' | translate }}</ion-title>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      @if (queued()) {
        <ion-note color="warning" role="status" style="display:block">{{ 'deliver.queued' | translate }}</ion-note>
        <ion-button expand="block" (click)="back()">{{ 'common.back' | translate }}</ion-button>
      } @else {
        <p>{{ 'deliver.intro' | translate }}</p>
        <div class="photos">@for (src of previews(); track src) { <img [src]="src" alt="" /> }</div>
        <ion-button size="small" fill="outline" [disabled]="photos().length >= max" (click)="addPhoto('camera')">{{ 'photo.take' | translate }}</ion-button>
        <ion-button size="small" fill="outline" [disabled]="photos().length >= max" (click)="addPhoto('gallery')">{{ 'photo.choose' | translate }}</ion-button>
        @if (needsMapPick()) {
          <p>{{ 'deliver.noGps' | translate }}</p>
          <app-map-picker [value]="position()" (picked)="position.set($event); needsMapPick.set(false)" />
        }
        @if (error()) { <ion-note color="danger" role="alert" style="display:block">{{ error() }}</ion-note> }
        <ion-button expand="block" class="ion-margin-top" [disabled]="busy()" (click)="submit()">{{ 'deliver.submit' | translate }}</ion-button>
      }
    </ion-content>
  `,
  styles: [`.photos { display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 8px; } .photos img { width: 80px; height: 80px; object-fit: cover; border-radius: 6px; }`],
})
export class DeliverPage {
  private readonly api = inject(ApiService);
  private readonly photosService = inject(PhotoService);
  private readonly location = inject(LocationService);
  private readonly outbox = inject(OutboxService);
  private readonly router = inject(Router);
  private readonly translate = inject(TranslateService);

  /** Route parameter. */
  @Input('id') loadId = '';
  readonly max = MAX_DELIVERY_PHOTOS;
  readonly photos = signal<Blob[]>([]);
  readonly previews = signal<string[]>([]);
  readonly capturedAt = signal<string | null>(null);
  readonly position = signal<LatLng | null>(null);
  readonly needsMapPick = signal(false);
  readonly queued = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  async addPhoto(source: 'camera' | 'gallery'): Promise<void> {
    if (this.photos().length >= MAX_DELIVERY_PHOTOS) return;
    let blob: Blob;
    try {
      blob = await this.photosService.take(source);
    } catch {
      return; // Camera closed.
    }
    if (!this.capturedAt()) {
      // The moment of delivery is when the first photo is taken, wherever we are then.
      this.capturedAt.set(new Date().toISOString());
      const here = await this.location.current();
      if (here) this.position.set(here);
      else this.needsMapPick.set(true);
    }
    this.photos.update((p) => [...p, blob]);
    this.previews.update((p) => [...p, URL.createObjectURL(blob)]);
  }

  async submit(): Promise<void> {
    if (this.photos().length === 0) return this.fail('deliver.errors.photo');
    if (!this.position()) return this.fail('deliver.errors.place');
    const draft = { loadId: this.loadId, lat: this.position()!.lat, lng: this.position()!.lng, capturedAt: this.capturedAt()!, photos: this.photos() };
    this.busy.set(true);
    this.error.set(null);
    try {
      const form = new FormData();
      form.append('lat', String(draft.lat));
      form.append('lng', String(draft.lng));
      form.append('capturedAt', draft.capturedAt);
      draft.photos.forEach((p, i) => form.append('photos', p, `delivery-${i + 1}.jpg`));
      await firstValueFrom(this.api.deliver(this.loadId, form), { defaultValue: undefined });
      await this.router.navigate(['/c/job', this.loadId], { replaceUrl: true });
    } catch (e) {
      if (e instanceof ApiError && (e.offline || e.status >= 500)) {
        try {
          await this.outbox.enqueueDelivery(draft);
          this.queued.set(true);
        } catch (saveError) {
          // Never lose the driver's proof silently: say it wasn't saved, so they keep the photos and retry.
          this.error.set(`${this.translate.instant('deliver.errors.notSaved')} (${saveError instanceof Error ? saveError.message : String(saveError)})`);
        }
      } else {
        this.error.set(e instanceof ApiError ? e.message : String(e));
      }
    } finally {
      this.busy.set(false);
    }
  }

  async back(): Promise<void> {
    await this.router.navigate(['/c/job', this.loadId], { replaceUrl: true });
  }

  private fail(key: string): void {
    this.error.set(this.translate.instant(key));
  }
}
