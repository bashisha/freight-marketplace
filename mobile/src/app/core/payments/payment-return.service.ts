import { inject, Injectable, signal } from '@angular/core';
import { App } from '@capacitor/app';
import { Browser } from '@capacitor/browser';
import { Capacitor } from '@capacitor/core';
import { Preferences } from '@capacitor/preferences';
import { firstValueFrom } from 'rxjs';

import { LoadStatus } from '../api/api.types';
import { ApiService } from '../api/api.service';

const PENDING_KEY = 'payment.pending';
/** Chapa:ReturnUrl in the API points here; Android opens the app for it (intent filter, Task 11). */
export const PAYMENT_RETURN_URL = 'et.freight.app://payment-return';

export interface PendingPayment {
  loadId: string;
  txRef: string;
  checkoutUrl: string;
}

/**
 * Award → Chapa checkout in the in-app browser → back to the app. The app remembers the pending payment so that
 * returning via the deep link, resuming the app, or restarting it after it was killed all re-check the real status
 * with the API. It never awards again on its own.
 */
@Injectable({ providedIn: 'root' })
export class PaymentReturnService {
  private readonly api = inject(ApiService);
  /** Capacitor plugins as fields so tests can replace them. */
  browser: Pick<typeof Browser, 'open' | 'close'> = Browser;
  app: Pick<typeof App, 'addListener'> = App;

  /** The latest verified outcome, for screens to react to. */
  readonly lastResult = signal<{ loadId: string; status: LoadStatus } | null>(null);
  private initialised = false;

  async startCheckout(loadId: string, bidId: string): Promise<void> {
    const session = await firstValueFrom(this.api.award(loadId, bidId));
    const pending: PendingPayment = { loadId, txRef: session.txRef, checkoutUrl: session.checkoutUrl };
    await Preferences.set({ key: PENDING_KEY, value: JSON.stringify(pending) });
    await this.browser.open({ url: session.checkoutUrl });
  }

  /** Reopens checkout: the link saved on this phone, or else the one the server kept (app reinstalled, other phone). */
  async reopenCheckout(loadId: string): Promise<boolean> {
    let pending = await this.pending();
    if (!pending || pending.loadId !== loadId) {
      const server = await firstValueFrom(this.api.verifyPayment(loadId)).catch(() => null);
      if (!server?.checkoutUrl || server.status !== 'AwardedPaymentPending') return false;
      pending = { loadId, txRef: server.txRef ?? '', checkoutUrl: server.checkoutUrl };
      await Preferences.set({ key: PENDING_KEY, value: JSON.stringify(pending) });
    }
    await this.browser.open({ url: pending.checkoutUrl });
    return true;
  }

  async pending(): Promise<PendingPayment | null> {
    const { value } = await Preferences.get({ key: PENDING_KEY });
    return value ? (JSON.parse(value) as PendingPayment) : null;
  }

  /**
   * Re-checks a remembered payment. Returns the load's status, or null if there was nothing to check or the
   * check couldn't reach the API (the pending entry is then kept for the next try).
   */
  async handleReturn(): Promise<LoadStatus | null> {
    const pending = await this.pending();
    if (!pending) return null;
    let status: LoadStatus;
    try {
      status = (await firstValueFrom(this.api.verifyPayment(pending.loadId))).status as LoadStatus;
    } catch {
      return null;
    }
    if (status !== 'AwardedPaymentPending') await Preferences.remove({ key: PENDING_KEY });
    await this.browser.close().catch(() => undefined);
    this.lastResult.set({ loadId: pending.loadId, status });
    return status;
  }

  /** Call once after sign-in: checks a payment left pending by a killed app, and listens for returns. */
  async init(): Promise<void> {
    if (!this.initialised) {
      this.initialised = true;
      if (Capacitor.isNativePlatform()) {
        await this.app.addListener('appUrlOpen', ({ url }) => {
          if (url.startsWith(PAYMENT_RETURN_URL)) void this.handleReturn();
        });
        await this.app.addListener('resume', () => void this.handleReturn());
      } else if (typeof document !== 'undefined') {
        // In a browser (development), coming back to the tab plays the part of "resume".
        document.addEventListener('visibilitychange', () => {
          if (document.visibilityState === 'visible') void this.handleReturn();
        });
      }
    }
    await this.handleReturn();
  }
}
