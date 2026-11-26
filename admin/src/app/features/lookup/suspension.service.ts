import { inject, Injectable } from '@angular/core';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { firstValueFrom, Observable } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { SuspendDialogComponent, SuspendDialogData } from './suspend-dialog.component';

/** The suspension actions (Admin only), each with the dialog that explains it. Resolves true when something changed. */
@Injectable({ providedIn: 'root' })
export class SuspensionService {
  private readonly api = inject(ApiService);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);

  suspendPerson(userId: string): Promise<boolean> {
    return this.run({
      title: 'Suspend this person',
      effect: "They won't be able to bid, be chosen as a driver, join a carrier or post loads. They can still sign in.",
      confirm: 'Suspend',
      jobs: { load: () => firstValueFrom(this.api.activeJobs(userId)), heading: 'Jobs already awarded — they can still finish these:' },
    }, (reason) => this.api.suspendUser(userId, reason), () => 'Suspended');
  }

  lockOut(userId: string): Promise<boolean> {
    return this.run({
      title: 'Lock out completely',
      effect: 'For fraud. They are signed out everywhere now.',
      warning: "They can't sign in at all until an Admin unlocks them.",
      confirm: 'Lock out',
      jobs: { load: () => firstValueFrom(this.api.activeJobs(userId)), heading: 'These loads will need staff action (a dispute decision or a refund):' },
    }, (reason) => this.api.lockOutUser(userId, reason), () => 'Locked out');
  }

  suspendCarrier(carrierId: string): Promise<boolean> {
    return this.run({
      title: 'Suspend carrier',
      effect: "The carrier can't bid or be awarded, and its open bids are withdrawn now. Shippers are told a bid was withdrawn, not why. " +
        'Jobs already awarded continue. Unsuspending later does not bring the bids back.',
      confirm: 'Suspend',
    }, (reason) => this.api.suspendCarrier(carrierId, reason), (r) => `Carrier suspended · ${withdrawn(r)}`);
  }

  suspendTruck(truckId: string): Promise<boolean> {
    return this.run({
      title: 'Suspend truck',
      effect: "The truck can't be used in bids, and open bids with it are withdrawn now. Jobs already awarded continue.",
      confirm: 'Suspend',
    }, (reason) => this.api.suspendTruck(truckId, reason), (r) => `Truck suspended · ${withdrawn(r)}`);
  }

  /** Lifting a suspension needs no reason dialog; it is audited server-side. */
  async lift(call: Observable<void>, done: string): Promise<boolean> {
    try {
      await firstValueFrom(call, { defaultValue: undefined });
      this.snack.open(done, undefined, { duration: 2500 });
      return true;
    } catch (e) {
      this.snack.open(ApiError.from(e).message, 'OK');
      return false;
    }
  }

  private async run<T>(data: SuspendDialogData, call: (reason: string) => Observable<T>, done: (result: T) => string): Promise<boolean> {
    const reason = await firstValueFrom(this.dialog.open<SuspendDialogComponent, SuspendDialogData, string>(SuspendDialogComponent, { data }).afterClosed());
    if (!reason) return false;
    try {
      const result = await firstValueFrom(call(reason), { defaultValue: undefined as T });
      this.snack.open(done(result), undefined, { duration: 4000 });
      return true;
    } catch (e) {
      this.snack.open(ApiError.from(e).message, 'OK');
      return false;
    }
  }
}

function withdrawn(r: unknown): string {
  const n = (r as { withdrawnBids?: number } | undefined)?.withdrawnBids ?? 0;
  return n === 1 ? '1 open bid withdrawn' : `${n} open bids withdrawn`;
}
