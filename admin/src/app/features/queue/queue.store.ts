import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api-error';
import { ApiService } from '../../core/api.service';
import { VerificationQueue } from '../../core/api.types';

export type QueueKind = 'documents' | 'payoutAccounts';

/**
 * The shared verification queue (oldest first, as the API returns it). Items this person just approved or rejected —
 * or found already handled — leave the lists at once, even if the next server refresh is still stale.
 */
@Injectable({ providedIn: 'root' })
export class QueueStore {
  private readonly api = inject(ApiService);
  private readonly raw = signal<VerificationQueue | null>(null);
  private readonly handled = signal<ReadonlySet<string>>(new Set());

  readonly type = signal('');
  readonly error = signal<string | null>(null);
  readonly loaded = computed(() => this.raw() !== null);
  readonly documents = computed(() => (this.raw()?.documents ?? []).filter((d) => !this.handled().has(d.id)));
  readonly payoutAccounts = computed(() => (this.raw()?.payoutAccounts ?? []).filter((a) => !this.handled().has(a.id)));

  async load(): Promise<void> {
    try {
      this.raw.set(await firstValueFrom(this.api.verificationQueue(this.type() || undefined)));
      this.error.set(null);
    } catch (e) {
      this.error.set(ApiError.from(e).message);
    }
  }

  /** The item as last seen from the server, even if it has since been handled (for the page that is showing it). */
  find<K extends QueueKind>(kind: K, id: string): VerificationQueue[K][number] | undefined {
    return (this.raw()?.[kind] as VerificationQueue[K][number][] | undefined)?.find((x) => x.id === id);
  }

  /** Still waiting according to the latest server list (and not handled here). */
  isWaiting(kind: QueueKind, id: string): boolean {
    return this.loaded() && !this.handled().has(id) && !!this.find(kind, id);
  }

  markHandled(id: string): void {
    this.handled.update((s) => new Set(s).add(id));
  }

  /** The next (or previous) unhandled item after `id`, in queue order. */
  neighbour(kind: QueueKind, id: string, step: 1 | -1): string | null {
    const all = (this.raw()?.[kind] ?? []) as { id: string }[];
    let i = all.findIndex((x) => x.id === id);
    if (i < 0) i = step === 1 ? -1 : all.length;
    for (let j = i + step; j >= 0 && j < all.length; j += step) if (!this.handled().has(all[j].id)) return all[j].id;
    return null;
  }
}
