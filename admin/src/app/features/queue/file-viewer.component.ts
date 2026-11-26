import { Component, DestroyRef, effect, inject, Injectable, input, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';

/** Downloads a short-lived file link into memory. Its own service so tests can replace it. */
@Injectable({ providedIn: 'root' })
export class FileFetcher {
  async fetchBlob(url: string): Promise<Blob> {
    const res = await fetch(url, { cache: 'no-store', credentials: 'omit' });
    if (!res.ok) throw new Error(`File request failed (${res.status})`);
    return res.blob();
  }
}

/**
 * Shows a document or evidence file large: photos with zoom and rotate, PDFs in a frame. The file is held in a blob
 * URL that is released when the viewer goes away, so nothing lingers in the browser. If the storage refuses a direct
 * download (e.g. no CORS rule for this site), the short-lived link itself is shown instead.
 */
@Component({
  selector: 'adm-file-viewer',
  imports: [MatButtonModule],
  template: `
    @if (failed()) {
      <p class="muted">Couldn't load a preview. <a [href]="url()" target="_blank" rel="noopener noreferrer">Open the file</a> (link works for 5 minutes).</p>
    } @else if (kind() === 'pdf' && frameSrc()) {
      <iframe class="file" [src]="frameSrc()" title="Document"></iframe>
    } @else if (kind() === 'image' && objectUrl()) {
      <div class="tools">
        <button mat-stroked-button type="button" (click)="zoom(0.25)">Zoom in</button>
        <button mat-stroked-button type="button" (click)="zoom(-0.25)">Zoom out</button>
        <button mat-stroked-button type="button" (click)="rotate()">Rotate</button>
        <button mat-button type="button" (click)="reset()">Reset</button>
      </div>
      <div class="frame">
        <img class="file" [src]="objectUrl()" [style.transform]="transform()" alt="Uploaded file" />
      </div>
    } @else {
      <p class="muted">Loading the file…</p>
    }
  `,
  styles: `
    .tools { display: flex; gap: 8px; margin-bottom: 8px; }
    .frame { overflow: auto; max-height: 70vh; border: 1px solid #ddd; background: #fafafa; text-align: center; }
    img.file { max-width: 100%; transform-origin: center center; transition: transform 0.15s; }
    iframe.file { width: 100%; height: 70vh; border: 1px solid #ddd; }
  `,
})
export class FileViewerComponent {
  readonly url = input.required<string>();

  private readonly fetcher = inject(FileFetcher);
  private readonly sanitizer = inject(DomSanitizer);
  readonly objectUrl = signal<string | null>(null);
  readonly frameSrc = signal<SafeResourceUrl | null>(null);
  readonly kind = signal<'image' | 'pdf' | null>(null);
  readonly failed = signal(false);
  private readonly scale = signal(1);
  private readonly degrees = signal(0);
  readonly transform = () => `scale(${this.scale()}) rotate(${this.degrees()}deg)`;

  constructor() {
    effect(() => {
      const url = this.url();
      untracked(() => void this.show(url));
    });
    inject(DestroyRef).onDestroy(() => this.release());
  }

  zoom(by: number): void {
    this.scale.update((s) => Math.min(4, Math.max(0.5, s + by)));
  }

  rotate(): void {
    this.degrees.update((d) => (d + 90) % 360);
  }

  reset(): void {
    this.scale.set(1);
    this.degrees.set(0);
  }

  private async show(url: string): Promise<void> {
    this.release();
    this.reset();
    this.failed.set(false);
    try {
      const blob = await this.fetcher.fetchBlob(url);
      const objectUrl = URL.createObjectURL(blob);
      this.objectUrl.set(objectUrl);
      const pdf = blob.type === 'application/pdf';
      this.kind.set(pdf ? 'pdf' : 'image');
      this.frameSrc.set(pdf ? this.sanitizer.bypassSecurityTrustResourceUrl(objectUrl) : null);
    } catch {
      this.failed.set(true);
    }
  }

  private release(): void {
    const current = this.objectUrl();
    if (current) URL.revokeObjectURL(current);
    this.objectUrl.set(null);
    this.frameSrc.set(null);
    this.kind.set(null);
  }
}
