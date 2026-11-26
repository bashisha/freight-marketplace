import { AfterViewInit, Component, ElementRef, inject, input, OnDestroy, output, viewChild } from '@angular/core';
import { IonButton } from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import * as L from 'leaflet';

import { environment } from '../../../environments/environment';
import { LatLng, LocationService } from '../../core/device/location.service';

/**
 * A map to drop a pin on (or just show pins, when readonly). Tiles come from environment.mapTileUrl.
 * Emits {lat, lng}; Leaflet's LatLng order is the same, unlike GeoJSON/NetTopologySuite (lng, lat).
 */
@Component({
  selector: 'app-map-picker',
  standalone: true,
  imports: [IonButton, TranslatePipe],
  template: `
    <div #map class="map" role="application" [attr.aria-label]="'map.label' | translate"></div>
    @if (!readonly()) {
      <ion-button size="small" fill="outline" (click)="useMyLocation()">{{ 'map.useMyLocation' | translate }}</ion-button>
    }
  `,
  styles: [`.map { height: 240px; border-radius: 8px; overflow: hidden; }`],
})
export class MapPickerComponent implements AfterViewInit, OnDestroy {
  private readonly location = inject(LocationService);
  private readonly container = viewChild.required<ElementRef<HTMLDivElement>>('map');
  private map?: L.Map;
  private marker?: L.Marker;
  private extraMarkers: L.Marker[] = [];
  private resize?: ResizeObserver;

  readonly center = input<LatLng>(environment.defaultCenter);
  readonly value = input<LatLng | null>(null);
  /** Extra pins to show (e.g. drop-off when picking pickup). */
  readonly pins = input<LatLng[]>([]);
  readonly readonly = input(false);
  readonly picked = output<LatLng>();

  ngAfterViewInit(): void {
    const start = this.value() ?? this.center();
    this.map = L.map(this.container().nativeElement, { zoomControl: true }).setView([start.lat, start.lng], 11);
    L.tileLayer(environment.mapTileUrl, { attribution: environment.mapAttribution, maxZoom: 18 }).addTo(this.map);
    if (this.value()) this.setMarker(this.value()!);
    for (const p of this.pins()) this.extraMarkers.push(L.marker([p.lat, p.lng], { opacity: 0.6, icon: pinIcon }).addTo(this.map));
    if (!this.readonly()) this.map.on('click', (e: L.LeafletMouseEvent) => this.onMapClick(e));
    // Ionic lays the page out (and animates it in) after this runs, so Leaflet's first size reading is wrong:
    // re-measure whenever the container's size changes.
    if (typeof ResizeObserver !== 'undefined') {
      this.resize = new ResizeObserver(() => this.map?.invalidateSize());
      this.resize.observe(this.container().nativeElement);
    }
    if (this.pins().length > 0 && this.value()) {
      this.map.fitBounds(L.latLngBounds([start, ...this.pins()].map((p) => [p.lat, p.lng] as [number, number])), { padding: [24, 24] });
    }
  }

  ngOnDestroy(): void {
    this.resize?.disconnect();
    this.map?.remove();
  }

  onMapClick(e: { latlng: { lat: number; lng: number } }): void {
    const point = { lat: e.latlng.lat, lng: e.latlng.lng };
    this.setMarker(point);
    this.picked.emit(point);
  }

  async useMyLocation(): Promise<void> {
    const here = await this.location.current();
    if (!here) return;
    this.map?.setView([here.lat, here.lng], 14);
    this.onMapClick({ latlng: here });
  }

  private setMarker(p: LatLng): void {
    if (!this.map) return;
    this.marker ??= L.marker([p.lat, p.lng], { icon: pinIcon }).addTo(this.map);
    this.marker.setLatLng([p.lat, p.lng]);
  }
}

/** Leaflet's default icon images don't resolve under bundlers; use the copies shipped in assets. */
const pinIcon = L.icon({
  iconUrl: 'assets/leaflet/marker-icon.png',
  iconRetinaUrl: 'assets/leaflet/marker-icon-2x.png',
  shadowUrl: 'assets/leaflet/marker-shadow.png',
  iconSize: [25, 41],
  iconAnchor: [12, 41],
});
