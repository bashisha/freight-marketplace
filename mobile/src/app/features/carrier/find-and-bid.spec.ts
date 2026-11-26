import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Preferences } from '@capacitor/preferences';

import { ApiMock, fail, ok } from '../../../testing/api-mock';
import { testI18n } from '../../../testing/test-i18n';
import { CarrierView, LoadView, NearbyItem } from '../../core/api/api.types';
import { ApiService } from '../../core/api/api.service';
import { SessionService } from '../../core/auth/session.service';
import { LocationService } from '../../core/device/location.service';
import { FindLoadsPage } from './find-loads.page';
import { LoadForCarrierPage } from './load-for-carrier.page';
import { MyBidsPage } from './my-bids.page';

const me = 'u1';
const carrier: CarrierView = {
  id: 'c1', name: 'Haile Transport', isCompany: false,
  members: [{ userId: me, phone: '+251911000001', displayName: 'Haile', isOwner: true, isDriver: true, canBid: true }],
  trucks: [{ id: 't1', plateNumber: '3-AB123', truckTypeCode: 'flatbed', capacityTonnes: 8 }],
};
const item = (id: string, targetPrice: number | null = null): NearbyItem => ({
  loadId: id, distanceToPickupKm: 34, pickupLandmark: 'Wukro market', dropoffLandmark: 'Adigrat', distanceKm: 60, cargo: 'grain',
  cargoOther: null, weightTonnes: 6, requiredTruckType: 'flatbed', pickupWindowStart: '2026-12-03T08:00:00Z',
  pickupWindowEnd: '2026-12-03T14:00:00Z', targetPrice, bidDeadline: '2026-12-02T08:00:00Z', pickupLat: 13.78, pickupLng: 39.6,
  myBidAmount: null,
});
const load = { id: 'L1', status: 'Open', pickupLandmark: 'Wukro market', dropoffLandmark: 'Adigrat', requiredTruckTypeCode: 'flatbed',
  weightTonnes: 6, cargoTypeCode: 'grain', targetPrice: null, bidDeadline: '2026-12-02T08:00:00Z', pickupWindowStart: '2026-12-03T08:00:00Z',
  pickupWindowEnd: '2026-12-03T14:00:00Z', distanceKm: 60, pickupLat: 13.78, pickupLng: 39.6, dropoffLat: 14.27, dropoffLng: 39.46 } as LoadView;

async function setup(api: ApiMock, gps: { lat: number; lng: number } | null = { lat: 13.5, lng: 39.47 }) {
  localStorage.clear();
  TestBed.configureTestingModule({ providers: [provideRouter([]), testI18n(), { provide: ApiService, useValue: { myCarrier: ok(carrier), myLoads: ok([]), myInvitations: ok([]), ...api } }] });
  await TestBed.inject(SessionService).setTokens({ accessToken: 'a', refreshToken: 'r', userId: me, isNewUser: false });
  TestBed.inject(LocationService).current = vi.fn().mockResolvedValue(gps);
  vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
}

async function render<T>(type: new (...args: never[]) => T, init: (c: T) => Promise<void>) {
  const fixture = TestBed.createComponent(type as never) as import('@angular/core/testing').ComponentFixture<T>;
  await init(fixture.componentInstance);
  fixture.detectChanges();
  return fixture;
}

describe('FindLoadsPage', () => {
  it('gpsDenied_offersMapPick_andSearchUsesPickedPoint', async () => {
    const nearby = ok({ items: [item('L1')], lastUpdated: '2026-12-01T08:00:00Z' });
    await setup({ nearby }, null);
    const page = TestBed.createComponent(FindLoadsPage).componentInstance;
    await page.search();
    expect(nearby).not.toHaveBeenCalled();
    expect(page.needsMapPick()).toBe(true);
    await page.pickPoint({ lat: 14.12, lng: 38.72 });
    expect(nearby).toHaveBeenCalledWith(expect.objectContaining({ lat: 14.12, lng: 38.72 }));
    expect(page.items().length).toBe(1);
  });

  it('truckFilter_withGps_postsLocationThenSearches', async () => {
    const shareLocation = ok(undefined);
    const nearby = ok({ items: [], lastUpdated: '2026-12-01T08:00:00Z' });
    await setup({ nearby, shareLocation });
    const page = TestBed.createComponent(FindLoadsPage).componentInstance;
    page.truckId.set('t1');
    await page.search();
    expect(shareLocation).toHaveBeenCalledWith(13.5, 39.47, 't1');
    expect(nearby).toHaveBeenCalledWith(expect.objectContaining({ lat: 13.5, lng: 39.47, truckId: 't1' }));
    expect(shareLocation.mock.invocationCallOrder[0]).toBeLessThan(nearby.mock.invocationCallOrder[0]);
  });

  it('truckOrigin_searchesFromTrucksLastLocation', async () => {
    const nearby = ok({ items: [], lastUpdated: '2026-12-01T08:00:00Z' });
    await setup({ nearby });
    const page = TestBed.createComponent(FindLoadsPage).componentInstance;
    page.origin.set('truck');
    page.truckId.set('t1');
    await page.search();
    const q = nearby.mock.calls[0][0];
    expect(q.truckId).toBe('t1');
    expect(q.lat).toBeUndefined();
  });

  it('offline_showsCachedListWithTimestamp', async () => {
    await setup({ nearby: fail(0, 'offline', 'No connection.') });
    await Preferences.set({ key: 'cache.nearby.last', value: JSON.stringify({ value: { items: [item('L9')], lastUpdated: '2026-12-01T07:30:00Z' }, savedAt: '2026-12-01T07:30:00Z' }) });
    const fixture = await render(FindLoadsPage, (p) => p.search());
    expect(fixture.componentInstance.items().map((i) => i.loadId)).toEqual(['L9']);
    expect(fixture.componentInstance.offline()).toBe(true);
    expect(fixture.nativeElement.textContent).toContain("You're offline");
  });

  it('card_showsOpenToOffers_whenNoTargetPrice', async () => {
    await setup({ nearby: ok({ items: [item('L1'), item('L2', 18000)], lastUpdated: '2026-12-01T08:00:00Z' }) });
    const fixture = await render(FindLoadsPage, (p) => p.search());
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Open to offers');
    expect(text).toContain('ETB 18,000');
    expect(text).toContain('34 km');
  });
});

describe('LoadForCarrierPage (bid sheet)', () => {
  it('bidSheet_showsTakeHomeFromQuote', async () => {
    const bidQuote = ok({ bid: 20000, commission: 1600, collectionFee: 0, transferFee: 0, payout: 18400 });
    await setup({ load: ok(load), myBid: fail(404, 'not_found'), bidQuote });
    const fixture = await render(LoadForCarrierPage, async (p) => { p.id = 'L1'; await p.refresh(); await p.updateQuote(20000); });
    expect(bidQuote).toHaveBeenCalledWith('L1', 20000);
    expect(fixture.nativeElement.textContent).toContain('ETB 18,400');
  });

  it('bidSheet_ineligible_showsReasonsWithFixLinks', async () => {
    const placeBid = ok({ id: 'b1' });
    await setup({ load: ok(load), myBid: fail(404, 'not_found'), eligibility: ok({ ok: false, reasons: ['truck_insurance_missing_or_expired', 'capacity_insufficient'] }), placeBid });
    const fixture = await render(LoadForCarrierPage, async (p) => {
      p.id = 'L1'; await p.refresh(); p.amount.set(20000); p.truckId.set('t1'); p.driverId.set(me); await p.submit();
    });
    expect(placeBid).not.toHaveBeenCalled();
    const reasons = fixture.componentInstance.reasons();
    expect(reasons.map((r) => r.code)).toEqual(['truck_insurance_missing_or_expired', 'capacity_insufficient']);
    expect(reasons[0].link).toEqual(['/c/documents']);
    expect(reasons[1].link).toBeNull();
    expect(fixture.nativeElement.textContent).toContain("Upload this truck's insurance");
  });

  it('bidSheet_biddingClosed_showsMessage', async () => {
    await setup({ load: ok(load), myBid: fail(404, 'not_found'), eligibility: ok({ ok: true, reasons: [] }), placeBid: fail(409, 'bidding_closed', 'Bidding on this load has closed.') });
    const fixture = await render(LoadForCarrierPage, async (p) => {
      p.id = 'L1'; await p.refresh(); p.amount.set(20000); p.truckId.set('t1'); p.driverId.set(me); await p.submit();
    });
    expect(fixture.nativeElement.textContent).toContain('Bidding on this load has closed.');
  });

  it('bidSheet_success_placesBidAndShowsIt', async () => {
    const placeBid = ok({ id: 'b1' });
    const myBid = vi.fn().mockReturnValueOnce(fail(404, 'not_found')()).mockReturnValue(ok({ bidId: 'b1', amount: 20000, status: 'Active' })());
    await setup({ load: ok(load), myBid, eligibility: ok({ ok: true, reasons: [] }), placeBid });
    const page = TestBed.createComponent(LoadForCarrierPage).componentInstance;
    page.id = 'L1';
    await page.refresh();
    expect(page.truckId()).toBe('t1'); // the only matching truck is preselected
    expect(page.driverId()).toBe(me);
    page.amount.set(20000);
    page.note.set('Can load tomorrow');
    await page.submit();
    expect(placeBid).toHaveBeenCalledWith('L1', { amount: 20000, truckId: 't1', driverUserId: me, note: 'Can load tomorrow' });
    expect(page.myBid()?.amount).toBe(20000);
  });
});

describe('MyBidsPage', () => {
  it('myBids_segmentsByStatus', async () => {
    const carrierBids = ok([]);
    await setup({ carrierBids });
    const page = TestBed.createComponent(MyBidsPage).componentInstance;
    await page.load();
    expect(carrierBids).toHaveBeenLastCalledWith('active');
    await page.setSegment('won');
    expect(carrierBids).toHaveBeenLastCalledWith('won');
    expect(page.linkFor({ loadId: 'L1' } as never)).toEqual(['/c/job', 'L1']);
    await page.setSegment('closed');
    expect(page.linkFor({ loadId: 'L1' } as never)).toEqual(['/c/load', 'L1']);
  });
});
