import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, Input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonInput, IonItem, IonLabel, IonList, IonListHeader, IonNote,
  IonSelect, IonSelectOption, IonTextarea, IonTitle, IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';
import { firstValueFrom, Subject, debounceTime } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { BidView, LoadView, PayoutBreakdown } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { RoleService } from '../../core/context/role.service';
import { MapPickerComponent } from '../../shared/map-picker/map-picker.component';

export interface ReasonView {
  code: string;
  link: string[] | null;
  queryParams?: Record<string, string>;
}

/** Where a carrier can fix each eligibility reason the API gives (BidEligibility codes). */
export function reasonView(code: string, truckId: string | null): ReasonView {
  const docs = (type: string, truck = false): ReasonView => ({
    code, link: ['/c/documents'], queryParams: truck && truckId ? { type, truckId } : { type },
  });
  switch (code) {
    case 'owner_not_verified': return docs('NationalId');
    case 'driver_license_missing_or_expired': return docs('DriverLicense');
    case 'driver_id_missing': return docs('NationalId');
    case 'truck_registration_missing': return docs('TruckRegistration', true);
    case 'truck_insurance_missing_or_expired': return docs('TruckInsurance', true);
    case 'driver_not_member': return { code, link: ['/c/drivers'] };
    default: return { code, link: null };
  }
}

/** A load as a carrier sees it, with the bid sheet (take-home quote, truck and driver, eligibility explained). */
@Component({
  selector: 'app-load-for-carrier',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonList, IonListHeader, IonItem, IonLabel, IonInput,
    IonSelect, IonSelectOption, IonTextarea, IonButton, IonNote, RouterLink, DatePipe, DecimalPipe, TranslatePipe, MapPickerComponent,
  ],
  templateUrl: './load-for-carrier.page.html',
})
export class LoadForCarrierPage implements ViewWillEnter {
  private readonly api = inject(ApiService);
  readonly roles = inject(RoleService);

  /** Route parameter. */
  @Input() id = '';
  readonly load = signal<LoadView | null>(null);
  readonly myBid = signal<BidView | null>(null);
  readonly amount = signal<number | null>(null);
  readonly quote = signal<PayoutBreakdown | null>(null);
  readonly truckId = signal<string | null>(null);
  readonly driverId = signal<string | null>(null);
  readonly note = signal('');
  readonly reasons = signal<ReasonView[]>([]);
  readonly editing = signal(false);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);

  readonly trucks = computed(() => {
    const l = this.load();
    return (this.roles.carrier()?.trucks ?? []).filter((t) => !l || (t.truckTypeCode === l.requiredTruckTypeCode && t.capacityTonnes >= l.weightTonnes));
  });
  readonly drivers = computed(() => (this.roles.carrier()?.members ?? []).filter((m) => m.isDriver));
  readonly canBidHere = computed(() => this.load()?.status === 'Open' && this.roles.canBid());
  private readonly amounts = new Subject<number>();

  constructor() {
    this.amounts.pipe(debounceTime(400)).subscribe((a) => void this.updateQuote(a));
  }

  ionViewWillEnter(): void {
    void this.refresh();
  }

  async refresh(): Promise<void> {
    this.error.set(null);
    try {
      if (!this.roles.carrier()) await this.roles.refresh();
      const [load, bid] = await Promise.all([
        firstValueFrom(this.api.load(this.id)),
        firstValueFrom(this.api.myBid(this.id)).catch(() => null),
      ]);
      this.load.set(load);
      this.myBid.set(bid && bid.status !== 'Withdrawn' ? bid : null);
      // Sensible defaults: the only fitting truck, and me if I drive (else the only driver).
      if (!this.truckId() && this.trucks().length === 1) this.truckId.set(this.trucks()[0].id);
      if (!this.driverId()) {
        const meDriver = this.roles.member()?.isDriver ? this.roles.member()!.userId : null;
        this.driverId.set(meDriver ?? (this.drivers().length === 1 ? this.drivers()[0].userId : null));
      }
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    }
  }

  onAmount(value: string | number | null | undefined): void {
    const n = Number(value);
    this.amount.set(value === '' || value === null || value === undefined || isNaN(n) ? null : n);
    if (this.amount() && this.amount()! > 0) this.amounts.next(this.amount()!);
    else this.quote.set(null);
  }

  async updateQuote(amount: number): Promise<void> {
    try {
      this.quote.set(await firstValueFrom(this.api.bidQuote(this.id, amount)));
    } catch {
      this.quote.set(null);
    }
  }

  startEdit(): void {
    const bid = this.myBid();
    if (bid) {
      this.amount.set(bid.amount);
      this.note.set(bid.note ?? '');
      void this.updateQuote(bid.amount);
    }
    this.editing.set(true);
  }

  async submit(): Promise<void> {
    const amount = this.amount();
    if (!amount || amount <= 0 || !this.truckId() || !this.driverId()) {
      this.error.set('bidSheet.incomplete');
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.reasons.set([]);
    try {
      // Explain what's missing before trying, rather than a bare refusal.
      const check = await firstValueFrom(this.api.eligibility(this.truckId()!, this.driverId()!, this.id));
      if (!check.ok) {
        this.reasons.set(check.reasons.map((c) => reasonView(c, this.truckId())));
        return;
      }
      await firstValueFrom(this.api.placeBid(this.id, { amount, truckId: this.truckId()!, driverUserId: this.driverId()!, note: this.note().trim() || null }));
      this.editing.set(false);
      await this.refresh();
    } catch (e) {
      if (e instanceof ApiError && e.code === 'not_eligible') this.reasons.set(e.reasons.map((c) => reasonView(c, this.truckId())));
      else this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }

  async withdraw(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.withdrawBid(this.id), { defaultValue: undefined });
      this.myBid.set(null);
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
