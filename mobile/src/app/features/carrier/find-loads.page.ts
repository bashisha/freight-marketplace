import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  IonBadge, IonCard, IonCardContent, IonCardHeader, IonCardSubtitle, IonCardTitle, IonContent, IonHeader, IonItem, IonLabel,
  IonList, IonNote, IonRange, IonRefresher, IonRefresherContent, IonSegment, IonSegmentButton, IonSelect, IonSelectOption,
  IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { NearbyQuery, NearbyResult, NearbyItem } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { RoleService } from '../../core/context/role.service';
import { LatLng, LocationService } from '../../core/device/location.service';
import { CacheService } from '../../core/offline/cache.service';
import { MapPickerComponent } from '../../shared/map-picker/map-picker.component';

export type Origin = 'gps' | 'truck' | 'map';
const CACHE_KEY = 'nearby.last';
export const DEFAULT_RADIUS_KM = 80;

/** Open loads near the carrier: by GPS, a truck's last location, or a point picked on the map. Works offline from the last list. */
@Component({
  selector: 'app-find-loads',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonTitle, IonContent, IonSegment, IonSegmentButton, IonLabel, IonList, IonItem, IonSelect, IonSelectOption,
    IonRange, IonCard, IonCardHeader, IonCardTitle, IonCardSubtitle, IonCardContent, IonBadge, IonNote, IonRefresher,
    IonRefresherContent, RouterLink, DatePipe, DecimalPipe, TranslatePipe, MapPickerComponent,
  ],
  templateUrl: './find-loads.page.html',
})
export class FindLoadsPage implements OnInit {
  private readonly api = inject(ApiService);
  private readonly location = inject(LocationService);
  private readonly cache = inject(CacheService);
  readonly roles = inject(RoleService);

  readonly origin = signal<Origin>('gps');
  readonly truckId = signal<string | null>(null);
  readonly radiusKm = signal(DEFAULT_RADIUS_KM);
  readonly sort = signal<'distance' | 'pickup' | 'price'>('distance');
  readonly mapPoint = signal<LatLng | null>(null);
  readonly needsMapPick = signal(false);
  readonly items = signal<NearbyItem[]>([]);
  readonly lastUpdated = signal<string | null>(null);
  readonly offline = signal(false);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  private radiusChanged = false;

  async ngOnInit(): Promise<void> {
    if (!this.roles.carrier()) await this.roles.refresh().catch(() => undefined);
    await this.search();
  }

  setOrigin(origin: Origin): void {
    this.origin.set(origin);
    if (origin === 'truck' && !this.truckId()) this.truckId.set(this.roles.carrier()?.trucks[0]?.id ?? null);
    if (origin !== 'map') void this.search();
    else this.needsMapPick.set(true);
  }

  setRadius(km: number): void {
    this.radiusKm.set(km);
    this.radiusChanged = true;
    void this.search();
  }

  async pickPoint(p: LatLng): Promise<void> {
    this.mapPoint.set(p);
    this.origin.set('map');
    this.needsMapPick.set(false);
    await this.search();
  }

  async search(): Promise<void> {
    this.error.set(null);
    const q: NearbyQuery = { sort: this.sort(), pageSize: 50, truckId: this.truckId() ?? undefined };
    if (this.radiusChanged) q.radiusKm = this.radiusKm();

    if (this.origin() === 'gps') {
      const here = await this.location.current();
      if (!here) {
        // No GPS: let the carrier pick a place instead of a dead end, and meanwhile show the last list we had.
        this.needsMapPick.set(true);
        const cached = await this.cache.get<NearbyResult>(CACHE_KEY);
        if (cached && this.items().length === 0) this.show(cached.value, true);
        return;
      }
      q.lat = here.lat;
      q.lng = here.lng;
      // Keep the truck's position fresh so it gets "new load nearby" alerts.
      if (q.truckId) await firstValueFrom(this.api.shareLocation(here.lat, here.lng, q.truckId), { defaultValue: undefined }).catch(() => undefined);
    } else if (this.origin() === 'map') {
      const p = this.mapPoint();
      if (!p) {
        this.needsMapPick.set(true);
        return;
      }
      q.lat = p.lat;
      q.lng = p.lng;
    }

    this.loading.set(true);
    try {
      const result = await firstValueFrom(this.api.nearby(q));
      this.show(result, false);
      await this.cache.set<NearbyResult>(CACHE_KEY, result);
    } catch (e) {
      const cached = await this.cache.get<NearbyResult>(CACHE_KEY);
      if (e instanceof ApiError && e.offline && cached) this.show(cached.value, true);
      else this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.loading.set(false);
    }
  }

  private show(result: NearbyResult, offline: boolean): void {
    this.items.set(result.items);
    this.lastUpdated.set(result.lastUpdated);
    this.offline.set(offline);
  }
}
