// Regression tests for the findings of the final whole-branch review of the mobile app.
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Preferences } from '@capacitor/preferences';
import { firstValueFrom, of } from 'rxjs';

import { environment } from '../environments/environment';
import { ApiMock, fail, ok } from '../testing/api-mock';
import { testI18n } from '../testing/test-i18n';
import { AppComponent } from './app.component';
import { authInterceptor } from './core/api/auth.interceptor';
import { errorInterceptor } from './core/api/error.interceptor';
import { LoadView } from './core/api/api.types';
import { ApiService } from './core/api/api.service';
import { SessionService } from './core/auth/session.service';
import { RoleService } from './core/context/role.service';
import { LocationService } from './core/device/location.service';
import { PushService } from './core/device/push.service';
import { OutboxService } from './core/offline/outbox.service';
import { PaymentReturnService } from './core/payments/payment-return.service';
import { FindLoadsPage } from './features/carrier/find-loads.page';
import { JobPage } from './features/carrier/job.page';
import { LoadDetailPage } from './features/shipper/load-detail.page';

const api = environment.apiBaseUrl;
const tokens = { accessToken: 'a', refreshToken: 'r', userId: 'u1', isNewUser: false };
const load = (status: LoadView['status']) => ({
  id: 'L1', status, pickupLandmark: 'Mekelle', dropoffLandmark: 'Adigrat', pickupLat: 13.5, pickupLng: 39.47, dropoffLat: 14.27,
  dropoffLng: 39.46, weightTonnes: 6, cargoTypeCode: 'grain', requiredTruckTypeCode: 'flatbed', distanceKm: 87, targetPrice: null,
  pickupWindowStart: '2026-12-03T08:00:00Z', pickupWindowEnd: '2026-12-03T14:00:00Z', bidDeadline: '2026-12-02T08:00:00Z',
}) as LoadView;

function setupWithApi(apiMock: ApiMock) {
  localStorage.clear();
  TestBed.configureTestingModule({ providers: [provideRouter([]), testI18n(), { provide: ApiService, useValue: apiMock }] });
  vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
}

function memoryFiles() {
  const store = new Map<string, string>();
  return {
    writeFile: vi.fn(async (o: { path: string; data: string }) => { store.set(o.path, o.data); return { uri: o.path }; }),
    readFile: vi.fn(async (o: { path: string }) => ({ data: store.get(o.path)! })),
    deleteFile: vi.fn(async (o: { path: string }) => { store.delete(o.path); }),
    mkdir: vi.fn(async () => undefined),
  };
}

describe('review fix 1: load detail does not refresh in a loop', () => {
  it('staleVerifiedPayment_doesNotTriggerEndlessRefresh', async () => {
    const loadFn = vi.fn(() => of({ ...load('InTransit') })); // like the real API: a new object each time
    setupWithApi({ load: loadFn, contacts: ok(null), delivery: ok([]) });
    TestBed.inject(PaymentReturnService).lastResult.set({ loadId: 'L1', status: 'AwardedPaid' }); // from earlier this session
    const fixture = TestBed.createComponent(LoadDetailPage);
    fixture.componentInstance.id = 'L1';
    await fixture.componentInstance.refresh();
    for (let i = 0; i < 5; i++) {
      fixture.detectChanges();
      TestBed.flushEffects();
      await new Promise((r) => setTimeout(r));
    }
    expect(loadFn.mock.calls.length).toBeLessThanOrEqual(2);
  });
});

describe('review fix 2: a network failure during token refresh does not sign out', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let session: SessionService;

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor, errorInterceptor])), provideHttpClientTesting(), testI18n()],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    session = TestBed.inject(SessionService);
    await session.setTokens(tokens);
  });

  it('refreshNetworkError_keepsSession', async () => {
    const signOut = vi.spyOn(session, 'signOut');
    const call = firstValueFrom(http.get(`${api}/me`)).catch((e) => e);
    backend.expectOne(`${api}/me`).flush(null, { status: 401, statusText: 'Unauthorized' });
    await new Promise((r) => setTimeout(r));
    backend.expectOne(`${api}/auth/refresh`).error(new ProgressEvent('error'), { status: 0 });
    await call;
    expect(signOut).not.toHaveBeenCalled();
    expect(session.isSignedIn()).toBe(true);
  });

  it('refreshServerError_keepsSession_refreshRejected_signsOut', async () => {
    const signOut = vi.spyOn(session, 'signOut');
    expect(await Promise.all([session.refreshOnce(), Promise.resolve().then(() => backend.expectOne(`${api}/auth/refresh`).flush(null, { status: 503, statusText: 'x' }))]).then(([r]) => r)).toBe(false);
    expect(signOut).not.toHaveBeenCalled();
    const second = session.refreshOnce();
    backend.expectOne(`${api}/auth/refresh`).flush({ code: 'refresh_invalid' }, { status: 401, statusText: 'Unauthorized' });
    expect(await second).toBe(false);
    expect(signOut).toHaveBeenCalledWith('expired');
  });

  it('refreshStalls_timesOut', async () => {
    vi.useFakeTimers();
    try {
      const result = session.refreshOnce();
      backend.expectOne(`${api}/auth/refresh`);
      await vi.advanceTimersByTimeAsync(environment.requestTimeoutMs + 1);
      expect(await result).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });
});

describe('review fix 3 and 4: every sign-out cleans up; push re-registers for the next user', () => {
  it('expiredSession_clearsUserDataAndRoles', async () => {
    setupWithApi({});
    TestBed.createComponent(AppComponent);
    const roles = TestBed.inject(RoleService);
    await roles.setArea('carrier');
    roles.carrier.set({ id: 'c1', name: 'Old Carrier', isCompany: false, members: [], trucks: [] });
    await Preferences.set({ key: 'payment.pending', value: '{}' });
    await Preferences.set({ key: 'cache.nearby.last', value: '{}' });
    await TestBed.inject(SessionService).signOut('expired');
    await vi.waitFor(async () => expect((await Preferences.get({ key: 'payment.pending' })).value).toBeNull());
    expect((await Preferences.get({ key: 'cache.nearby.last' })).value).toBeNull();
    expect(roles.carrier()).toBeNull();
    expect(roles.area()).toBeNull();
  });

  it('pushAfterSignOut_registersAgain_listenersOnce', async () => {
    setupWithApi({ registerDevice: ok(undefined), unregisterDevice: ok(undefined) });
    const push = TestBed.inject(PushService);
    const listeners = new Map<string, (p: unknown) => void>();
    const plugin = {
      requestPermissions: vi.fn().mockResolvedValue({ receive: 'granted' }),
      register: vi.fn().mockResolvedValue(undefined),
      addListener: vi.fn(async (e: string, cb: (p: unknown) => void) => { listeners.set(e, cb); return { remove: async () => undefined }; }),
      removeAllListeners: vi.fn(),
    };
    push.plugin = plugin as never;
    push.isNative = () => true;
    await push.init();
    await push.unregister();
    await push.init();
    expect(plugin.register).toHaveBeenCalledTimes(2);
    expect(plugin.addListener.mock.calls.filter(([e]) => e === 'registration').length).toBe(1);
  });
});

describe('review fix 5: outbox items can always move forward', () => {
  const photo = () => new Blob([new Uint8Array([1, 2])], { type: 'image/jpeg' });

  async function outboxWith(apiMock: ApiMock, signedIn = true) {
    setupWithApi(apiMock);
    if (signedIn) await TestBed.inject(SessionService).setTokens(tokens);
    const outbox = TestBed.inject(OutboxService);
    outbox.files = memoryFiles() as never;
    await outbox.enqueueDelivery({ loadId: 'L1', lat: 1, lng: 2, capturedAt: '2026-12-03T15:00:00.000Z', photos: [photo()] });
    return outbox;
  }

  it('signedOut_doesNotFlush', async () => {
    const deliver = ok(undefined);
    const outbox = await outboxWith({ deliver }, false);
    await outbox.flush();
    expect(deliver).not.toHaveBeenCalled();
    expect(outbox.pending()[0].status).toBe('pending');
  });

  it('unauthorized_isRetried_notFailed', async () => {
    const outbox = await outboxWith({ deliver: fail(401, 'http_401') });
    await outbox.flush();
    expect(outbox.pending()[0].status).toBe('pending');
  });

  it('alreadyDelivered_countsAsSent', async () => {
    const outbox = await outboxWith({ deliver: fail(409, 'not_in_transit'), load: ok(load('Delivered')) });
    await outbox.flush();
    expect(outbox.pending()).toEqual([]);
  });

  it('notInTransitAndNotDelivered_isFailed', async () => {
    const outbox = await outboxWith({ deliver: fail(409, 'not_in_transit', 'Mark the load as picked up first.'), load: ok(load('AwardedPaid')) });
    await outbox.flush();
    expect(outbox.pending()[0].status).toBe('failed');
  });

  it('jobPage_failedItem_canRetryOrDiscard_andDeliverAgain', async () => {
    const outbox = await outboxWith({ deliver: fail(422, 'captured_at_invalid', 'Bad time'), load: ok(load('InTransit')), contacts: ok(null), delivery: ok([]) });
    await outbox.flush();
    const fixture = TestBed.createComponent(JobPage);
    fixture.componentInstance.id = 'L1';
    await fixture.componentInstance.refresh();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Deliver – take photos');
    expect(fixture.nativeElement.textContent).toContain('Discard');
    await fixture.componentInstance.discardQueued();
    expect(outbox.pending()).toEqual([]);
  });
});

describe('review fix 6: uploads get a longer timeout', () => {
  it('multipart_notCutAt20s_butAtUploadLimit', async () => {
    localStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([errorInterceptor])), provideHttpClientTesting(), testI18n()] });
    const http = TestBed.inject(HttpClient);
    const backend = TestBed.inject(HttpTestingController);
    vi.useFakeTimers();
    try {
      let error: unknown = null;
      http.post(`${api}/loads/L1/deliver`, new FormData()).subscribe({ error: (e) => (error = e) });
      const req = backend.expectOne(`${api}/loads/L1/deliver`);
      await vi.advanceTimersByTimeAsync(environment.requestTimeoutMs + 1000);
      expect(error).toBeNull();
      await vi.advanceTimersByTimeAsync(environment.uploadTimeoutMs);
      expect(error).not.toBeNull();
      expect(req.cancelled).toBe(true);
    } finally {
      vi.useRealTimers();
    }
  });
});

describe('review fix 7: Pay now works without the saved checkout', () => {
  it('payNow_noLocalPending_usesServerCheckoutUrl', async () => {
    const verifyPayment = ok({ status: 'AwardedPaymentPending', checkoutUrl: 'https://checkout.example/x' });
    setupWithApi({ verifyPayment });
    const payments = TestBed.inject(PaymentReturnService);
    const browser = { open: vi.fn().mockResolvedValue(undefined), close: vi.fn().mockResolvedValue(undefined) };
    payments.browser = browser as never;
    expect(await payments.reopenCheckout('L1')).toBe(true);
    expect(browser.open).toHaveBeenCalledWith({ url: 'https://checkout.example/x' });
  });
});

describe('review fix 10: offline with no GPS still shows the saved list', () => {
  it('noGps_showsCachedLoadsWhileWaitingForMapPick', async () => {
    setupWithApi({ nearby: ok({ items: [], lastUpdated: '' }), myCarrier: ok({ id: 'c1', name: 'C', isCompany: false, members: [], trucks: [] }) });
    await Preferences.set({ key: 'cache.nearby.last', value: JSON.stringify({ value: { items: [{ loadId: 'L9' }], lastUpdated: '2026-12-01T07:30:00Z' }, savedAt: '' }) });
    TestBed.inject(LocationService).current = vi.fn().mockResolvedValue(null);
    const page = TestBed.createComponent(FindLoadsPage).componentInstance;
    await page.search();
    expect(page.needsMapPick()).toBe(true);
    expect(page.items().map((i) => i.loadId)).toEqual(['L9']);
    expect(page.offline()).toBe(true);
  });
});
