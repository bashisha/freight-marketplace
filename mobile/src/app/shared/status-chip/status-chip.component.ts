import { Component, computed, input } from '@angular/core';
import { IonChip } from '@ionic/angular';
import { TranslatePipe } from '@ngx-translate/core';

import { LoadStatus } from '../../core/api/api.types';

const COLORS: Record<LoadStatus, string> = {
  Draft: 'medium', Open: 'primary', AwardedPaymentPending: 'warning', AwardedPaid: 'tertiary', InTransit: 'tertiary',
  Delivered: 'secondary', Completed: 'success', Cancelled: 'medium', Expired: 'medium', Disputed: 'danger', Refunded: 'medium',
};

@Component({
  selector: 'app-status-chip',
  standalone: true,
  imports: [IonChip, TranslatePipe],
  template: `<ion-chip [color]="color()">{{ 'status.' + status() | translate }}</ion-chip>`,
})
export class StatusChipComponent {
  readonly status = input.required<LoadStatus>();
  readonly color = computed(() => COLORS[this.status()]);
}
