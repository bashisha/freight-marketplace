import { Injectable } from '@angular/core';
import { Geolocation } from '@capacitor/geolocation';

export interface LatLng {
  lat: number;
  lng: number;
}

/** The phone's position. Never throws: returns null when permission is refused, GPS is off, or it takes too long. */
@Injectable({ providedIn: 'root' })
export class LocationService {
  /** The Capacitor plugin (a field so tests can replace it). */
  geolocation: Pick<typeof Geolocation, 'getCurrentPosition'> = Geolocation;

  async current(timeoutMs = 10_000): Promise<LatLng | null> {
    try {
      const p = await this.geolocation.getCurrentPosition({ enableHighAccuracy: false, timeout: timeoutMs, maximumAge: 60_000 });
      return { lat: p.coords.latitude, lng: p.coords.longitude };
    } catch {
      return null;
    }
  }
}
