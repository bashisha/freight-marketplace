import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { firstValueFrom } from 'rxjs';

import { environment } from '../environments/environment';
import { button, click, settle, type } from '../testing/dom';
import { setupCore } from '../testing/setup-core';
import hosting from '../../public/staticwebapp.config.json';
import { adminRoutes } from './features/admin/admin.routes';
import { LoginPage } from './features/auth/login.page';

const api = environment.apiBaseUrl;

/** Fixes from the final review of the admin web app branch. */
describe('Final review fixes', () => {
  it('productionHeaders_allowStoragePreviewsAndPdfFrames', () => {
    const csp = Object.fromEntries(hosting.globalHeaders['Content-Security-Policy'].split(';').map((d) => d.trim().split(/\s+/)).map(([k, ...v]) => [k, v]));
    expect(csp['connect-src']).toContain('https://*.blob.core.windows.net'); // the viewer downloads the file
    expect(csp['img-src']).toContain('blob:');
    expect(csp['frame-src']).toContain('blob:'); // PDFs show in a frame from a blob URL
    expect(csp['object-src'] ?? []).not.toContain("'none'"); // Chrome's PDF viewer inherits object-src
  });

  it('refreshRefusedBecauseDisabled_saysDisabled', async () => {
    const { http, session, api: apiService } = setupCore();
    session.setTokens('A1', 'R1');
    session.me.set({ id: 'u', email: 'u@example.test', name: 'U', role: 'Support' });
    const call = firstValueFrom(apiService.verificationQueue()).catch((e) => e);
    http.expectOne((r) => r.url.startsWith(`${api}/admin/verification/queue`)).flush(null, { status: 401, statusText: 'Unauthorized' });
    await Promise.resolve();
    http.expectOne(`${api}/auth/refresh`).flush({ code: 'access_revoked', title: 'This account was disabled.' }, { status: 401, statusText: 'Unauthorized' });
    await call;
    await new Promise((r) => setTimeout(r));
    http.match(`${api}/auth/logout`);
    expect(session.signedIn()).toBe(false);
    expect(session.notice()).toBe('Your staff account was disabled.');
  });

  it('loginPage_setupNotFinished_continuesAuthenticatorSetup', async () => {
    const { http } = setupCore([{ path: 'login', component: LoginPage }, { path: 'queue', children: [] }]);
    const h = await RouterTestingHarness.create('/login');
    const root = h.routeNativeElement!;
    type(root, 'email', 'selam@example.test');
    type(root, 'password', 'A-strong-password-1!');
    type(root, 'code', '000000');
    h.detectChanges();
    click(root, 'Sign in');
    http.expectOne(`${api}/staff/auth/login`).flush({ code: 'totp_setup_required', title: 'x' }, { status: 403, statusText: 'Forbidden' });
    await settle(h);
    const setup = http.expectOne(`${api}/staff/auth/totp/setup`);
    expect(setup.request.body).toEqual({ email: 'selam@example.test', password: 'A-strong-password-1!' });
    setup.flush({ setupKey: 'JBSWY3DPEHPK3PXP', otpAuthUri: 'otpauth://totp/Freight:selam?secret=JBSWY3DPEHPK3PXP' });
    await settle(h);
    expect(root.querySelector('img.qr')).toBeTruthy();
    expect(root.textContent).toContain('JBSWY3DPEHPK3PXP');

    type(root, 'setupCode', '123456');
    h.detectChanges();
    click(root, 'Finish setup');
    await settle(h);
    expect(http.expectOne(`${api}/staff/auth/totp/confirm`).request.body)
      .toEqual({ email: 'selam@example.test', password: 'A-strong-password-1!', totpCode: '123456' });
    http.match(`${api}/staff/auth/totp/confirm`);
    await settle(h);
  });

  it('money_resolvedDisputesWithoutMoney_listedAndFinished', async () => {
    const { http, session } = setupCore(adminRoutes);
    session.setTokens('A1', 'R1');
    session.me.set({ id: 'me', email: 'me@example.test', name: 'Meron', role: 'Admin' });
    const h = await RouterTestingHarness.create('/money');
    await settle(h);
    const flushAll = (unfinished: unknown[]) => {
      http.match((r) => r.url === `${api}/admin/payouts`).forEach((r) => r.flush([], { headers: { 'X-Total-Count': '0' } }));
      http.match((r) => r.url === `${api}/admin/refunds`).forEach((r) => r.flush([], { headers: { 'X-Total-Count': '0' } }));
      http.match(`${api}/admin/payments/orphaned`).forEach((r) => r.flush([]));
      http.match(`${api}/admin/disputes/unfinished`).forEach((r) => r.flush(unfinished));
    };
    flushAll([{ id: 'x1', loadId: 'L1', outcome: 'FullRelease', loadStatus: 'Disputed', resolvedAt: '2026-11-26T11:00:00Z', resolutionNote: 'Pay the carrier', moneyFinishedAt: null }]);
    await settle(h);
    const root = h.routeNativeElement!;
    expect(root.textContent).toContain('Release to the carrier');
    click(root, 'Finish');
    await settle(h);
    http.expectOne(`${api}/admin/disputes/x1/finish`).flush(null, { status: 204, statusText: 'No Content' });
    await settle(h);
    flushAll([]);
    await settle(h);
    expect(button(root, 'Finish')).toBeUndefined();
    void TestBed.inject(Router);
  });
});
