import { computed, inject, Injectable, signal } from '@angular/core';
import { Preferences } from '@capacitor/preferences';
import { catchError, firstValueFrom, of, throwError } from 'rxjs';

import { ApiError } from '../api/api-error';
import { CarrierView, Invitation } from '../api/api.types';
import { ApiService } from '../api/api.service';
import { SessionService } from '../auth/session.service';

export type Area = 'shipper' | 'carrier';
const AREA_KEY = 'context.area';

/**
 * What the signed-in person is in this marketplace: a shipper (has posted loads), a carrier member
 * (owner / driver / allowed to bid), or neither yet; and which area of the app they're using.
 */
@Injectable({ providedIn: 'root' })
export class RoleService {
  private readonly api = inject(ApiService);
  private readonly session = inject(SessionService);

  readonly carrier = signal<CarrierView | null>(null);
  readonly isShipper = signal(false);
  readonly pendingInvitations = signal<Invitation[]>([]);
  readonly area = signal<Area | null>(null);

  readonly member = computed(() => this.carrier()?.members.find((m) => m.userId === this.session.userId()) ?? null);
  readonly isCarrier = computed(() => this.member() !== null);
  readonly isOwner = computed(() => this.member()?.isOwner ?? false);
  readonly isDriver = computed(() => this.member()?.isDriver ?? false);
  readonly canBid = computed(() => !!this.member() && (this.member()!.isOwner || this.member()!.canBid));

  /** Reloads carrier membership, whether the user has posted loads, and pending driver invitations. */
  async refresh(): Promise<void> {
    const carrierOrNull = this.api.myCarrier().pipe(
      catchError((e: unknown) => (e instanceof ApiError && e.status === 404 ? of(null) : throwError(() => e))),
    );
    const [carrier, loads, invitations, saved] = await Promise.all([
      firstValueFrom(carrierOrNull),
      firstValueFrom(this.api.myLoads()),
      firstValueFrom(this.api.myInvitations()),
      Preferences.get({ key: AREA_KEY }),
    ]);
    this.carrier.set(carrier);
    this.isShipper.set(loads.length > 0);
    this.pendingInvitations.set(invitations);
    if (this.area() === null && (saved.value === 'shipper' || saved.value === 'carrier')) this.area.set(saved.value);
  }

  async setArea(area: Area): Promise<void> {
    this.area.set(area);
    await Preferences.set({ key: AREA_KEY, value: area });
  }

  /** Where the start screen should send the user, or null to stay and show invitations / the role choice. */
  startRoute(): string[] | null {
    if (this.pendingInvitations().length > 0) return null;
    const area = this.area();
    if (area === 'shipper' && this.isShipper()) return ['/s'];
    if (area === 'carrier' && this.isCarrier()) return ['/c'];
    if (this.isCarrier()) return ['/c'];
    if (this.isShipper()) return ['/s'];
    return null;
  }

  reset(): void {
    this.carrier.set(null);
    this.isShipper.set(false);
    this.pendingInvitations.set([]);
    this.area.set(null);
  }
}
