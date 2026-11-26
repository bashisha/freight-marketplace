import { Component, computed, ElementRef, inject, OnInit, signal, viewChild } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import {
  IonBackButton, IonButton, IonButtons, IonContent, IonHeader, IonInput, IonItem, IonLabel, IonList, IonListHeader, IonNote,
  IonSelect, IonSelectOption, IonTitle, IonToolbar,
} from '@ionic/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';

import { ApiError } from '../../core/api/api-error';
import { DocumentItem, DocumentType, TruckView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { PhotoService } from '../../core/device/photo.service';

export const DOC_TYPES: DocumentType[] = ['NationalId', 'DriverLicense', 'TruckRegistration', 'TruckInsurance', 'BusinessLicense'];
const NEEDS_EXPIRY: DocumentType[] = ['DriverLicense', 'TruckInsurance'];
const NEEDS_TRUCK: DocumentType[] = ['TruckRegistration', 'TruckInsurance'];

/** Upload a document for review (photo, or a PDF), and see the status of what's been sent. */
@Component({
  selector: 'app-documents',
  standalone: true,
  imports: [
    IonHeader, IonToolbar, IonButtons, IonBackButton, IonTitle, IonContent, IonList, IonListHeader, IonItem, IonLabel, IonSelect,
    IonSelectOption, IonInput, IonButton, IonNote, TranslatePipe,
  ],
  template: `
    <ion-header>
      <ion-toolbar>
        <ion-buttons slot="start"><ion-back-button defaultHref="/c/setup" /></ion-buttons>
        <ion-title>{{ 'documents.title' | translate }}</ion-title>
      </ion-toolbar>
    </ion-header>
    <ion-content class="ion-padding">
      <ion-list>
        <ion-item>
          <ion-select [label]="'documents.type' | translate" labelPlacement="stacked" interface="action-sheet"
            [value]="type()" (ionChange)="type.set($any($event).detail.value)">
            @for (t of types; track t) { <ion-select-option [value]="t">{{ 'docType.' + t | translate }}</ion-select-option> }
          </ion-select>
        </ion-item>
        @if (needsTruck()) {
          <ion-item>
            <ion-select [label]="'documents.truck' | translate" labelPlacement="stacked" [value]="truckId()" (ionChange)="truckId.set($any($event).detail.value)">
              @for (t of trucks(); track t.id) { <ion-select-option [value]="t.id">{{ t.plateNumber }}</ion-select-option> }
            </ion-select>
          </ion-item>
        }
        @if (needsExpiry()) {
          <ion-item>
            <ion-input type="date" [label]="'documents.expiresOn' | translate" labelPlacement="stacked" [min]="today"
              [value]="expiresOn()" (ionChange)="expiresOn.set($any($event).detail.value ?? '')" />
          </ion-item>
        }
      </ion-list>
      <ion-button size="small" fill="outline" (click)="photo('camera')">{{ 'photo.take' | translate }}</ion-button>
      <ion-button size="small" fill="outline" (click)="photo('gallery')">{{ 'photo.choose' | translate }}</ion-button>
      <ion-button size="small" fill="outline" (click)="pdfInput().nativeElement.click()">{{ 'documents.pdf' | translate }}</ion-button>
      <input #pdf type="file" accept="application/pdf" hidden (change)="onPdf($event)" />
      @if (file()) { <p>{{ 'documents.fileReady' | translate }}</p> }
      @if (error()) { <ion-note color="danger" role="alert" style="display:block">{{ error() }}</ion-note> }
      @if (message()) { <ion-note color="success" role="status" style="display:block">{{ message() }}</ion-note> }
      <ion-button expand="block" class="ion-margin-top" [disabled]="busy()" (click)="upload()">{{ 'documents.send' | translate }}</ion-button>

      <ion-list>
        <ion-list-header>{{ 'documents.sent' | translate }}</ion-list-header>
        @for (d of docs(); track d.id) {
          <ion-item>
            <ion-label class="ion-text-wrap">
              <h3>{{ 'docType.' + d.type | translate }} @if (plate(d.truckId); as p) { · {{ p }} }</h3>
              <p>{{ 'checklist.state.' + d.status.toLowerCase() | translate }} @if (d.rejectReason) { — {{ d.rejectReason }} }
                @if (d.expiresOn) { · {{ 'documents.expires' | translate: { date: d.expiresOn } }} }</p>
            </ion-label>
          </ion-item>
        }
      </ion-list>
    </ion-content>
  `,
})
export class DocumentsPage implements OnInit {
  private readonly api = inject(ApiService);
  private readonly photos = inject(PhotoService);
  private readonly translate = inject(TranslateService);
  private readonly route = inject(ActivatedRoute, { optional: true });
  readonly pdfInput = viewChild.required<ElementRef<HTMLInputElement>>('pdf');

  readonly types = DOC_TYPES;
  readonly today = new Date().toISOString().slice(0, 10);
  readonly type = signal<DocumentType>('NationalId');
  readonly truckId = signal<string | null>(null);
  readonly expiresOn = signal('');
  readonly file = signal<Blob | null>(null);
  readonly docs = signal<DocumentItem[]>([]);
  readonly trucks = signal<TruckView[]>([]);
  readonly busy = signal(false);
  readonly error = signal<string | null>(null);
  readonly message = signal<string | null>(null);
  readonly needsExpiry = computed(() => NEEDS_EXPIRY.includes(this.type()));
  readonly needsTruck = computed(() => NEEDS_TRUCK.includes(this.type()));

  async ngOnInit(): Promise<void> {
    const q = this.route?.snapshot.queryParamMap;
    const t = q?.get('type') as DocumentType | null;
    if (t && DOC_TYPES.includes(t)) this.type.set(t);
    if (q?.get('truckId')) this.truckId.set(q.get('truckId'));
    await this.refresh();
  }

  async refresh(): Promise<void> {
    const [docs, carrier] = await Promise.all([
      firstValueFrom(this.api.myDocuments()).catch(() => []),
      firstValueFrom(this.api.myCarrier()).catch(() => null),
    ]);
    this.docs.set(docs);
    this.trucks.set(carrier?.trucks ?? []);
  }

  plate(truckId: string | null): string | null {
    return truckId ? (this.trucks().find((t) => t.id === truckId)?.plateNumber ?? null) : null;
  }

  async photo(source: 'camera' | 'gallery'): Promise<void> {
    try {
      this.file.set(await this.photos.take(source));
    } catch {
      // Camera closed.
    }
  }

  onPdf(event: Event): void {
    const f = (event.target as HTMLInputElement).files?.[0];
    if (f) this.file.set(f);
  }

  async upload(): Promise<void> {
    this.message.set(null);
    const missing = !this.file() ? 'documents.errors.file'
      : this.needsTruck() && !this.truckId() ? 'documents.errors.truck'
      : this.needsExpiry() && !this.expiresOn() ? 'documents.errors.expiry' : null;
    if (missing) {
      this.error.set(this.translate.instant(missing));
      return;
    }
    const form = new FormData();
    form.append('type', this.type());
    if (this.needsExpiry()) form.append('expiresOn', this.expiresOn());
    if (this.needsTruck()) form.append('truckId', this.truckId()!);
    const file = this.file()!;
    form.append('file', file, file.type === 'application/pdf' ? 'document.pdf' : 'document.jpg');
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.api.uploadDocument(form));
      this.file.set(null);
      this.expiresOn.set('');
      this.message.set(this.translate.instant('documents.sentOk'));
      await this.refresh();
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.message : String(e));
    } finally {
      this.busy.set(false);
    }
  }
}
