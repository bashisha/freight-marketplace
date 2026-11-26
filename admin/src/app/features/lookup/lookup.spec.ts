import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../../environments/environment';
import { AdminLoadDetail, CarrierDetail, StaffRole, UserDetail } from '../../core/api.types';
import { button, click, overlay, settle, type } from '../../../testing/dom';
import { setupCore } from '../../../testing/setup-core';
import { lookupRoutes } from './lookup.routes';

const api = environment.apiBaseUrl;
const text = (el: ParentNode) => (el.textContent ?? '').replace(/\s+/g, ' ');

function setup(role: StaffRole = 'Admin') {
  const core = setupCore(lookupRoutes);
  core.session.setTokens('A1', 'R1');
  core.session.me.set({ id: 's1', email: 's@example.test', name: 'Selam', role });
  return core;
}

const loadDetail = (): AdminLoadDetail => ({
  load: {
    id: 'L1', status: 'AwardedPaid', pickupLandmark: 'Behind Mekelle bus station', dropoffLandmark: 'Adigrat market', pickupLat: 13.5, pickupLng: 39.47,
    dropoffLat: 14.28, dropoffLng: 39.46, weightTonnes: 6, distanceKm: 120, cargoTypeCode: 'grain', requiredTruckTypeCode: 'flatbed',
    pickupWindowStart: '2026-11-27T05:00:00Z', pickupWindowEnd: '2026-11-27T09:00:00Z', bidDeadline: '2026-11-26T15:00:00Z', targetPrice: 21000,
  },
  lockedRates: { lockedCommissionPercent: 8 },
  bids: [
    { id: 'b1', amount: 20000, status: 'Awarded', note: null, carrier: 'Haile Transport', truck: 'AA-3-12345', driverUserId: 'd', placedByUserId: 'd', createdAt: '2026-11-26T08:00:00Z' },
    { id: 'b2', amount: 22500, status: 'Lost', note: 'Can load today', carrier: 'Kidane Trucking', truck: 'TG-3-555', driverUserId: 'e', placedByUserId: 'e', createdAt: '2026-11-26T08:30:00Z' },
  ],
  payments: [{ txRef: 'load-L1-1', amount: 20000, status: 'Paid', providerRef: 'CH-99', createdAt: '2026-11-26T09:00:00Z' }],
  ledger: [{ type: 'Collection', amount: 20000, externalRef: 'load-L1-1', createdAt: '2026-11-26T09:00:00Z' }],
  payouts: [], refunds: [], disputes: [],
  checkpoints: [],
});

const user = (): UserDetail => ({
  id: 'U1', phone: '+251911000001', email: null, name: 'Haile Gebru', isSuspended: false, accessBlocked: false, createdAt: '2026-11-01T08:00:00Z',
  carrierId: 'C1', carrierName: 'Haile Transport', isOwner: true, isDriver: true, canBid: true, documents: [], postedLoads: [],
});

const carrier = (): CarrierDetail => ({
  id: 'C1', name: 'Haile Transport', isCompany: false, isSuspended: false, ownerUserId: 'U1', createdAt: '2026-11-01T08:00:00Z',
  members: [{ userId: 'U1', name: 'Haile Gebru', phone: '+251911000001', isOwner: true, isDriver: true, canBid: true, isSuspended: false, accessBlocked: false }],
  trucks: [{ id: 'T1', plateNumber: 'AA-3-12345', truckType: 'Flatbed', capacityTonnes: 8, isSuspended: false, lastLocationAt: null }],
  documents: [], payoutAccounts: [], recentBids: [], recentLoads: [],
});

describe('Look-ups', () => {
  it('loadSearch_byReference_opensDetail', async () => {
    const { http } = setup('Support');
    const h = await RouterTestingHarness.create('/loads');
    await settle(h);
    http.match((r) => r.url === `${api}/admin/loads`).forEach((r) => r.flush([], { headers: { 'X-Total-Count': '0' } }));
    type(h.routeNativeElement!, 'query', 'load-L1-1');
    click(h.routeNativeElement!, 'Search');
    await settle(h);
    const req = http.expectOne((r) => r.url === `${api}/admin/loads` && r.params.get('query') === 'load-L1-1');
    req.flush([{ id: 'L1', status: 'AwardedPaid', pickupLandmark: 'Mekelle', dropoffLandmark: 'Adigrat', weightTonnes: 6, bidDeadline: '', createdAt: '', bidCount: 2 }],
      { headers: { 'X-Total-Count': '1' } });
    await settle(h);
    expect(TestBed.inject(Router).url).toBe('/loads/L1'); // one match for a reference: open it
  });

  it('loadDetail_listsAllBidsAndMoney', async () => {
    const { http } = setup('Support');
    const h = await RouterTestingHarness.create('/loads/L1');
    await settle(h);
    http.expectOne(`${api}/admin/loads/L1`).flush(loadDetail());
    await settle(h);
    const t = text(h.routeNativeElement!);
    expect(h.routeNativeElement!.querySelectorAll('tr.bid').length).toBe(2);
    for (const s of ['Haile Transport', 'Kidane Trucking', 'ETB 20,000.00', 'ETB 22,500.00', 'Can load today', 'load-L1-1', 'Collection', '8%'])
      expect(t).toContain(s);
  });

  it('peopleSearch_findsByPlate', async () => {
    const { http } = setup('Support');
    const h = await RouterTestingHarness.create('/people');
    await settle(h);
    type(h.routeNativeElement!, 'query', 'AA-3-12345');
    click(h.routeNativeElement!, 'Search');
    await settle(h);
    http.expectOne((r) => r.url === `${api}/admin/users` && r.params.get('query') === 'AA-3-12345').flush([], { headers: { 'X-Total-Count': '0' } });
    http.expectOne((r) => r.url === `${api}/admin/carriers` && r.params.get('query') === 'AA-3-12345').flush(
      [{ id: 'C1', name: 'Haile Transport', isCompany: false, isSuspended: false, ownerName: 'Haile Gebru', ownerPhone: '+251911000001', truckCount: 1, createdAt: '' }],
      { headers: { 'X-Total-Count': '1' } });
    await settle(h);
    expect(text(h.routeNativeElement!)).toContain('Haile Transport');
    h.routeNativeElement!.querySelector<HTMLElement>('tr.carrier')!.click();
    await settle(h);
    expect(TestBed.inject(Router).url).toBe('/people/carriers/C1');
  });

  it('suspendPerson_showsActiveJobsBeforeConfirm', async () => {
    const { http } = setup('Admin');
    const h = await RouterTestingHarness.create('/people/users/U1');
    await settle(h);
    http.expectOne(`${api}/admin/users/U1`).flush(user());
    await settle(h);
    click(h.routeNativeElement!, 'Suspend…');
    await settle(h);
    http.expectOne(`${api}/admin/users/U1/active-jobs`).flush([
      { loadId: 'L1', status: 'InTransit', pickupLandmark: 'Mekelle', dropoffLandmark: 'Adigrat', role: 'driver' },
    ]);
    await settle(h);
    const dialog = text(overlay());
    expect(dialog).toContain('Mekelle → Adigrat');
    expect(dialog).toContain('can still finish');

    click(overlay(), 'Suspend');
    await settle(h);
    http.expectNone(`${api}/admin/users/U1/suspend`); // a reason is required
    type(overlay(), 'reason', 'Fake licence reported by the transport bureau');
    click(overlay(), 'Suspend');
    await settle(h);
    const req = http.expectOne(`${api}/admin/users/U1/suspend`);
    expect(req.request.body).toEqual({ reason: 'Fake licence reported by the transport bureau' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await settle(h);
    http.expectOne(`${api}/admin/users/U1`).flush({ ...user(), isSuspended: true });
    await settle(h);
    expect(text(h.routeNativeElement!)).toContain('Suspended');
  });

  it('lockOut_adminOnly_strongerWarning', async () => {
    const { http } = setup('Admin');
    const h = await RouterTestingHarness.create('/people/users/U1');
    await settle(h);
    http.expectOne(`${api}/admin/users/U1`).flush(user());
    await settle(h);
    click(h.routeNativeElement!, 'Lock out…');
    await settle(h);
    http.expectOne(`${api}/admin/users/U1/active-jobs`).flush([
      { loadId: 'L1', status: 'InTransit', pickupLandmark: 'Mekelle', dropoffLandmark: 'Adigrat', role: 'driver' },
    ]);
    await settle(h);
    const dialog = text(overlay());
    expect(dialog).toContain("can't sign in");
    expect(dialog).toContain('will need staff action');
    type(overlay(), 'reason', 'Stolen identity');
    click(overlay(), 'Lock out');
    await settle(h);
    http.expectOne(`${api}/admin/users/U1/lock-out`);
  });

  it('suspendCarrier_reportsWithdrawnBidCount', async () => {
    const { http } = setup('Admin');
    const h = await RouterTestingHarness.create('/people/carriers/C1');
    await settle(h);
    http.expectOne(`${api}/admin/carriers/C1`).flush(carrier());
    await settle(h);
    click(h.routeNativeElement!, 'Suspend carrier…');
    await settle(h);
    expect(text(overlay())).toContain('open bids are withdrawn');
    type(overlay(), 'reason', 'Repeated no-shows');
    click(overlay(), 'Suspend');
    await settle(h);
    http.expectOne(`${api}/admin/carriers/C1/suspend`).flush({ withdrawnBids: 3 });
    await settle(h);
    expect(text(document.body)).toContain('3 open bids withdrawn');
    http.expectOne(`${api}/admin/carriers/C1`).flush({ ...carrier(), isSuspended: true });

    await settle(h);
    click(h.routeNativeElement!, 'Suspend truck…');
    await settle(h);
    type(overlay(), 'reason', 'Brakes failed inspection');
    click(overlay(), 'Suspend');
    await settle(h);
    http.expectOne(`${api}/admin/trucks/T1/suspend`);
  });

  it('supportUser_seesNoSuspendButtons', async () => {
    const { http } = setup('Support');
    const h = await RouterTestingHarness.create('/people/users/U1');
    await settle(h);
    http.expectOne(`${api}/admin/users/U1`).flush(user());
    await settle(h);
    expect(button(h.routeNativeElement!, 'Suspend…')).toBeUndefined();
    expect(button(h.routeNativeElement!, 'Lock out…')).toBeUndefined();
    await h.navigateByUrl('/people/carriers/C1');
    await settle(h);
    http.expectOne(`${api}/admin/carriers/C1`).flush(carrier());
    await settle(h);
    expect(button(h.routeNativeElement!, 'Suspend carrier…')).toBeUndefined();
    expect(button(h.routeNativeElement!, 'Suspend truck…')).toBeUndefined();
  });
});
