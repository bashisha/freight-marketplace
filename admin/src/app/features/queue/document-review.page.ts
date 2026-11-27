import { Component, effect, signal, untracked } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatSnackBarModule } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { QueueDocument, UserDetail } from '../../core/api.types';
import { eat } from '../../core/format';
import { FileViewerComponent } from './file-viewer.component';
import { DOCUMENT_REASONS } from './reject-dialog.component';
import { ReviewBase } from './review-base';

/** One document, shown large next to who it belongs to and their other documents. */
@Component({
  selector: 'adm-document-review',
  imports: [MatButtonModule, MatSnackBarModule, RouterLink, FileViewerComponent],
  template: `
    <p><a routerLink="/queue">← Queue</a></p>
    @if (item(); as d) {
      <h1>{{ d.type }} · {{ d.ownerName ?? 'No name' }}</h1>
      @if (handledMessage()) {
        <p class="banner" role="status">{{ handledMessage() }}</p>
      } @else if (store.loaded() && !stillWaiting) {
        <p class="banner" role="status">This document is no longer waiting. Someone else handled it.</p>
      }
      <div class="layout">
        <section class="file-pane">
          @if (fileUrl()) { <adm-file-viewer [url]="fileUrl()!" /> } @else { <p class="muted">Loading the file…</p> }
        </section>
        <aside class="facts">
          <dl>
            <dt>Person</dt><dd>{{ d.ownerName ?? '—' }} · {{ d.ownerPhone ?? '—' }}</dd>
            @if (d.carrierName) { <dt>Carrier</dt><dd>{{ d.carrierName }}</dd> }
            @if (d.truckPlate) { <dt>Truck</dt><dd>{{ d.truckPlate }}</dd> }
            <dt>Expires</dt><dd>{{ d.expiresOn ?? 'No expiry date' }}</dd>
            <dt>Uploaded</dt><dd>{{ eat(d.createdAt) }}</dd>
          </dl>
          <h3>Their other documents</h3>
          @for (o of otherDocs(); track o.id) {
            <div class="other">{{ o.type }} · {{ o.status }}@if (o.expiresOn) { · expires {{ o.expiresOn }} }</div>
          } @empty { <p class="muted">None.</p> }
          @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
          <div class="actions">
            <button mat-flat-button type="button" [disabled]="busy() || !!handledMessage() || !stillWaiting" (click)="approve()">Approve</button>
            <button mat-stroked-button color="warn" type="button" [disabled]="busy() || !!handledMessage() || !stillWaiting" (click)="reject()">Reject</button>
            <button mat-button type="button" (click)="next(1)">Next</button>
          </div>
          <p class="muted keys">Keys: A approve · R reject · J next · K previous</p>
        </aside>
      </div>
    } @else if (store.loaded()) {
      <p>This document is no longer in the queue.</p>
    } @else {
      <p class="muted">Loading…</p>
    }
  `,
  styles: `
    .layout { display: grid; grid-template-columns: minmax(0, 2fr) minmax(260px, 1fr); gap: 24px; }
    dl { display: grid; grid-template-columns: max-content 1fr; gap: 4px 12px; margin: 0 0 16px; }
    dt { color: #5f6368; }
    .actions { display: flex; gap: 8px; margin-top: 16px; flex-wrap: wrap; }
    .banner { background: #fff4e5; padding: 8px 12px; border-radius: 4px; }
    .keys { font-size: 12px; }
  `,
})
export class DocumentReviewPage extends ReviewBase {
  protected readonly kind = 'documents' as const;
  protected readonly path = '/queue/documents';
  protected readonly rejectData = { title: 'Reject document', confirm: 'Reject document', reasons: DOCUMENT_REASONS };
  readonly eat = eat;

  /** Kept once seen, so the page doesn't blank if a refresh shows someone else handled it. */
  readonly item = signal<QueueDocument | undefined>(undefined);
  readonly fileUrl = signal<string | null>(null);
  readonly otherDocs = signal<UserDetail['documents']>([]);

  constructor() {
    super();
    effect(() => {
      const id = this.id();
      untracked(() => {
        this.resetForItem();
        this.item.set(undefined);
        this.fileUrl.set(null);
        this.otherDocs.set([]);
        void this.loadFile(id);
      });
    });
    effect(() => {
      const found = this.store.find('documents', this.id());
      if (found && untracked(() => this.item()?.id) !== found.id) {
        untracked(() => {
          this.item.set(found);
          void this.loadOwner(found);
        });
      }
    });
  }

  protected approveCall(id: string) { return this.api.approveDocument(id); }
  protected rejectCall(id: string, reason: string) { return this.api.rejectDocument(id, reason); }

  private async loadFile(id: string): Promise<void> {
    if (!id) return;
    try {
      this.fileUrl.set((await firstValueFrom(this.api.documentFile(id))).url);
    } catch {
      this.error.set("Couldn't load the file link.");
    }
  }

  private async loadOwner(d: QueueDocument): Promise<void> {
    try {
      const owner = await firstValueFrom(this.api.user(d.ownerUserId));
      this.otherDocs.set(owner.documents.filter((o) => o.id !== d.id));
    } catch {
      this.otherDocs.set([]);
    }
  }
}
