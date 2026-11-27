import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../../environments/environment';
import { DisputeDetail, DisputeRow } from '../../core/api.types';
import { click, overlay, settle, type } from '../../../testing/dom';
import { setupCore } from '../../../testing/setup-core';
import { FileFetcher } from '../queue/file-viewer.component';
import { disputeRoutes } from './disputes.routes';

const api = environment.apiBaseUrl;

const row = (id: string, createdAt: string): DisputeRow => ({
  id, loadId: `load-${id}`, reason: 'damaged', description: 'Two sacks torn', openedByUserId: 'u', status: 'Open', outcome: null,
  statusBefore: 'Delivered', photos: 1, createdAt, resolvedAt: null,
});

const detail = (): DisputeDetail => ({
  dispute: {
    id: 'x1', reason: 'damaged', description: 'Two sacks torn at the corner', status: 'Open', outcome: null, statusBefore: 'Delivered',
    resolutionNote: null, createdAt: '2026-11-26T12:00:00Z', resolvedAt: null, photoCount: 2,
    openedBy: { id: 's', name: 'Tsega Shipper', phone: '+251911000009' },
  },
  load: {
    id: 'L1', status: 'Disputed', pickupLandmark: 'Behind Mekelle bus station', dropoffLandmark: 'Adigrat market', pickupLat: 13.4967,
    pickupLng: 39.4753, dropoffLat: 14.2770, dropoffLng: 39.4620, weightTonnes: 6, distanceKm: 120, cargoTypeCode: 'grain',
    requiredTruckTypeCode: 'flatbed', pickupWindowStart: '', pickupWindowEnd: '', bidDeadline: '', targetPrice: null,
  },
  timeline: [
    { at: '2026-11-25T06:00:00Z', event: 'Posted' }, { at: '2026-11-25T09:00:00Z', event: 'Paid' },
    { at: '2026-11-26T05:00:00Z', event: 'PickedUp' }, { at: '2026-11-26T10:00:00Z', event: 'Delivered' },
    { at: '2026-11-26T12:00:00Z', event: 'DisputeOpened' },
  ],
  checkpoints: [
    { kind: 'Pickup', lat: 13.4967, lng: 39.4753, capturedAt: '2026-11-26T05:00:00Z', photoCount: 0 },
    { kind: 'Delivery', lat: 14.2771, lng: 39.4625, capturedAt: '2026-11-26T10:00:00Z', photoCount: 1 },
  ],
  amounts: { held: 20000, releaseToCarrier: 18140, refundToShipper: 20000 },
  shipper: { id: 's', name: 'Tsega Shipper', phone: '+251911000009' },
  carrier: { id: 'c', name: 'Haile Transport', ownerName: 'Haile', ownerPhone: '+251911000001', driverName: 'Haile', driverPhone: '+251911000001' },
  dropoffDistanceKm: 0.06,
});

function setup() {
  const core = setupCore(disputeRoutes);
  core.session.setTokens('A1', 'R1');
  core.session.me.set({ id: 's1', email: 's@example.test', name: 'Selam', role: 'Support' });
  TestBed.inject(FileFetcher).fetchBlob = vi.fn(async () => new Blob(['x'], { type: 'image/jpeg' }));
  URL.createObjectURL = vi.fn(() => 'blob:evidence');
  URL.revokeObjectURL = vi.fn();
  return core;
}

async function openDetail() {
  const core = setup();
  const h = await RouterTestingHarness.create('/disputes/x1');
  await settle(h);
  core.http.expectOne(`${api}/admin/disputes/x1`).flush(detail());
  await settle(h);
  return { ...core, h, root: h.routeNativeElement! };
}

function text(el: ParentNode): string {
  return (el.textContent ?? '').replace(/\s+/g, ' ');
}

describe('Disputes', () => {
  it('openDisputes_oldestFirst', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/disputes');
    await settle(h);
    http.expectOne((r) => r.url === `${api}/admin/disputes` && r.params.get('status') === 'Open')
      .flush([row('a', '2026-11-25T08:00:00Z'), row('b', '2026-11-26T08:00:00Z')], { headers: { 'X-Total-Count': '2' } });
    await settle(h);
    const rows = [...h.routeNativeElement!.querySelectorAll('tr.row')].map((r) => r.textContent!);
    expect(rows.length).toBe(2);
    expect(rows[0]).toContain('25 Nov 2026');
    expect(text(h.routeNativeElement!)).toContain('2 open');
  });

  it('detail_showsTimelinePhotosAndAmounts', async () => {
    const { http, h, root } = await openDetail();
    const t = text(root);
    for (const s of ['Two sacks torn at the corner', 'Posted', 'Picked up', 'Delivered', 'Dispute opened',
      'ETB 20,000.00', 'ETB 18,140.00', 'Tsega Shipper', '+251911000009', 'Haile Transport', '+251911000001']) expect(t).toContain(s);

    click(root, 'Dispute photo 1');
    http.expectOne(`${api}/admin/disputes/x1/photos/0`).flush({ url: 'https://files.test/p0' });
    await settle(h);
    expect(root.querySelector<HTMLImageElement>('img.file')!.src).toBe('blob:evidence');

    click(root, 'Delivery photo 1');
    http.expectOne(`${api}/admin/loads/L1/checkpoints/Delivery/photos/0`).flush({ url: 'https://files.test/pod' });
  });

  it('map_showsPickupDeliveryAndDropoffDistance', async () => {
    const { root } = await openDetail();
    const legend = text(root.querySelector('.legend')!);
    expect(legend).toContain('Pickup point');
    expect(legend).toContain('Drop-off point');
    expect(legend).toContain('Delivery photo taken');
    expect(text(root)).toContain('Delivered 0.06 km from the drop-off point');
  });

  it('resolve_requiresNote_confirmRepeatsAmountAndRecipient', async () => {
    const { http, h, root } = await openDetail();
    click(root, 'Resolve…');
    await settle(h);
    (overlay().querySelector<HTMLInputElement>('input[value="FullRelease"]')!).click();
    click(overlay(), 'Continue');
    await settle(h);
    expect(text(overlay())).toContain('Write a note');
    http.expectNone(`${api}/admin/disputes/x1/resolve`);

    type(overlay(), 'note', 'Photos show the sacks were torn before loading.');
    click(overlay(), 'Continue');
    await settle(h);
    expect(text(overlay())).toContain('Release ETB 18,140.00 to Haile Transport?');
    click(overlay(), 'Confirm');
    await settle(h);
    const req = http.expectOne(`${api}/admin/disputes/x1/resolve`);
    expect(req.request.body).toEqual({ outcome: 'FullRelease', note: 'Photos show the sacks were torn before loading.' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await settle(h);
    http.expectOne(`${api}/admin/disputes/x1`); // reloads to show the outcome
  });

  it('refundConfirm_namesShipperAndFullAmount', async () => {
    const { h, root } = await openDetail();
    click(root, 'Resolve…');
    await settle(h);
    (overlay().querySelector<HTMLInputElement>('input[value="FullRefund"]')!).click();
    type(overlay(), 'note', 'Driver never arrived.');
    click(overlay(), 'Continue');
    await settle(h);
    expect(text(overlay())).toContain('Refund ETB 20,000.00 to Tsega Shipper?');
  });

  it('resolve_409_showsAlreadyHandled_andRefreshes', async () => {
    const { http, h, root } = await openDetail();
    click(root, 'Resolve…');
    await settle(h);
    (overlay().querySelector<HTMLInputElement>('input[value="FullRefund"]')!).click();
    type(overlay(), 'note', 'Driver never arrived.');
    click(overlay(), 'Continue');
    await settle(h);
    click(overlay(), 'Confirm');
    await settle(h);
    http.expectOne(`${api}/admin/disputes/x1/resolve`).flush(
      { code: 'already_handled', title: 'x', details: { handledBy: 'Abebe', handledAt: '2026-11-26T11:05:00Z' } },
      { status: 409, statusText: 'Conflict' });
    await settle(h);
    expect(text(root)).toContain('Already handled by Abebe at 26 Nov 2026, 14:05 EAT.');
    const resolved = { ...detail(), dispute: { ...detail().dispute, status: 'Resolved', outcome: 'FullRefund', resolutionNote: 'By Abebe' } };
    http.expectOne(`${api}/admin/disputes/x1`).flush(resolved);
    await settle(h);
    expect(text(root)).toContain('Resolved');
    expect([...root.querySelectorAll('button')].some((b) => b.textContent!.includes('Resolve…'))).toBe(false);
  });
});
