import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../../environments/environment';
import { QueueDocument, QueuePayoutAccount, VerificationQueue } from '../../core/api.types';
import { button, choose, click, key, overlay, settle, type } from '../../../testing/dom';
import { setupCore } from '../../../testing/setup-core';
import { FileFetcher } from './file-viewer.component';
import { queueRoutes } from './queue.routes';

const api = environment.apiBaseUrl;

const doc = (id: string, createdAt: string, type = 'NationalId'): QueueDocument => ({
  id, type, ownerUserId: `owner-${id}`, ownerPhone: '+251911000001', ownerName: `Owner ${id}`,
  carrierName: 'Haile Transport', truckPlate: null, expiresOn: null, createdAt,
});
const account: QueuePayoutAccount = {
  id: 'p1', carrierName: 'Haile Transport PLC', ownerName: 'Haile Gebru', ownerPhone: '+251911000001',
  kind: 'Bank', bankCode: '656', accountNumber: '1000123456789', accountName: 'Haile Gebrehiwot', createdAt: '2026-11-26T08:00:00Z',
};
const queue = (documents: QueueDocument[], payoutAccounts: QueuePayoutAccount[] = []): VerificationQueue =>
  ({ documents, payoutAccounts, documentsTotal: documents.length, payoutAccountsTotal: payoutAccounts.length });

const twoDocs = queue([doc('d1', '2026-11-26T07:00:00Z'), doc('d2', '2026-11-26T09:00:00Z', 'DriverLicense')], [account]);

function setup(fileType = 'image/jpeg') {
  const core = setupCore([...queueRoutes, { path: 'elsewhere', children: [] }]);
  core.session.setTokens('A1', 'R1');
  core.session.me.set({ id: 's1', email: 's@example.test', name: 'Selam', role: 'Support' });
  const fetcher = TestBed.inject(FileFetcher);
  fetcher.fetchBlob = vi.fn(async () => new Blob(['x'], { type: fileType }));
  URL.createObjectURL = vi.fn(() => 'blob:preview-1');
  URL.revokeObjectURL = vi.fn();
  return core;
}

function flushQueue(http: HttpTestingController, body: VerificationQueue = twoDocs) {
  http.match((r) => r.url.startsWith(`${api}/admin/verification/queue`)).forEach((r) => r.flush(body));
}

/** The review page also loads the file link and the owner's other documents. */
function flushReview(http: HttpTestingController, docId = 'd1') {
  flushQueue(http);
  http.match(`${api}/admin/documents/${docId}/file`).forEach((r) => r.flush({ url: 'https://files.test/doc' }));
  http.match((r) => r.url.startsWith(`${api}/admin/users/`)).forEach((r) =>
    r.flush({ id: 'o', phone: '+251911000001', email: null, name: 'Owner', isSuspended: false, accessBlocked: false, createdAt: '', carrierId: null,
              carrierName: null, isOwner: true, isDriver: true, canBid: true, postedLoads: [],
              documents: [{ id: 'old', type: 'DriverLicense', status: 'Approved', expiresOn: '2027-01-01', truckId: null, createdAt: '' }] }));
}

/** The page asks in steps (queue, then the file and the owner), so answer a few rounds. */
async function answerReview(http: HttpTestingController, h: RouterTestingHarness, docId?: string) {
  for (let i = 0; i < 3; i++) {
    await settle(h);
    flushReview(http, docId);
  }
  await settle(h);
}

async function openReview(path = '/queue/documents/d1', fileType = 'image/jpeg') {
  const core = setup(fileType);
  const h = await RouterTestingHarness.create(path);
  await answerReview(core.http, h, path.split('/').pop());
  return { ...core, h, root: h.routeNativeElement! };
}

describe('Verification queue', () => {
  afterEach(() => vi.useRealTimers());

  it('queue_oldestFirst_filterByType', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/queue');
    flushQueue(http);
    await settle(h);
    const rows = [...h.routeNativeElement!.querySelectorAll('tr.row')].map((r) => r.textContent!);
    expect(rows[0]).toContain('Owner d1');
    expect(rows[1]).toContain('Owner d2');
    expect(h.routeNativeElement!.textContent).toContain('Payout accounts (1)');

    choose(h.routeNativeElement!, 'type', 'DriverLicense');
    await settle(h);
    const filtered = http.expectOne(`${api}/admin/verification/queue?type=DriverLicense`);
    filtered.flush(queue([doc('d2', '2026-11-26T09:00:00Z', 'DriverLicense')]));
    await settle(h);
    expect(h.routeNativeElement!.querySelectorAll('tr.row').length).toBe(1);
  });

  it('approve_removesItemImmediately_andOpensNext', async () => {
    const { http, h, root } = await openReview();
    expect(root.textContent).toContain('Owner d1');
    expect(root.textContent).toContain('DriverLicense'); // the person's other documents
    click(root, 'Approve');
    http.expectOne(`${api}/admin/documents/d1/approve`).flush(null, { status: 204, statusText: 'No Content' });
    await settle(h);
    expect(TestBed.inject(Router).url).toBe('/queue/documents/d2');
    await answerReview(http, h, 'd2');
    expect(h.routeNativeElement!.textContent).toContain('Owner d2');

    await h.navigateByUrl('/queue');
    flushQueue(http); // the server's list still has d1 (stale): it stays hidden
    await settle(h);
    expect(h.routeNativeElement!.textContent).not.toContain('Owner d1');
  });

  it('secondReviewer_seesAlreadyHandledByName', async () => {
    const { http, h, root } = await openReview();
    click(root, 'Approve');
    http.expectOne(`${api}/admin/documents/d1/approve`).flush(
      { code: 'already_handled', title: 'Already handled by Abebe.', details: { handledBy: 'Abebe', handledAt: '2026-11-26T11:05:00Z' } },
      { status: 409, statusText: 'Conflict' });
    await settle(h);
    expect(root.textContent).toContain('Already handled by Abebe at 26 Nov 2026, 14:05 EAT.');
    expect(button(root, 'Approve')!.disabled).toBe(true);
    expect(button(root, 'Next')).toBeTruthy();
  });

  it('pdfDocument_rendersInFrame', async () => {
    const { root } = await openReview('/queue/documents/d1', 'application/pdf');
    expect(root.querySelector('iframe.file')).toBeTruthy();
    expect(root.querySelector('img.file')).toBeNull();
  });

  it('image_zoomAndRotate', async () => {
    const { h, root } = await openReview();
    const img = () => root.querySelector<HTMLImageElement>('img.file')!;
    expect(img().src).toBe('blob:preview-1');
    click(root, 'Zoom in');
    click(root, 'Rotate');
    h.detectChanges();
    expect(img().style.transform).toBe('scale(1.25) rotate(90deg)');
  });

  it('polling_doesNotCloseOpenDialog', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    const { http, h, root } = await openReview();
    click(root, 'Reject');
    await settle(h);
    type(overlay(), 'reasonText', 'The photo is cut off at the bottom');
    vi.advanceTimersByTime(environment.pollMs);
    flushReview(http);
    await settle(h);
    const text = overlay().querySelector<HTMLTextAreaElement>('[name="reasonText"]');
    expect(text?.value).toBe('The photo is cut off at the bottom');

    click(overlay(), 'Reject document');
    await settle(h);
    const reject = http.expectOne(`${api}/admin/documents/d1/reject`);
    expect(reject.request.body).toEqual({ reason: 'The photo is cut off at the bottom' });
  });

  it('keyboard_A_R_J_K', async () => {
    const { http, h } = await openReview();
    key('j');
    await settle(h);
    expect(TestBed.inject(Router).url).toBe('/queue/documents/d2');
    await answerReview(http, h, 'd2');
    key('k');
    await settle(h);
    expect(TestBed.inject(Router).url).toBe('/queue/documents/d1');
    await answerReview(http, h, 'd1');
    key('r');
    await settle(h);
    expect(overlay().textContent).toContain('Reject document');
    click(overlay(), 'Cancel');
    await settle(h);
    key('a');
    http.expectOne(`${api}/admin/documents/d1/approve`);
  });

  it('payoutAccount_showsHolderNextToVerifiedName', async () => {
    const { http, h, root } = await openReview('/queue/payout-accounts/p1');
    const compare = root.querySelector('.compare')!.textContent!;
    expect(compare).toContain('Haile Gebrehiwot'); // name on the account
    expect(compare).toContain('Haile Gebru'); // verified owner
    expect(compare).toContain('Haile Transport PLC'); // business
    expect(root.textContent).toContain('1000123456789');
    click(root, 'Approve');
    http.expectOne(`${api}/admin/payout-accounts/p1/approve`);
    void h;
  });

  it('blobUrlsRevokedOnLeave', async () => {
    const { h } = await openReview();
    await h.navigateByUrl('/elsewhere');
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:preview-1');
  });
});
