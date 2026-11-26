import { inject, Injectable } from '@angular/core';
import { NavigationExtras, Router } from '@angular/router';
import { Capacitor } from '@capacitor/core';
import { PushNotifications } from '@capacitor/push-notifications';
import { firstValueFrom } from 'rxjs';

import { ApiService } from '../api/api.service';
import { RoleService } from '../context/role.service';

export interface PushRoute {
  commands: string[];
  extras: NavigationExtras;
}

/**
 * Firebase push on Android. After sign-in: ask permission, register, send the token to the API; when a notification
 * is tapped, open the screen for it. The API puts the notification type and load id in the data payload.
 */
@Injectable({ providedIn: 'root' })
export class PushService {
  private readonly api = inject(ApiService);
  private readonly router = inject(Router);
  private readonly roles = inject(RoleService);
  /** The Capacitor plugin and platform check, as fields so tests can replace them. */
  plugin: Pick<typeof PushNotifications, 'requestPermissions' | 'register' | 'addListener' | 'removeAllListeners'> = PushNotifications;
  isNative = () => Capacitor.isNativePlatform();

  private token: string | null = null;
  private started = false;
  private listening = false;

  async init(): Promise<void> {
    if (!this.isNative() || this.started) return;
    this.started = true;
    try {
      const permission = await this.plugin.requestPermissions();
      if (permission.receive !== 'granted') {
        this.started = false;
        return;
      }
      if (!this.listening) await this.addListeners();
      await this.plugin.register();
    } catch {
      // Push is a nice-to-have: SMS still covers the critical events.
      this.started = false;
    }
  }

  private async addListeners(): Promise<void> {
    this.listening = true;
    await this.plugin.addListener('registration', ({ value }) => {
      this.token = value;
      void firstValueFrom(this.api.registerDevice(value, 'android'), { defaultValue: undefined }).catch(() => undefined);
    });
    await this.plugin.addListener('pushNotificationActionPerformed', ({ notification }) => {
      const route = this.routeFor((notification.data ?? {}) as Record<string, string>);
      if (route) void this.router.navigate(route.commands, route.extras);
    });
  }

  /** The screen a tapped notification opens. */
  routeFor(data: Record<string, string>): PushRoute | null {
    const id = data['loadId'];
    const to = (...commands: string[]): PushRoute => ({ commands, extras: {} });
    const loadForArea = () => (this.roles.area() === 'carrier' ? to('/c/job', id) : to('/s/load', id));
    switch (data['type']) {
      case 'NewNearbyLoad': return to('/c/load', id);
      case 'NewBid': return to('/s/load', id, 'bids');
      case 'BidAwarded': case 'PayoutSent': case 'PayoutFailed': case 'DeliveryConfirmed': return to('/c/job', id);
      case 'PickedUp': case 'Delivered': case 'PaymentReceived': case 'PaymentFailed': return to('/s/load', id);
      case 'AutoReleased': case 'DisputeOpened': case 'DisputeResolved': return loadForArea();
      case 'DocumentApproved': case 'DocumentRejected': return to('/c/documents');
      case 'LoadClosed': return { commands: ['/c/bids'], extras: { queryParams: { segment: 'closed' } } };
      default: return null;
    }
  }

  /** On sign-out: stop this phone receiving the previous user's notifications. */
  async unregister(): Promise<void> {
    const token = this.token;
    this.reset();
    if (token) await firstValueFrom(this.api.unregisterDevice(token), { defaultValue: undefined }).catch(() => undefined);
  }

  /** Forget this session's registration so the next sign-in registers the device again. */
  reset(): void {
    this.token = null;
    this.started = false;
  }
}
