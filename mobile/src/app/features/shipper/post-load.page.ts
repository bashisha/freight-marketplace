import { Component, inject, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import {
  IonButton, IonContent, IonHeader, IonInput, IonItem, IonLabel, IonList, IonNote, IonSelect, IonSelectOption, IonTextarea,
  IonThumbnail, IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { CodeName } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { LatLng } from '../../core/device/location.service';
import { PhotoService } from '../../core/device/photo.service';
import { RoleService } from '../../core/context/role.service';
import { MapPickerComponent } from '../../shared/map-picker/map-picker.component';
import {
  emptyLoadForm, FormErrors, fromLocalInput, PostLoadForm, toLocalInput, toPostLoadRequest, validateLoadForm,
} from './post-load.form';

const STEP_FIELDS: (keyof PostLoadForm)[][] = [
  ['pickup', 'pickupLandmark'],
  ['dropoff', 'dropoffLandmark'],
  ['cargoTypeCode', 'cargoOther', 'weightTonnes', 'requiredTruckTypeCode'],
  ['windowStart', 'windowEnd', 'bidDeadline', 'targetPrice'],
];
export const MAX_LOAD_PHOTOS = 10;

@Component({
  selector: 'app-post-load',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonTitle, IonContent, IonList, IonItem, IonLabel, IonInput, IonTextarea, IonSelect, IonSelectOption,
    IonButton, IonNote, IonThumbnail, TranslatePipe, MapPickerComponent,
  ],
  templateUrl: './post-load.page.html',
  styles: [`.err { color: var(--ion-color-danger); font-size: 0.85rem; padding: 4px 16px; display: block; }
            .photos { display: flex; gap: 8px; flex-wrap: wrap; } .photos img { width: 64px; height: 64px; object-fit: cover; border-radius: 6px; }`],
})
export class PostLoadPage implements OnInit {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly photosService = inject(PhotoService);
  private readonly roles = inject(RoleService);

  readonly step = signal(0);
  readonly form = signal<PostLoadForm>(emptyLoadForm());
  readonly errors = signal<FormErrors>({});
  readonly photos = signal<Blob[]>([]);
  readonly previews = signal<string[]>([]);
  readonly cargoTypes = signal<CodeName[]>([]);
  readonly truckTypes = signal<CodeName[]>([]);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly toLocalInput = toLocalInput;
  readonly fromLocal = fromLocalInput;

  async ngOnInit(): Promise<void> {
    const [cargo, trucks] = await Promise.all([
      firstValueFrom(this.api.cargoTypes()).catch(() => []),
      firstValueFrom(this.api.truckTypes()).catch(() => []),
    ]);
    this.cargoTypes.set(cargo);
    this.truckTypes.set(trucks);
  }

  patch(change: Partial<PostLoadForm>): void {
    this.form.update((f) => ({ ...f, ...change }));
  }

  setPin(which: 'pickup' | 'dropoff', p: LatLng): void {
    this.patch({ [which]: p });
  }

  /** Sets the pickup start; the bidding deadline defaults to two hours earlier until the user changes it. */
  setWindowStart(start: Date | null): void {
    const f = this.form();
    const deadlineWasDefault = !f.bidDeadline || (f.windowStart && f.bidDeadline.getTime() === f.windowStart.getTime() - 2 * 3_600_000);
    this.patch({
      windowStart: start,
      windowEnd: f.windowEnd ?? (start ? new Date(start.getTime() + 6 * 3_600_000) : null),
      bidDeadline: start && deadlineWasDefault ? new Date(start.getTime() - 2 * 3_600_000) : f.bidDeadline,
    });
  }

  setDate(field: 'windowEnd' | 'bidDeadline', value: string): void {
    this.patch({ [field]: fromLocalInput(value) });
  }

  setNumber(field: 'weightTonnes' | 'targetPrice', value: string | null | undefined): void {
    const n = value === null || value === undefined || value === '' ? null : Number(value);
    this.patch({ [field]: n === null || isNaN(n) ? null : n });
  }

  next(now = new Date()): void {
    const errs = validateLoadForm(this.form(), now);
    const stepErrors = Object.fromEntries(Object.entries(errs).filter(([k]) => STEP_FIELDS[this.step()].includes(k as keyof PostLoadForm)));
    this.errors.set(stepErrors);
    if (Object.keys(stepErrors).length === 0) this.step.update((s) => Math.min(s + 1, STEP_FIELDS.length - 1));
  }

  back(): void {
    this.errors.set({});
    this.step.update((s) => Math.max(s - 1, 0));
  }

  async addPhoto(source: 'camera' | 'gallery'): Promise<void> {
    if (this.photos().length >= MAX_LOAD_PHOTOS) return;
    try {
      const blob = await this.photosService.take(source);
      this.photos.update((p) => [...p, blob]);
      this.previews.update((p) => [...p, URL.createObjectURL(blob)]);
    } catch {
      // The user closed the camera; nothing to do.
    }
  }

  async submit(publish: boolean, now = new Date()): Promise<void> {
    const errs = validateLoadForm(this.form(), now);
    this.errors.set(errs);
    if (Object.keys(errs).length > 0 || this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      const { id } = await firstValueFrom(this.api.postLoad(toPostLoadRequest(this.form(), publish)));
      for (const [i, photo] of this.photos().entries()) {
        const fd = new FormData();
        fd.append('file', photo, `load-${i + 1}.jpg`);
        await firstValueFrom(this.api.addLoadPhoto(id, fd), { defaultValue: undefined });
      }
      this.roles.isShipper.set(true);
      this.form.set(emptyLoadForm());
      this.photos.set([]);
      this.previews.set([]);
      this.step.set(0);
      await this.router.navigate(['/s/load', id], { replaceUrl: true });
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
