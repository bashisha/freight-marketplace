import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';

import { environment } from '../../environments/environment';
import { ApiError } from './api-error';
import { ApiService } from './api.service';
import { eat, etb } from './format';
import { IdleService } from './idle.service';
import { setupCore } from '../../testing/setup-core';

const api = environment.apiBaseUrl;
const me = { id: 'u1', email: 'selam@example.test', name: 'Selam', role: 'Support' as const };

describe('SessionService and interceptors', () => {
  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('login_withCode_storesRefreshInSessionStorageOnly', async () => {
    const { http, session } = setupCore();
    const done = session.signIn('selam@example.test', 'pw', '123456');
    const login = http.expectOne(`${api}/staff/auth/login`);
    expect(login.request.body).toEqual({ email: 'selam@example.test', password: 'pw', totpCode: '123456' });
    login.flush({ accessToken: 'A1', refreshToken: 'R1', userId: 'u1' });
    await Promise.resolve();
    const meReq = http.expectOne(`${api}/staff/me`);
    expect(meReq.request.headers.get('Authorization')).toBe('Bearer A1');
    meReq.flush(me);
    await done;

    expect(session.me()?.role).toBe('Support');
    expect(sessionStorage.getItem('adm.refreshToken')).toBe('R1');
    expect(localStorage.length).toBe(0);
    expect(JSON.stringify(sessionStorage)).not.toContain('A1'); // access token stays in memory
  });

  it('actionAfterExpiredToken_refreshesOnce_andSendsOnce', async () => {
    const { http, session, api: apiService } = setupCore();
    session.setTokens('A1', 'R1');
    session.me.set(me);

    const first = firstValueFrom(apiService.approveDocument('d1'));
    const second = firstValueFrom(apiService.approveDocument('d2'));
    http.expectOne(`${api}/admin/documents/d1/approve`).flush(null, { status: 401, statusText: 'Unauthorized' });
    http.expectOne(`${api}/admin/documents/d2/approve`).flush(null, { status: 401, statusText: 'Unauthorized' });
    await Promise.resolve();
    const refresh = http.expectOne(`${api}/auth/refresh`); // one refresh for both
    expect(refresh.request.body).toEqual({ refreshToken: 'R1' });
    refresh.flush({ accessToken: 'A2', refreshToken: 'R2', userId: 'u1' });
    await new Promise((r) => setTimeout(r));
    const retries = http.match((r) => r.url.includes('/approve'));
    expect(retries.length).toBe(2);
    retries.forEach((r) => {
      expect(r.request.headers.get('Authorization')).toBe('Bearer A2');
      r.flush(null, { status: 204, statusText: 'No Content' });
    });
    await Promise.all([first, second]);
    expect(sessionStorage.getItem('adm.refreshToken')).toBe('R2');
  });

  it('accountDisabled_showsSignInWithMessage', async () => {
    const { http, session, api: apiService } = setupCore();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    session.setTokens('A1', 'R1');
    session.me.set(me);
    session.signedOut.subscribe(() => void TestBed.inject(Router).navigate(['/login']));

    const call = firstValueFrom(apiService.verificationQueue()).catch((e) => e as ApiError);
    http.expectOne((r) => r.url.startsWith(`${api}/admin/verification/queue`))
      .flush({ code: 'staff_access_revoked', title: 'Your staff account was disabled.' }, { status: 401, statusText: 'Unauthorized' });
    const error = (await call) as ApiError;
    await Promise.resolve();
    http.expectNone(`${api}/auth/refresh`);
    http.match(`${api}/auth/logout`).forEach((r) => r.flush(null));

    expect(error.code).toBe('staff_access_revoked');
    expect(session.signedIn()).toBe(false);
    expect(session.notice()).toBe('Your staff account was disabled.');
    expect(sessionStorage.getItem('adm.refreshToken')).toBeNull();
    expect(navigate).toHaveBeenCalledWith(['/login']);
  });

  it('alreadyHandled_errorCarriesWhoAndWhen', async () => {
    const { http, session, api: apiService } = setupCore();
    session.setTokens('A1', 'R1');
    const call = firstValueFrom(apiService.approveDocument('d1')).catch((e) => e as ApiError);
    http.expectOne(`${api}/admin/documents/d1/approve`).flush(
      { code: 'already_handled', title: 'Already handled by Abebe.', details: { handledBy: 'Abebe', handledAt: '2026-11-26T11:05:00Z' } },
      { status: 409, statusText: 'Conflict' },
    );
    const error = (await call) as ApiError;
    expect(error.handledBy).toBe('Abebe');
    expect(error.message).toBe('Already handled by Abebe at 26 Nov 2026, 14:05 EAT.');
  });
});

describe('IdleService', () => {
  afterEach(() => vi.useRealTimers());

  it('idle30Minutes_signsOut', async () => {
    vi.useFakeTimers();
    const { http, session } = setupCore();
    session.setTokens('A1', 'R1');
    session.me.set(me);
    const idle = TestBed.inject(IdleService);
    idle.start();

    vi.advanceTimersByTime(20 * 60_000);
    document.dispatchEvent(new KeyboardEvent('keydown'));
    vi.advanceTimersByTime(29 * 60_000);
    expect(session.signedIn()).toBe(true); // activity at minute 20 reset the clock

    vi.advanceTimersByTime(2 * 60_000);
    http.match(`${api}/auth/logout`); // best-effort server logout; nothing waits on it
    expect(session.signedIn()).toBe(false);
    expect(session.notice()).toBe('You were signed out after 30 minutes without activity.');
    idle.stop();
  });
});

describe('format', () => {
  it('eat_formatsInEastAfricaTime', () => {
    expect(eat('2026-11-26T11:05:00Z')).toBe('26 Nov 2026, 14:05 EAT');
    expect(eat('2026-12-31T22:30:00+00:00')).toBe('1 Jan 2027, 01:30 EAT');
    expect(eat(null)).toBe('—');
  });

  it('etb_formatsWithTwoDecimals', () => {
    expect(etb(18140)).toBe('ETB 18,140.00');
    expect(etb(0.5)).toBe('ETB 0.50');
    expect(etb(1234567.891)).toBe('ETB 1,234,567.89');
  });
});
