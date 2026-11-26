import { HttpTestingController } from '@angular/common/http/testing';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../../environments/environment';
import { button, choose, click, overlay, settle, type } from '../../../testing/dom';
import { setupCore } from '../../../testing/setup-core';
import { adminRoutes } from './admin.routes';

const api = environment.apiBaseUrl;
const text = (el: ParentNode) => (el.textContent ?? '').replace(/\s+/g, ' ');
const page = <T>(items: T[]) => ({ headers: { 'X-Total-Count': String(items.length) } });

function setup() {
  const core = setupCore(adminRoutes);
  core.session.setTokens('A1', 'R1');
  core.session.me.set({ id: 'me', email: 'me@example.test', name: 'Meron', role: 'Admin' });
  return core;
}

const failedPayout = { id: 'po1', loadId: 'L1', carrier: 'Haile Transport', amount: 18140, status: 'Failed', attempts: 3, lastError: 'Account closed',
  nextAttemptAt: null, sentAt: null, createdAt: '2026-11-26T08:00:00Z' };
const pendingRefund = { id: 'rf1', loadId: 'L2', amount: 20000, status: 'PendingManual', txRef: 'load-L2-1', lastError: 'Refunds unsupported', note: null,
  createdAt: '2026-11-26T08:00:00Z' };
const orphan = { id: 'or1', txRef: 'load-L3-1', amount: 15000, reason: 'orphaned', loadId: 'L3', createdAt: '2026-11-26T08:00:00Z' };

function flushMoney(http: HttpTestingController) {
  http.match((r) => r.url === `${api}/admin/payouts`).forEach((r) => r.flush(r.request.params.get('status') === 'Failed' ? [failedPayout] : [failedPayout], page([failedPayout])));
  http.match((r) => r.url === `${api}/admin/refunds`).forEach((r) => r.flush([pendingRefund], page([pendingRefund])));
  http.match(`${api}/admin/payments/orphaned`).forEach((r) => r.flush([orphan]));
  http.match(`${api}/admin/disputes/unfinished`).forEach((r) => r.flush([]));
}

describe('Admin screens', () => {
  it('failedPayout_retry_updatesRow', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/money');
    await settle(h);
    flushMoney(http);
    await settle(h);
    expect(text(h.routeNativeElement!)).toContain('Account closed');
    click(h.routeNativeElement!, 'Retry');
    await settle(h);
    http.expectOne(`${api}/admin/payouts/po1/retry`).flush(null, { status: 204, statusText: 'No Content' });
    await settle(h);
    const sent = { ...failedPayout, status: 'Sent', sentAt: '2026-11-26T12:00:00Z' };
    http.match((r) => r.url === `${api}/admin/payouts`).forEach((r) => r.flush(r.request.params.get('status') === 'Failed' ? [] : [sent], page([sent])));
    http.match((r) => r.url === `${api}/admin/refunds`).forEach((r) => r.flush([pendingRefund], page([pendingRefund])));
    http.match(`${api}/admin/payments/orphaned`).forEach((r) => r.flush([orphan]));
    http.match(`${api}/admin/disputes/unfinished`).forEach((r) => r.flush([]));
    await settle(h);
    expect(button(h.routeNativeElement!, 'Retry')).toBeUndefined();
  });

  it('refund_markDone_requiresNote', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/money');
    await settle(h);
    flushMoney(http);
    await settle(h);
    click(h.routeNativeElement!, 'Mark refunded…');
    await settle(h);
    click(overlay(), 'Save');
    await settle(h);
    http.expectNone(`${api}/admin/refunds/rf1/mark-done`);
    expect(text(overlay())).toContain('Say how');
    type(overlay(), 'note', 'telebirr transfer ref TB-778812');
    click(overlay(), 'Save');
    await settle(h);
    expect(http.expectOne(`${api}/admin/refunds/rf1/mark-done`).request.body).toEqual({ note: 'telebirr transfer ref TB-778812' });
  });

  it('orphaned_resolve_requiresNote', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/money');
    await settle(h);
    flushMoney(http);
    await settle(h);
    expect(text(h.routeNativeElement!)).toContain('load-L3-1');
    click(h.routeNativeElement!, 'Mark resolved…');
    await settle(h);
    type(overlay(), 'note', 'Refunded in the Chapa dashboard');
    click(overlay(), 'Save');
    await settle(h);
    http.expectOne(`${api}/admin/orphaned-payments/or1/resolve`);
  });

  it('audit_filterByPersonAndDates_rowsLinkToItem', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/audit');
    await settle(h);
    http.match(`${api}/admin/staff`).forEach((r) => r.flush([{ id: 'abebe', email: 'a@x', name: 'Abebe', role: 'Support', status: 'Active', lastSignInAt: null }]));
    http.match((r) => r.url === `${api}/admin/audit`).forEach((r) => r.flush([], page([])));
    await settle(h);
    choose(h.routeNativeElement!, 'actor', 'abebe');
    type(h.routeNativeElement!, 'from', '2026-11-20');
    type(h.routeNativeElement!, 'to', '2026-11-26');
    click(h.routeNativeElement!, 'Filter');
    await settle(h);
    const req = http.expectOne((r) => r.url === `${api}/admin/audit` && r.params.get('actor') === 'abebe');
    expect(req.request.params.get('from')).toBe('2026-11-19T21:00:00.000Z'); // start of 20 Nov in EAT
    expect(req.request.params.get('to')).toBe('2026-11-26T20:59:59.999Z'); // end of 26 Nov in EAT
    req.flush([
      { id: 'a1', actorUserId: 'abebe', actorName: 'Abebe', action: 'dispute.resolve', entityType: 'Dispute', entityId: 'x1', detailsJson: '{"outcome":"FullRefund"}', createdAt: '2026-11-26T11:05:00Z' },
      { id: 'a2', actorUserId: 'abebe', actorName: 'Abebe', action: 'document.approve', entityType: 'Document', entityId: 'd1', detailsJson: null, createdAt: '2026-11-26T10:00:00Z' },
      { id: 'a3', actorUserId: 'abebe', actorName: 'Abebe', action: 'carrier.suspend', entityType: 'Carrier', entityId: 'c1', detailsJson: null, createdAt: '2026-11-26T09:00:00Z' },
    ], page([1, 2, 3]));
    await settle(h);
    const links = [...h.routeNativeElement!.querySelectorAll<HTMLAnchorElement>('tr.audit a')].map((a) => a.getAttribute('href'));
    expect(links).toContain('/disputes/x1');
    expect(links).toContain('/people/carriers/c1');
    expect(text(h.routeNativeElement!)).toContain('26 Nov 2026, 14:05 EAT');
  });

  it('settings_saveShowsChangeSummary_thenConfirms', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/settings');
    await settle(h);
    const current = { id: 1, commissionPercent: 8, collectionFeePercent: 3.5, transferFeePercent: 0, transferFeeFlat: 10, defaultRadiusKm: 80, minRadiusKm: 10,
      maxRadiusKm: 200, autoReleaseHours: 48, paymentTimeoutMinutes: 30, awardGraceHours: 24, payoutAccountHoldHours: 72 };
    http.expectOne(`${api}/admin/settings`).flush(current);
    await settle(h);
    type(h.routeNativeElement!, 'commissionPercent', '9');
    type(h.routeNativeElement!, 'autoReleaseHours', '36');
    click(h.routeNativeElement!, 'Save…');
    await settle(h);
    const summary = text(overlay());
    expect(summary).toContain('Commission: 8 % → 9 %');
    expect(summary).toContain('Auto-release after delivery: 48 hours → 36 hours');
    expect(summary).not.toContain('Search radius');
    expect(summary).toContain('new awards only');
    click(overlay(), 'Confirm');
    await settle(h);
    const put = http.expectOne(`${api}/admin/settings`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ ...current, commissionPercent: 9, autoReleaseHours: 36 });
  });

  it('types_retireHidesFromActiveList', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/settings/types');
    await settle(h);
    http.expectOne(`${api}/admin/truck-types`).flush([
      { id: 't1', code: 'flatbed', name: 'Flatbed', isRetired: false }, { id: 't2', code: 'old_box', name: 'Old box', isRetired: false },
    ]);
    http.expectOne(`${api}/admin/cargo-types`).flush([{ id: 'c1', code: 'grain', name: 'Grain', isRetired: false }]);
    await settle(h);
    const retire = [...h.routeNativeElement!.querySelectorAll<HTMLButtonElement>('tr.truck-type button')].find((b) => b.closest('tr')!.textContent!.includes('Old box') && b.textContent!.trim() === 'Retire')!;
    retire.click();
    await settle(h);
    const req = http.expectOne(`${api}/admin/truck-types/t2`);
    expect(req.request.body).toEqual({ isRetired: true });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await settle(h);
    http.expectOne(`${api}/admin/truck-types`).flush([
      { id: 't1', code: 'flatbed', name: 'Flatbed', isRetired: false }, { id: 't2', code: 'old_box', name: 'Old box', isRetired: true },
    ]);
    await settle(h);
    expect(text(h.routeNativeElement!.querySelector('.active-trucks')!)).not.toContain('Old box');
    expect(text(h.routeNativeElement!.querySelector('.retired-trucks')!)).toContain('Old box');
  });

  it('addStaff_showsSetupLinkOnce_withCopyButton', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/staff');
    await settle(h);
    http.expectOne(`${api}/admin/staff`).flush([]);
    await settle(h);
    click(h.routeNativeElement!, 'Add staff…');
    await settle(h);
    type(overlay(), 'name', 'Selam Tesfay');
    type(overlay(), 'email', 'selam@example.test');
    choose(overlay(), 'role', 'Support');
    click(overlay(), 'Add');
    await settle(h);
    const add = http.expectOne(`${api}/admin/staff`);
    expect(add.request.body).toEqual({ email: 'selam@example.test', name: 'Selam Tesfay', role: 'Support' });
    add.flush({ id: 'n1', setupUrl: 'https://admin.example.et/setup#TOKEN123' });
    await settle(h);
    expect(text(overlay())).toContain('https://admin.example.et/setup#TOKEN123');
    expect(text(overlay())).toContain('shown only once');
    const writeText = vi.fn(async () => undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    click(overlay(), 'Copy link');
    await settle(h);
    expect(writeText).toHaveBeenCalledWith('https://admin.example.et/setup#TOKEN123');
    click(overlay(), 'Done');
    await settle(h);
    http.expectOne(`${api}/admin/staff`).flush([]);
    expect(text(document.body)).not.toContain('TOKEN123');
  });

  it('staff_cannotDisableSelf_buttonDisabled', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/staff');
    await settle(h);
    http.expectOne(`${api}/admin/staff`).flush([
      { id: 'me', email: 'me@example.test', name: 'Meron', role: 'Admin', status: 'Active', lastSignInAt: '2026-11-26T08:00:00Z' },
      { id: 'abebe', email: 'a@example.test', name: 'Abebe', role: 'Support', status: 'Active', lastSignInAt: null },
    ]);
    await settle(h);
    const rowOf = (name: string) => [...h.routeNativeElement!.querySelectorAll('tr.staff')].find((r) => r.textContent!.includes(name))!;
    expect(button(rowOf('Meron'), 'Disable')!.disabled).toBe(true);
    expect(button(rowOf('Abebe'), 'Disable')!.disabled).toBe(false);
    button(rowOf('Abebe'), 'Disable')!.click();
    await settle(h);
    click(overlay(), 'Disable');
    await settle(h);
    http.expectOne(`${api}/admin/staff/abebe/disable`);
  });

  it('changeOwnPassword', async () => {
    const { http } = setup();
    const h = await RouterTestingHarness.create('/account');
    await settle(h);
    type(h.routeNativeElement!, 'current', 'old-pass');
    type(h.routeNativeElement!, 'next', 'A-new-strong-pass-1!');
    type(h.routeNativeElement!, 'repeat', 'A-new-strong-pass-1!');
    click(h.routeNativeElement!, 'Change password');
    await settle(h);
    const req = http.expectOne(`${api}/staff/auth/password`);
    expect(req.request.body).toEqual({ currentPassword: 'old-pass', newPassword: 'A-new-strong-pass-1!' });
    req.flush(null, { status: 204, statusText: 'No Content' });
    await settle(h);
    expect(text(h.routeNativeElement!)).toContain('Password changed');
  });
});
