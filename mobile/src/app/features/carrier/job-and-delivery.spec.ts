import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

import { ApiMock, fail, ok } from '../../../testing/api-mock';
import { testI18n } from '../../../testing/test-i18n';
import { LoadView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { SessionService } from '../../core/auth/session.service';
import { LocationService } from '../../core/device/location.service';
import { NetworkService } from '../../core/device/network.service';
import { PhotoService } from '../../core/device/photo.service';
import { OutboxService } from '../../core/offline/outbox.service';
import { DeliverPage } from './deliver.page';
import { JobPage } from './job.page';

/** In-memory stand-in for the Capacitor Filesystem plugin. */
function memoryFiles() {
  const store = new Map<string, string>();
  return {
    store,
    writeFile: vi.fn(async (o: { path: string; data: string }) => { store.set(o.path, o.data); return { uri: o.path }; }),
    readFile: vi.fn(async (o: { path: string }) => ({ data: store.get(o.path)! })),
    deleteFile: vi.fn(async (o: { path: string }) => { store.delete(o.path); }),
    mkdir: vi.fn(async () => undefined),
  };
}

const load = (status: LoadView['status']) => ({
  id: 'L1', status, pickupLandmark: 'Wukro market', dropoffLandmark: 'Adigrat', pickupLat: 13.78, pickupLng: 39.6, dropoffLat: 14.27,
  dropoffLng: 39.46, weightTonnes: 6, cargoTypeCode: 'grain', requiredTruckTypeCode: 'flatbed', distanceKm: 60,
  pickupWindowStart: '2026-12-03T08:00:00Z', pickupWindowEnd: '2026-12-03T14:00:00Z', bidDeadline: '2026-12-02T08:00:00Z', targetPrice: null,
}) as LoadView;
const contacts = { shipper: [{ name: 'Shipper', phone: '+251911000009' }], carrier: { name: 'Haile Transport', owner: { name: 'Haile', phone: '+251911000001' }, driver: { name: 'Haile', phone: '+251911000001' } } };

function setup(api: ApiMock, gps: { lat: number; lng: number } | null = { lat: 14.27, lng: 39.46 }) {
  localStorage.clear();
  TestBed.configureTestingModule({ providers: [provideRouter([]), testI18n(), { provide: ApiService, useValue: api }] });
  vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  TestBed.inject(LocationService).current = vi.fn().mockResolvedValue(gps);
  const files = memoryFiles();
  TestBed.inject(SessionService).accessToken.set('token'); // the outbox only sends for a signed-in driver
  const outbox = TestBed.inject(OutboxService);
  outbox.files = files as never;
  TestBed.inject(PhotoService).camera = { getPhoto: vi.fn().mockResolvedValue({ dataUrl: 'data:image/jpeg;base64,AAAA' }) } as never;
  return { outbox, files, network: TestBed.inject(NetworkService) };
}

describe('OutboxService', () => {
  const photo = () => new Blob([new Uint8Array([1, 2, 3])], { type: 'image/jpeg' });

  it('deliver_offline_queuesAndSendsWithOriginalCapturedAt', async () => {
    const deliver = vi.fn().mockReturnValueOnce(fail(0, 'offline')()).mockReturnValue(ok(undefined)());
    const { outbox, files } = setup({ deliver });
    await outbox.enqueueDelivery({ loadId: 'L1', lat: 14.27, lng: 39.46, capturedAt: '2026-12-03T15:00:00.000Z', photos: [photo(), photo()] });
    expect(outbox.pending().length).toBe(1);
    expect(files.store.size).toBe(2);

    await outbox.flush(); // still offline
    expect(outbox.pending().length).toBe(1);

    await outbox.flush(); // back online
    const form = deliver.mock.calls[1][1] as FormData;
    expect(deliver.mock.calls[1][0]).toBe('L1');
    expect(form.get('capturedAt')).toBe('2026-12-03T15:00:00.000Z');
    expect(form.get('lat')).toBe('14.27');
    expect(form.getAll('photos').length).toBe(2);
    expect(outbox.pending()).toEqual([]);
    expect(files.store.size).toBe(0);
  });

  it('outbox_rejectedByApi_markedFailedNotRetried', async () => {
    const deliver = fail(422, 'captured_at_invalid', 'The delivery time must be after pickup.');
    const { outbox } = setup({ deliver });
    await outbox.enqueueDelivery({ loadId: 'L1', lat: 1, lng: 2, capturedAt: '2026-12-03T15:00:00.000Z', photos: [photo()] });
    await outbox.flush();
    await outbox.flush();
    expect(deliver).toHaveBeenCalledTimes(1);
    expect(outbox.pending()[0].status).toBe('failed');
    expect(outbox.pending()[0].error).toBe('The delivery time must be after pickup.');
  });

  it('outbox_serverError_keptForRetry', async () => {
    const deliver = fail(503, 'http_503');
    const { outbox } = setup({ deliver });
    await outbox.enqueueDelivery({ loadId: 'L1', lat: 1, lng: 2, capturedAt: '2026-12-03T15:00:00.000Z', photos: [photo()] });
    await outbox.flush();
    await outbox.flush();
    expect(deliver).toHaveBeenCalledTimes(2);
    expect(outbox.pending()[0].status).toBe('pending');
  });

  it('outbox_survivesRestart', async () => {
    const { outbox } = setup({ deliver: fail(0, 'offline') });
    await outbox.enqueueDelivery({ loadId: 'L1', lat: 1, lng: 2, capturedAt: '2026-12-03T15:00:00.000Z', photos: [photo()] });
    outbox.pending.set([]);
    await outbox.load();
    expect(outbox.pending().map((i) => i.loadId)).toEqual(['L1']);
  });

  it('comingOnline_flushes', async () => {
    const deliver = ok(undefined);
    const { outbox, network } = setup({ deliver });
    network.online.set(false);
    await outbox.init();
    await outbox.enqueueDelivery({ loadId: 'L1', lat: 1, lng: 2, capturedAt: '2026-12-03T15:00:00.000Z', photos: [photo()] });
    network.online.set(true);
    TestBed.flushEffects();
    await vi.waitFor(() => expect(deliver).toHaveBeenCalled());
  });
});

describe('DeliverPage', () => {
  it('deliver_requiresAtLeastOnePhoto', async () => {
    const deliver = ok(undefined);
    setup({ deliver });
    const page = TestBed.createComponent(DeliverPage).componentInstance;
    page.loadId = 'L1';
    await page.submit();
    expect(deliver).not.toHaveBeenCalled();
    expect(page.error()).toBeTruthy();
  });

  it('firstPhoto_setsCapturedAtAndGps_thenSendsOnline', async () => {
    const deliver = ok(undefined);
    setup({ deliver });
    const page = TestBed.createComponent(DeliverPage).componentInstance;
    page.loadId = 'L1';
    await page.addPhoto('camera');
    const capturedAt = page.capturedAt();
    expect(capturedAt).toBeTruthy();
    expect(page.position()).toEqual({ lat: 14.27, lng: 39.46 });
    await page.addPhoto('camera');
    expect(page.capturedAt()).toBe(capturedAt); // set once, at the first photo
    await page.submit();
    const form = deliver.mock.calls[0][1] as FormData;
    expect(form.get('capturedAt')).toBe(capturedAt);
    expect(form.getAll('photos').length).toBe(2);
    expect(page.queued()).toBe(false);
  });

  it('offlineSubmit_queuesAndSaysSo', async () => {
    const { outbox } = setup({ deliver: fail(0, 'offline') });
    const page = TestBed.createComponent(DeliverPage).componentInstance;
    page.loadId = 'L1';
    await page.addPhoto('camera');
    await page.submit();
    expect(page.queued()).toBe(true);
    expect(outbox.pending().length).toBe(1);
  });
});

describe('DeliverPage when the phone cannot save', () => {
  it('offlineAndSaveFails_showsError', async () => {
    const { outbox } = setup({ deliver: fail(0, 'offline') });
    outbox.files = { ...memoryFiles(), writeFile: vi.fn().mockRejectedValue(new Error('Storage full')) } as never;
    const fixture = TestBed.createComponent(DeliverPage);
    const page = fixture.componentInstance;
    page.loadId = 'L1';
    await page.addPhoto('camera');
    await page.submit();
    fixture.detectChanges();
    expect(page.queued()).toBe(false);
    expect(page.error()).toContain('Storage full');
  });
});

describe('JobPage', () => {
  it('job_showsContactsAfterAward', async () => {
    setup({ load: ok(load('AwardedPaid')), contacts: ok(contacts), delivery: ok([]) });
    const fixture = TestBed.createComponent(JobPage);
    fixture.componentInstance.id = 'L1';
    await fixture.componentInstance.refresh();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('+251911000009');
    expect(fixture.nativeElement.textContent).toContain('I picked up the load');
  });

  it('job_pickupUsesGpsOrMapPick', async () => {
    const pickup = ok(undefined);
    setup({ load: ok(load('AwardedPaid')), contacts: ok(contacts), delivery: ok([]), pickup }, null);
    const page = TestBed.createComponent(JobPage).componentInstance;
    page.id = 'L1';
    await page.refresh();
    await page.pickUp();
    expect(pickup).not.toHaveBeenCalled();
    expect(page.needsMapPick()).toBe(true);
    await page.pickUpAt({ lat: 13.78, lng: 39.6 });
    expect(pickup).toHaveBeenCalledWith('L1', 13.78, 39.6);
  });
});
