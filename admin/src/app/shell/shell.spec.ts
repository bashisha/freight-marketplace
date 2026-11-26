import { HttpTestingController } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../environments/environment';
import { setupCore } from '../../testing/setup-core';
import { authGuard, roleGuard } from '../core/guards';
import { ShellComponent } from './shell.component';

@Component({ template: 'page' })
class Page {}

const api = environment.apiBaseUrl;

function setupShell(role: 'Admin' | 'Support') {
  const core = setupCore([
    { path: 'login', component: Page },
    {
      path: '', component: ShellComponent, canActivate: [authGuard], children: [
        { path: 'queue', component: Page },
        { path: 'disputes', component: Page },
        { path: 'settings', component: Page, canActivate: [roleGuard('Admin')] },
        { path: 'staff', component: Page, canActivate: [roleGuard('Admin')] },
      ],
    },
  ]);
  core.session.setTokens('A1', 'R1');
  core.session.me.set({ id: 'u1', email: 's@example.test', name: 'Selam', role });
  return core;
}

function flushCounts(http: HttpTestingController) {
  http.match((r) => r.url.startsWith(`${api}/admin/verification/queue`))
    .forEach((r) => r.flush({ documents: [], payoutAccounts: [], documentsTotal: 3, payoutAccountsTotal: 1 }));
  http.match((r) => r.url.startsWith(`${api}/admin/disputes`))
    .forEach((r) => r.flush([], { headers: { 'X-Total-Count': '2' } }));
}

describe('Shell and guards', () => {
  it('supportUser_navHidesSettingsStaffMoneyAudit', async () => {
    const { http } = setupShell('Support');
    const harness = await RouterTestingHarness.create('/queue');
    flushCounts(http);
    await harness.fixture.whenStable();
    harness.detectChanges();
    const nav = (harness.routeNativeElement?.ownerDocument ?? document).querySelector('nav')!.textContent!;
    for (const shown of ['Queue', 'Disputes', 'Loads', 'Users & carriers']) expect(nav).toContain(shown);
    for (const hidden of ['Money', 'Audit', 'Settings', 'Staff']) expect(nav).not.toContain(hidden);
    expect(nav).toContain('4'); // 3 documents + 1 payout account waiting
    expect(nav).toContain('2'); // open disputes
  });

  it('adminUser_seesEveryArea', async () => {
    const { http } = setupShell('Admin');
    const harness = await RouterTestingHarness.create('/queue');
    flushCounts(http);
    await harness.fixture.whenStable();
    harness.detectChanges();
    const nav = document.querySelector('nav')!.textContent!;
    for (const shown of ['Queue', 'Disputes', 'Loads', 'Users & carriers', 'Money', 'Audit', 'Settings', 'Staff']) expect(nav).toContain(shown);
  });

  it('roleGuard_redirectsSupportFromSettings', async () => {
    const { http } = setupShell('Support');
    const harness = await RouterTestingHarness.create('/settings');
    flushCounts(http);
    expect(TestBed.inject(Router).url).toBe('/queue');
    void harness;
  });

  it('authGuard_sendsSignedOutUserToLogin', async () => {
    const { session } = setupShell('Support');
    session.clearLocal();
    await RouterTestingHarness.create('/queue');
    expect(TestBed.inject(Router).url).toBe('/login');
  });
});
