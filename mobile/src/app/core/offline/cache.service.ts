import { Injectable } from '@angular/core';
import { Preferences } from '@capacitor/preferences';

export interface Cached<T> {
  value: T;
  savedAt: string;
}

/** Small JSON cache in Preferences for "show the last thing we had" when offline. Keys live under 'cache.' (cleared on sign-out). */
@Injectable({ providedIn: 'root' })
export class CacheService {
  async get<T>(key: string): Promise<Cached<T> | null> {
    const { value } = await Preferences.get({ key: `cache.${key}` });
    return value ? (JSON.parse(value) as Cached<T>) : null;
  }

  async set<T>(key: string, value: T): Promise<void> {
    const entry: Cached<T> = { value, savedAt: new Date().toISOString() };
    await Preferences.set({ key: `cache.${key}`, value: JSON.stringify(entry) });
  }
}
