import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, Input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  AlertController, IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonItem, IonLabel, IonList, IonNote, IonTitle,
  IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { Contacts, DeliveryCheckpoint, LoadStatus, LoadView } from '../../core/api/api.types';
import { PaymentReturnService } from '../../core/payments/payment-return.service';
import { ApiService } from '../../core/api/api.service';
import { MapPickerComponent } from '../../shared/map-picker/map-picker.component';
import { StatusChipComponent } from '../../shared/status-chip/status-chip.component';

/** The API's default auto-release window (Settings.AutoReleaseHours). */
export const AUTO_RELEASE_HOURS = 48;

/** The shipper's view of one load: details, bids link, payment state, contacts, delivery proof and confirmation. */
@Component({
  selector: 'app-load-detail',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonList, IonItem, IonLabel, IonNote, IonButton,
    DatePipe, DecimalPipe, TranslatePipe, MapPickerComponent, StatusChipComponent, RouterLink,
  ],
  templateUrl: './load-detail.page.html',
  styles: [`.proof { display: flex; gap: 8px; flex-wrap: wrap; } .proof img { width: 96px; height: 96px; object-fit: cover; border-radius: 6px; }`],
})
export class LoadDetailPage implements ViewWillEnter {
  private readonly api = inject(ApiService);
  private readonly alerts = inject(AlertController);
  private readonly translate = inject(TranslateService);
  private readonly payments = inject(PaymentReturnService);

  /** Route parameter (component input binding). */
  @Input() id = '';
  readonly load = signal<LoadView | null>(null);
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);
  readonly canCancel = computed(() => ['Draft', 'Open'].includes(this.load()?.status ?? ''));
  readonly isDraft = computed(() => this.load()?.status === 'Draft');
  readonly contacts = signal<Contacts | null>(null);
  readonly checkpoints = signal<DeliveryCheckpoint[]>([]);
  readonly deliveryProof = computed(() => this.checkpoints().find((c) => c.kind === 'Delivery') ?? null);
  /** When payment releases automatically if the shipper does nothing (the API's default 48 h after delivery is received). */
  readonly releaseAt = computed(() => {
    const proof = this.deliveryProof();
    return proof && this.load()?.status === 'Delivered' ? new Date(new Date(proof.receivedAt).getTime() + AUTO_RELEASE_HOURS * 3_600_000) : null;
  });

  constructor() {
    // A payment verified elsewhere (deep link, resume) for this load: show the new state.
    // Each result is handled once, and the page's own load signal is not tracked (refreshing replaces it,
    // which would otherwise re-run this effect forever).
    let handled: unknown = null;
    effect(() => {
      const result = this.payments.lastResult();
      if (!result || result === handled || result.loadId !== this.id) return;
      handled = result;
      untracked(() => {
        if (result.status !== this.load()?.status) void this.refresh();
      });
    });
  }

  ionViewWillEnter(): void {
    void this.refresh();
  }

  async refresh(): Promise<void> {
    this.error.set(null);
    try {
      const load = await firstValueFrom(this.api.load(this.id));
      this.load.set(load);
      await this.loadExtras(load.status);
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    }
  }

  /** Asks for confirmation unless `confirmed` (tests, or a caller that already asked). */
  async cancel(confirmed = false): Promise<void> {
    if (!confirmed && !(await this.confirm('loadDetail.cancelConfirm'))) return;
    await this.run(() => this.api.cancelLoad(this.id));
  }

  async checkPayment(): Promise<void> {
    this.busy.set(true);
    try {
      await this.payments.handleReturn();
      await this.refresh();
    } finally {
      this.busy.set(false);
    }
  }

  async payNow(): Promise<void> {
    if (!(await this.payments.reopenCheckout(this.id))) this.error.set(this.translate.instant('loadDetail.checkoutGone'));
  }

  async confirmDelivery(confirmed = false): Promise<void> {
    if (!confirmed && !(await this.confirm('loadDetail.confirmQuestion'))) return;
    await this.run(() => this.api.confirmDelivery(this.id));
  }

  async publish(): Promise<void> {
    await this.run(() => this.api.updateLoad(this.id, { publish: true }));
  }

  private async loadExtras(status: LoadStatus): Promise<void> {
    const paid = ['AwardedPaid', 'InTransit', 'Delivered', 'Disputed', 'Completed'].includes(status);
    const [contacts, checkpoints] = await Promise.all([
      paid ? firstValueFrom(this.api.contacts(this.id)).catch(() => null) : Promise.resolve(null),
      ['InTransit', 'Delivered', 'Disputed', 'Completed'].includes(status)
        ? firstValueFrom(this.api.delivery(this.id)).catch(() => [])
        : Promise.resolve([]),
    ]);
    this.contacts.set(contacts);
    this.checkpoints.set(checkpoints);
  }

  private async run(call: () => import('rxjs').Observable<unknown>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(call(), { defaultValue: undefined });
      await this.refresh();
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }

  private async confirm(messageKey: string): Promise<boolean> {
    const alert = await this.alerts.create({
      message: this.translate.instant(messageKey),
      buttons: [
        { text: this.translate.instant('common.no'), role: 'cancel' },
        { text: this.translate.instant('common.yes'), role: 'confirm' },
      ],
    });
    await alert.present();
    return (await alert.onDidDismiss()).role === 'confirm';
  }
}
