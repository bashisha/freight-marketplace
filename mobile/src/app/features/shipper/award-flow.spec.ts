import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Preferences } from '@capacitor/preferences';

import { ApiMock, fail, ok } from '../../../testing/api-mock';
import { testI18n } from '../../../testing/test-i18n';
import { BidView, DeliveryCheckpoint, LoadView } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { PhotoService } from '../../core/device/photo.service';
import { PaymentReturnService } from '../../core/payments/payment-return.service';
import { DisputePage } from '../../shared/dispute/dispute.page';
import { BidsPage } from './bids.page';
import { LoadDetailPage } from './load-detail.page';

const bid = (id: string, amount: number, completed = 0): BidView => ({
  bidId: id, amount, note: 'Can load tomorrow', status: 'Active', createdAt: '2026-12-01T09:00:00Z',
  truck: { type: 'flatbed', capacityTonnes: 8, plate: '3-AB123' },
  driver: { userId: 'd1', displayName: 'Haile', verified: true, completedLoads: completed },
  carrier: { id: 'c1', name: 'Haile Transport', completedLoads: completed + 2 },
});
const load = (status: LoadView['status']) => ({
  id: 'L1', status, pickupLandmark: 'Mekelle', dropoffLandmark: 'Adigrat', distanceKm: 87, pickupLat: 13.5, pickupLng: 39.47,
  dropoffLat: 14.27, dropoffLng: 39.46, weightTonnes: 6, cargoTypeCode: 'grain', requiredTruckTypeCode: 'flatbed', targetPrice: null,
  bidDeadline: '2026-12-02T08:00:00Z', pickupWindowStart: '2026-12-03T08:00:00Z', pickupWindowEnd: '2026-12-03T14:00:00Z',
}) as LoadView;

function setup(api: ApiMock) {
  localStorage.clear();
  TestBed.configureTestingModule({ providers: [provideRouter([]), testI18n(), { provide: ApiService, useValue: api }] });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const payments = TestBed.inject(PaymentReturnService);
  const browser = { open: vi.fn().mockResolvedValue(undefined), close: vi.fn().mockResolvedValue(undefined) };
  payments.browser = browser as never;
  return { navigate, payments, browser };
}

async function render<T>(type: new (...args: never[]) => T, init: (c: T) => Promise<void>) {
  const fixture = TestBed.createComponent(type as never) as import('@angular/core/testing').ComponentFixture<T>;
  fixture.detectChanges();
  await init(fixture.componentInstance);
  fixture.detectChanges();
  return fixture;
}

describe('BidsPage', () => {
  it('bids_sortedByPriceByDefault_andShowTrustSignals', async () => {
    const bidsForLoad = ok([bid('b1', 19000, 4), bid('b2', 21000)]);
    setup({ bidsForLoad });
    const fixture = await render(BidsPage, async (p) => { p.loadId = 'L1'; await p.refresh(); });
    expect(bidsForLoad).toHaveBeenCalledWith('L1', 'price');
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('19,000');
    expect(text).toContain('Haile Transport');
    expect(text).toContain('Verified');
    expect(text).toContain('4 loads completed');
    expect(text).toContain('3-AB123');
  });

  it('sortByCompleted_reloads', async () => {
    const bidsForLoad = ok([]);
    setup({ bidsForLoad });
    const page = TestBed.createComponent(BidsPage).componentInstance;
    page.loadId = 'L1';
    await page.setSort('completed');
    expect(bidsForLoad).toHaveBeenLastCalledWith('L1', 'completed');
  });

  it('award_savesPendingAndOpensBrowser', async () => {
    const award = ok({ checkoutUrl: 'https://checkout.chapa.co/x', txRef: 'load-L1-1' });
    const { browser } = setup({ award, bidsForLoad: ok([bid('b1', 19000)]) });
    const page = TestBed.createComponent(BidsPage).componentInstance;
    page.loadId = 'L1';
    await page.award(bid('b1', 19000), true);
    expect(award).toHaveBeenCalledWith('L1', 'b1');
    expect(browser.open).toHaveBeenCalledWith({ url: 'https://checkout.chapa.co/x' });
    expect(JSON.parse((await Preferences.get({ key: 'payment.pending' })).value!)).toEqual({ loadId: 'L1', txRef: 'load-L1-1', checkoutUrl: 'https://checkout.chapa.co/x' });
  });

  it('award_notEligible_showsMessage', async () => {
    setup({ award: fail(409, 'not_eligible', "This carrier can't be awarded right now."), bidsForLoad: ok([]) });
    const fixture = await render(BidsPage, async (p) => { p.loadId = 'L1'; await p.award(bid('b1', 19000), true); });
    expect(fixture.nativeElement.textContent).toContain("This carrier can't be awarded right now.");
  });
});

describe('PaymentReturnService', () => {
  async function withPending() {
    await Preferences.set({ key: 'payment.pending', value: JSON.stringify({ loadId: 'L1', txRef: 't1', checkoutUrl: 'https://c/x' }) });
  }

  it('paymentReturn_verifiesAndShowsPaid', async () => {
    const verifyPayment = ok({ status: 'AwardedPaid' });
    const { payments, browser } = setup({ verifyPayment });
    await withPending();
    expect(await payments.handleReturn()).toBe('AwardedPaid');
    expect(verifyPayment).toHaveBeenCalledWith('L1');
    expect((await Preferences.get({ key: 'payment.pending' })).value).toBeNull();
    expect(browser.close).toHaveBeenCalled();
    expect(payments.lastResult()).toEqual({ loadId: 'L1', status: 'AwardedPaid' });
  });

  it('paymentReturn_stillPending_keepsPending', async () => {
    const { payments } = setup({ verifyPayment: ok({ status: 'AwardedPaymentPending' }) });
    await withPending();
    expect(await payments.handleReturn()).toBe('AwardedPaymentPending');
    expect((await Preferences.get({ key: 'payment.pending' })).value).not.toBeNull();
  });

  it('reopenWithPendingPayment_verifiesOnStart', async () => {
    const verifyPayment = ok({ status: 'AwardedPaid' });
    const { payments } = setup({ verifyPayment });
    await withPending();
    await payments.init();
    expect(verifyPayment).toHaveBeenCalledWith('L1');
  });

  it('noPending_doesNothing', async () => {
    const verifyPayment = ok({ status: 'AwardedPaid' });
    const { payments } = setup({ verifyPayment });
    expect(await payments.handleReturn()).toBeNull();
    expect(verifyPayment).not.toHaveBeenCalled();
  });

  it('offlineOnReturn_keepsPending_noThrow', async () => {
    const { payments } = setup({ verifyPayment: fail(0, 'offline') });
    await withPending();
    expect(await payments.handleReturn()).toBeNull();
    expect((await Preferences.get({ key: 'payment.pending' })).value).not.toBeNull();
  });
});

describe('LoadDetailPage after award', () => {
  const proof: DeliveryCheckpoint[] = [
    { kind: 'Pickup', lat: 13.5, lng: 39.47, capturedAt: '2026-12-03T09:00:00Z', receivedAt: '2026-12-03T09:00:01Z', photoUrls: [] },
    { kind: 'Delivery', lat: 14.27, lng: 39.46, capturedAt: '2026-12-03T15:00:00Z', receivedAt: '2026-12-03T15:00:05Z', photoUrls: ['https://files/p1.jpg'] },
  ];
  const contacts = { shipper: [{ name: 'Me', phone: '+251911000001' }], carrier: { name: 'Haile Transport', owner: { name: 'Haile', phone: '+251911000002' }, driver: { name: 'Haile', phone: '+251911000002' } } };

  it('paid_showsCarrierContacts', async () => {
    setup({ load: ok(load('AwardedPaid')), contacts: ok(contacts) });
    const fixture = await render(LoadDetailPage, async (p) => { p.id = 'L1'; await p.refresh(); });
    expect(fixture.nativeElement.textContent).toContain('+251911000002');
  });

  it('paymentPending_checkPayment_callsVerify', async () => {
    const verifyPayment = ok({ status: 'AwardedPaid' });
    setup({ load: ok(load('AwardedPaymentPending')), verifyPayment, contacts: ok(contacts) });
    const page = TestBed.createComponent(LoadDetailPage).componentInstance;
    page.id = 'L1';
    await Preferences.set({ key: 'payment.pending', value: JSON.stringify({ loadId: 'L1', txRef: 't1', checkoutUrl: 'https://c/x' }) });
    await page.refresh();
    await page.checkPayment();
    expect(verifyPayment).toHaveBeenCalledWith('L1');
  });

  it('delivered_showsProofAndConfirm', async () => {
    setup({ load: ok(load('Delivered')), delivery: ok(proof), contacts: ok(contacts) });
    const fixture = await render(LoadDetailPage, async (p) => { p.id = 'L1'; await p.refresh(); });
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('img[src="https://files/p1.jpg"]')).not.toBeNull();
    expect(el.textContent).toContain('Confirm delivery');
    expect(fixture.componentInstance.releaseAt()?.toISOString()).toBe('2026-12-05T15:00:05.000Z');
  });

  it('confirm_callsApiAndShowsCompleted', async () => {
    const confirmDelivery = ok(undefined);
    const loadFn = vi.fn().mockReturnValueOnce(ok(load('Delivered'))()).mockReturnValue(ok(load('Completed'))());
    setup({ load: loadFn, delivery: ok(proof), contacts: ok(contacts), confirmDelivery });
    const page = TestBed.createComponent(LoadDetailPage).componentInstance;
    page.id = 'L1';
    await page.refresh();
    await page.confirmDelivery(true);
    expect(confirmDelivery).toHaveBeenCalledWith('L1');
    expect(page.load()?.status).toBe('Completed');
  });
});

describe('DisputePage', () => {
  it('dispute_requiresDescription_andSubmitsPhotos', async () => {
    const openDispute = ok({ id: 'D1' });
    const { navigate } = setup({ openDispute });
    const page = TestBed.createComponent(DisputePage).componentInstance;
    page.loadId = 'L1';
    page.reason.set('damaged');
    await page.submit();
    expect(openDispute).not.toHaveBeenCalled();
    expect(page.error()).toBeTruthy();

    page.description.set('Two bags torn');
    page.photos.set([new Blob(['x'], { type: 'image/jpeg' })]);
    await page.submit();
    const form = openDispute.mock.calls[0][1] as FormData;
    expect(openDispute.mock.calls[0][0]).toBe('L1');
    expect(form.get('reason')).toBe('damaged');
    expect(form.get('description')).toBe('Two bags torn');
    expect(form.getAll('photos').length).toBe(1);
    expect(navigate).toHaveBeenCalled();
  });

  it('dispute_photoLimitIsFive', async () => {
    setup({});
    const page = TestBed.createComponent(DisputePage).componentInstance;
    const photos = TestBed.inject(PhotoService);
    photos.camera = { getPhoto: vi.fn().mockResolvedValue({ dataUrl: 'data:image/jpeg;base64,AAAA' }) } as never;
    for (let i = 0; i < 7; i++) await page.addPhoto('gallery');
    expect(page.photos().length).toBe(5);
  });
});
