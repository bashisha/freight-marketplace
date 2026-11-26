import { effect, inject, Injectable, Injector, runInInjectionContext, signal } from '@angular/core';
import { App } from '@capacitor/app';
import { Directory, Filesystem } from '@capacitor/filesystem';
import { Preferences } from '@capacitor/preferences';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../api/api-error';
import { ApiService } from '../api/api.service';
import { SessionService } from '../auth/session.service';
import { NetworkService } from '../device/network.service';
import { dataUrlToBlob } from '../device/photo.service';

const KEY = 'outbox.deliveries';

export interface OutboxItem {
  id: string;
  loadId: string;
  lat: number;
  lng: number;
  /** Device time of the first photo; sent as-is so the server knows when delivery really happened. */
  capturedAt: string;
  photoPaths: string[];
  status: 'pending' | 'failed';
  error?: string;
}

export interface DeliveryDraft {
  loadId: string;
  lat: number;
  lng: number;
  capturedAt: string;
  photos: Blob[];
}

/**
 * Delivery proof that couldn't be sent yet (no signal at the drop-off). Photos are kept in app storage and the
 * entries in Preferences, so they survive the app being closed. Sent when the connection comes back, the app
 * resumes, or the app starts. Rejections the server will repeat (4xx) are kept as "failed" for the driver to see.
 */
@Injectable({ providedIn: 'root' })
export class OutboxService {
  private readonly api = inject(ApiService);
  private readonly network = inject(NetworkService);
  private readonly session = inject(SessionService);
  private readonly injector = inject(Injector);
  /** Capacitor plugins as fields so tests can replace them. */
  files: Pick<typeof Filesystem, 'writeFile' | 'readFile' | 'deleteFile' | 'mkdir'> = Filesystem;
  app: Pick<typeof App, 'addListener'> = App;

  readonly pending = signal<OutboxItem[]>([]);
  private flushing: Promise<void> | null = null;
  private initialised = false;

  async init(): Promise<void> {
    if (!this.initialised) {
      this.initialised = true;
      // Set up synchronously, before any await, while the injector is certainly alive.
      runInInjectionContext(this.injector, () =>
        effect(() => {
          if (this.network.online()) void this.flush();
        }),
      );
      void this.app.addListener('resume', () => void this.flush()).catch(() => undefined);
      void this.network.start();
      // Prepare storage now, while online: it creates the folder and, in a browser, loads the plugin's code
      // (which can't be fetched later at a drop-off with no signal).
      void this.files.mkdir({ path: 'outbox', directory: Directory.Data, recursive: true }).catch(() => undefined);
    }
    await this.load();
    await this.flush();
  }

  async load(): Promise<void> {
    const { value } = await Preferences.get({ key: KEY });
    this.pending.set(value ? (JSON.parse(value) as OutboxItem[]) : []);
  }

  async enqueueDelivery(draft: DeliveryDraft): Promise<void> {
    const id = `${draft.loadId}-${Date.now()}`;
    const photoPaths: string[] = [];
    for (const [i, photo] of draft.photos.entries()) {
      const path = `outbox/${id}/${i}.jpg`;
      await this.files.writeFile({ path, data: await toBase64(photo), directory: Directory.Data, recursive: true });
      photoPaths.push(path);
    }
    const item: OutboxItem = { id, loadId: draft.loadId, lat: draft.lat, lng: draft.lng, capturedAt: draft.capturedAt, photoPaths, status: 'pending' };
    await this.save([...this.pending(), item]);
  }

  /** Sends every pending item once. Concurrent calls share one run. */
  flush(): Promise<void> {
    this.flushing ??= this.doFlush().finally(() => (this.flushing = null));
    return this.flushing;
  }

  async discard(id: string): Promise<void> {
    const item = this.pending().find((i) => i.id === id);
    if (item) await this.deleteFiles(item);
    await this.save(this.pending().filter((i) => i.id !== id));
  }

  forLoad(loadId: string): OutboxItem | undefined {
    return this.pending().find((i) => i.loadId === loadId);
  }

  /** Puts a failed item back in the queue and tries again. */
  async retry(id: string): Promise<void> {
    await this.save(this.pending().map((i) => (i.id === id ? { ...i, status: 'pending' as const, error: undefined } : i)));
    await this.flush();
  }

  private async doFlush(): Promise<void> {
    // Proof is sent as the signed-in driver; with nobody signed in, wait.
    if (!this.session.isSignedIn()) return;
    for (const item of this.pending().filter((i) => i.status === 'pending')) {
      try {
        const form = new FormData();
        form.append('lat', String(item.lat));
        form.append('lng', String(item.lng));
        form.append('capturedAt', item.capturedAt);
        for (const path of item.photoPaths) {
          const { data } = await this.files.readFile({ path, directory: Directory.Data });
          form.append('photos', dataUrlToBlob(`data:image/jpeg;base64,${data}`), path.split('/').pop());
        }
        await firstValueFrom(this.api.deliver(item.loadId, form), { defaultValue: undefined });
        await this.deleteFiles(item);
        await this.save(this.pending().filter((i) => i.id !== item.id));
      } catch (e) {
        if (e instanceof ApiError && e.code === 'not_in_transit' && (await this.alreadyDelivered(item.loadId))) {
          // An earlier attempt reached the server even though we saw an error (e.g. a timeout): it's done.
          await this.deleteFiles(item);
          await this.save(this.pending().filter((i) => i.id !== item.id));
          continue;
        }
        const retryable = !(e instanceof ApiError) || e.offline || e.status >= 500 || [401, 403, 408, 429].includes(e.status);
        if (!retryable) {
          await this.save(this.pending().map((i) => (i.id === item.id ? { ...i, status: 'failed' as const, error: (e as ApiError).message } : i)));
        }
        // Retryable: leave it for the next flush.
      }
    }
  }

  private async alreadyDelivered(loadId: string): Promise<boolean> {
    try {
      const load = await firstValueFrom(this.api.load(loadId));
      return ['Delivered', 'Completed', 'Disputed'].includes(load.status);
    } catch {
      return false;
    }
  }

  private async deleteFiles(item: OutboxItem): Promise<void> {
    for (const path of item.photoPaths) await this.files.deleteFile({ path, directory: Directory.Data }).catch(() => undefined);
  }

  private async save(items: OutboxItem[]): Promise<void> {
    this.pending.set(items);
    await Preferences.set({ key: KEY, value: JSON.stringify(items) });
  }
}

function toBase64(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(String(reader.result).split(',')[1] ?? '');
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(blob);
  });
}
