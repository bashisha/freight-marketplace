import { Component, inject, Input, signal } from '@angular/core';
import { Router } from '@angular/router';
import {
  IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonItem, IonList, IonNote, IonSelect, IonSelectOption,
  IonTextarea, IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { ApiService } from '../../core/api/api.service';
import { PhotoService } from '../../core/device/photo.service';

export const DISPUTE_REASONS = ['damaged', 'not_delivered', 'late', 'not_picked_up', 'other'] as const;
export const MAX_DISPUTE_PHOTOS = 5;

/** "Report a problem" for shippers and awarded carriers. Opening a dispute holds the payment until staff resolve it. */
@Component({
  selector: 'app-dispute',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonList, IonItem, IonSelect, IonSelectOption,
    IonTextarea, IonButton, IonNote, TranslatePipe,
  ],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button defaultHref="/start" /></ion-buttons>
        <ion-title>{{ 'dispute.title' | translate }}</ion-title>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      <p>{{ 'dispute.intro' | translate }}</p>
      <ion-list>
        <ion-item>
          <ion-select [label]="'dispute.reason' | translate" labelPlacement="stacked" interface="action-sheet"
            [value]="reason()" (ionChange)="reason.set($any($event).detail.value)">
            @for (r of reasons; track r) { <ion-select-option [value]="r">{{ 'dispute.reasons.' + r | translate }}</ion-select-option> }
          </ion-select>
        </ion-item>
        <ion-item>
          <ion-textarea [label]="'dispute.description' | translate" labelPlacement="stacked" [autoGrow]="true" maxlength="2000"
            [value]="description()" (ionInput)="description.set($any($event).detail.value ?? '')" />
        </ion-item>
      </ion-list>
      <p>{{ 'dispute.photos' | translate: { count: photos().length, max: maxPhotos } }}</p>
      <ion-button size="small" fill="outline" [disabled]="photos().length >= maxPhotos" (click)="addPhoto('camera')">{{ 'photo.take' | translate }}</ion-button>
      <ion-button size="small" fill="outline" [disabled]="photos().length >= maxPhotos" (click)="addPhoto('gallery')">{{ 'photo.choose' | translate }}</ion-button>
      @if (error()) { <ion-note color="danger" role="alert" style="display:block">{{ error() }}</ion-note> }
      <ion-button expand="block" color="danger" class="ion-margin-top" [disabled]="busy()" (click)="submit()">{{ 'dispute.submit' | translate }}</ion-button>
    </ion-content>
  `,
})
export class DisputePage {
  private readonly api = inject(ApiService);
  private readonly photoService = inject(PhotoService);
  private readonly router = inject(Router);
  private readonly translate = inject(TranslateService);

  /** Route parameter. */
  @Input('id') loadId = '';
  readonly reasons = DISPUTE_REASONS;
  readonly maxPhotos = MAX_DISPUTE_PHOTOS;
  readonly reason = signal<string>('');
  readonly description = signal('');
  readonly photos = signal<Blob[]>([]);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  async addPhoto(source: 'camera' | 'gallery'): Promise<void> {
    if (this.photos().length >= MAX_DISPUTE_PHOTOS) return;
    try {
      const blob = await this.photoService.take(source);
      this.photos.update((p) => (p.length < MAX_DISPUTE_PHOTOS ? [...p, blob] : p));
    } catch {
      // Camera closed.
    }
  }

  async submit(): Promise<void> {
    if (!this.reason() || !this.description().trim()) {
      this.error.set(this.translate.instant('dispute.required'));
      return;
    }
    const form = new FormData();
    form.append('reason', this.reason());
    form.append('description', this.description().trim());
    this.photos().forEach((p, i) => form.append('photos', p, `problem-${i + 1}.jpg`));
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.openDispute(this.loadId, form));
      // Back to the load / job this dispute is about (…/dispute → …).
      await this.router.navigate([this.router.url.replace(/\/dispute$/, '')], { replaceUrl: true });
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
