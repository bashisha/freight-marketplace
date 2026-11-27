import { DestroyRef, Directive, HostListener, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ActivatedRoute, Router } from '@angular/router';
import { firstValueFrom, map, Observable } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { poll } from '../../core/poll';
import { QueueKind, QueueStore } from './queue.store';
import { RejectDialogComponent, RejectDialogData } from './reject-dialog.component';

/**
 * Shared review behaviour: approve, reject with a reason, next/previous, and the keyboard
 * (A approve, R reject, J next, K previous). First action wins: if someone else got there first, say who and move on.
 */
@Directive()
export abstract class ReviewBase {
  protected readonly api = inject(ApiService);
  protected readonly store = inject(QueueStore);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);

  readonly id = toSignal(inject(ActivatedRoute).paramMap.pipe(map((p) => p.get('id') ?? '')), { initialValue: '' });
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  /** Set when the item turned out to be handled already (by someone else, or a moment ago). */
  readonly handledMessage = signal<string | null>(null);

  protected abstract readonly kind: QueueKind;
  protected abstract readonly path: string;
  protected abstract readonly rejectData: RejectDialogData;
  protected abstract approveCall(id: string): Observable<void>;
  protected abstract rejectCall(id: string, reason: string): Observable<void>;

  constructor() {
    poll(() => void this.store.load(), inject(DestroyRef));
  }

  /** Called when the route moves to another item. */
  protected resetForItem(): void {
    this.error.set(null);
    this.handledMessage.set(null);
  }

  get stillWaiting(): boolean {
    return this.store.isWaiting(this.kind, this.id());
  }

  async approve(): Promise<void> {
    await this.act(() => this.approveCall(this.id()), 'Approved');
  }

  async reject(): Promise<void> {
    if (this.busy() || this.handledMessage()) return;
    const reason = await firstValueFrom(this.dialog.open<RejectDialogComponent, RejectDialogData, string>(RejectDialogComponent, {
      data: this.rejectData, autoFocus: 'first-tabbable',
    }).afterClosed());
    if (reason) await this.act(() => this.rejectCall(this.id(), reason), 'Rejected');
  }

  next(step: 1 | -1 = 1): void {
    const target = this.store.neighbour(this.kind, this.id(), step);
    void this.router.navigate(target ? [this.path, target] : ['/queue']);
  }

  @HostListener('document:keydown', ['$event'])
  onKey(e: KeyboardEvent): void {
    const target = e.target as HTMLElement | null;
    if (this.dialog.openDialogs.length || e.ctrlKey || e.metaKey || e.altKey) return;
    if (target && ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName)) return;
    const k = e.key.toLowerCase();
    if (k === 'a') void this.approve();
    else if (k === 'r') void this.reject();
    else if (k === 'j') this.next(1);
    else if (k === 'k') this.next(-1);
  }

  private async act(call: () => Observable<void>, done: string): Promise<void> {
    if (this.busy() || this.handledMessage()) return;
    this.busy.set(true);
    this.error.set(null);
    const id = this.id();
    try {
      await firstValueFrom(call(), { defaultValue: undefined });
      this.store.markHandled(id);
      this.snack.open(done, undefined, { duration: 2000 });
      this.next(1);
    } catch (e) {
      const err = ApiError.from(e);
      if (err.code === 'already_handled') {
        this.store.markHandled(id);
        this.handledMessage.set(err.message);
      } else {
        this.error.set(err.message);
      }
    } finally {
      this.busy.set(false);
    }
  }
}
