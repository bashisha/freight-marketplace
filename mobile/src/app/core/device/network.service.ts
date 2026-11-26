import { Injectable, signal } from '@angular/core';
import { Network } from '@capacitor/network';

/** Whether the phone has a connection; updates live. */
@Injectable({ providedIn: 'root' })
export class NetworkService {
  readonly online = signal(typeof navigator === 'undefined' ? true : navigator.onLine);
  /** The Capacitor plugin (a field so tests can replace it). */
  network: Pick<typeof Network, 'getStatus' | 'addListener'> = Network;
  private started = false;

  async start(): Promise<void> {
    if (this.started) return;
    this.started = true;
    try {
      this.online.set((await this.network.getStatus()).connected);
      await this.network.addListener('networkStatusChange', (s) => this.online.set(s.connected));
    } catch {
      // Plugin unavailable (tests); keep navigator.onLine.
    }
  }
}
