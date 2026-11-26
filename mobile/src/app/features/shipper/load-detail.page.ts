import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, Input, signal } from '@angular/core';
import {
  AlertController, IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonItem, IonLabel, IonList, IonNote, IonTitle,
  IonToolbar, ViewWillEnter,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { LoadView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { MapPickerComponent } from '../../shared/map-picker/map-picker.component';
import { StatusChipComponent } from '../../shared/status-chip/status-chip.component';

/** The shipper's view of one load. Bids, payment and delivery are added in the next task. */
@Component({
  selector: 'app-load-detail',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonList, IonItem, IonLabel, IonNote, IonButton,
    DatePipe, DecimalPipe, TranslatePipe, MapPickerComponent, StatusChipComponent,
  ],
  templateUrl: './load-detail.page.html',
})
export class LoadDetailPage implements ViewWillEnter {
  private readonly api = inject(ApiService);
  private readonly alerts = inject(AlertController);
  private readonly translate = inject(TranslateService);

  /** Route parameter (component input binding). */
  @Input() id = '';
  readonly load = signal<LoadView | null>(null);
  readonly error = signal<string | null>(null);
  readonly busy = signal(false);
  readonly canCancel = computed(() => ['Draft', 'Open'].includes(this.load()?.status ?? ''));
  readonly isDraft = computed(() => this.load()?.status === 'Draft');

  ionViewWillEnter(): void {
    void this.refresh();
  }

  async refresh(): Promise<void> {
    this.error.set(null);
    try {
      this.load.set(await firstValueFrom(this.api.load(this.id)));
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    }
  }

  /** Asks for confirmation unless `confirmed` (tests, or a caller that already asked). */
  async cancel(confirmed = false): Promise<void> {
    if (!confirmed && !(await this.confirm('loadDetail.cancelConfirm'))) return;
    await this.run(() => this.api.cancelLoad(this.id));
  }

  async publish(): Promise<void> {
    await this.run(() => this.api.updateLoad(this.id, { publish: true }));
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
