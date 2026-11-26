import { afterNextRender, Component, computed, DestroyRef, ElementRef, inject, input, viewChild } from '@angular/core';
import * as L from 'leaflet';

import { environment } from '../../../environments/environment';
import { Checkpoint } from '../../core/api.types';

interface Point { label: string; lat: number; lng: number; color: string }

/** Where the load was meant to go, against where the driver's pickup and delivery photos were taken. */
@Component({
  selector: 'adm-evidence-map',
  template: `
    <div #map class="map"></div>
    <ul class="legend">
      @for (p of points(); track p.label) {
        <li><span class="dot" [style.background]="p.color"></span>{{ p.label }}</li>
      }
    </ul>
  `,
  styles: `
    .map { height: 320px; border: 1px solid #ddd; }
    .legend { list-style: none; display: flex; gap: 16px; padding: 0; margin: 8px 0 0; font-size: 13px; flex-wrap: wrap; }
    .dot { display: inline-block; width: 10px; height: 10px; border-radius: 50%; margin-right: 6px; }
  `,
})
export class EvidenceMapComponent {
  readonly pickup = input.required<{ lat: number; lng: number }>();
  readonly dropoff = input.required<{ lat: number; lng: number }>();
  readonly checkpoints = input<Checkpoint[]>([]);
  private readonly el = viewChild.required<ElementRef<HTMLElement>>('map');

  readonly points = computed<Point[]>(() => [
    { label: 'Pickup point', ...this.pickup(), color: '#1565c0' },
    { label: 'Drop-off point', ...this.dropoff(), color: '#2e7d32' },
    ...this.checkpoints().map((c) => ({
      label: c.kind === 'Pickup' ? 'Pickup photo taken' : 'Delivery photo taken', lat: c.lat, lng: c.lng,
      color: c.kind === 'Pickup' ? '#90caf9' : '#e65100',
    })),
  ]);

  constructor() {
    const destroyRef = inject(DestroyRef);
    afterNextRender(() => {
      let map: L.Map | undefined;
      try {
        map = L.map(this.el().nativeElement);
        L.tileLayer(environment.mapTileUrl, { attribution: environment.mapAttribution, maxZoom: 18 }).addTo(map);
        for (const p of this.points())
          L.circleMarker([p.lat, p.lng], { radius: 8, color: p.color, fillColor: p.color, fillOpacity: 0.8 }).bindTooltip(p.label).addTo(map);
        map.fitBounds(L.latLngBounds(this.points().map((p) => [p.lat, p.lng] as [number, number])), { padding: [32, 32], maxZoom: 15 });
        // Leaflet measures its box once; tell it when the layout settles or changes.
        const resize = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(() => map?.invalidateSize());
        resize?.observe(this.el().nativeElement);
        destroyRef.onDestroy(() => {
          resize?.disconnect();
          map?.remove();
        });
      } catch {
        // No map (e.g. no layout in tests): the legend and the distance text still tell the story.
      }
    });
  }
}
