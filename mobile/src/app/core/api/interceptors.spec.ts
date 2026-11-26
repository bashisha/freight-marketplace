import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { TranslateLoader, TranslationObject } from '@ngx-translate/core';
import { firstValueFrom, Observable, of } from 'rxjs';

import { environment } from '../../../environments/environment';
import { SessionService } from '../auth/session.service';
import { provideI18n } from '../i18n/i18n';
import { ApiError } from './api-error';
import { authInterceptor } from './auth.interceptor';
import { errorInterceptor } from './error.interceptor';

const api = environment.apiBaseUrl;

class StaticLoader implements TranslateLoader {
  getTranslation(lang: string): Observable<TranslationObject> {
    return of(lang === 'en' ? { errors: { bidding_closed: 'Bidding has closed on this load.', offline: 'No connection.' } } : {});
  }
}

describe('API interceptors', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let session: SessionService;

  beforeEach(async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor, errorInterceptor])),
        provideHttpClientTesting(),
        provideI18n({ provide: TranslateLoader, useClass: StaticLoader }),
      ],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
    session = TestBed.inject(SessionService);
    await session.setTokens({ accessToken: 'old-access', refreshToken: 'refresh-1', userId: 'u1', isNewUser: false });
  });

  afterEach(() => {
    backend.verify();
    vi.useRealTimers();
  });

  it('addsBearer_onlyForApiHost', async () => {
    const own = firstValueFrom(http.get(`${api}/me`));
    const other = firstValueFrom(http.get('https://tile.openstreetmap.org/1/1/1.png'));
    const signIn = firstValueFrom(http.post(`${api}/auth/otp`, {}));

    const reqs = [backend.expectOne(`${api}/me`), backend.expectOne('https://tile.openstreetmap.org/1/1/1.png'), backend.expectOne(`${api}/auth/otp`)];
    expect(reqs[0].request.headers.get('Authorization')).toBe('Bearer old-access');
    expect(reqs[1].request.headers.has('Authorization')).toBe(false);
    expect(reqs[2].request.headers.has('Authorization')).toBe(false);

    reqs.forEach((r) => r.flush({}));
    await Promise.all([own, other, signIn]);
  });

  it('parallel401s_triggerOneRefresh_thenRetry', async () => {
    const calls = ['a', 'b', 'c'].map((p) => firstValueFrom(http.get<{ ok: string }>(`${api}/${p}`)));
    for (const p of ['a', 'b', 'c']) backend.expectOne(`${api}/${p}`).flush(null, { status: 401, statusText: 'Unauthorized' });
    await Promise.resolve();
    await new Promise((r) => setTimeout(r));

    const refresh = backend.expectOne(`${api}/auth/refresh`);
    expect(refresh.request.body).toEqual({ refreshToken: 'refresh-1' });
    refresh.flush({ accessToken: 'new-access', refreshToken: 'refresh-2', userId: 'u1', isNewUser: false });
    await new Promise((r) => setTimeout(r));

    for (const p of ['a', 'b', 'c']) {
      const retry = backend.expectOne(`${api}/${p}`);
      expect(retry.request.headers.get('Authorization')).toBe('Bearer new-access');
      retry.flush({ ok: p });
    }
    expect((await Promise.all(calls)).map((r) => r.ok)).toEqual(['a', 'b', 'c']);
    backend.expectNone(`${api}/auth/refresh`);
  });

  it('refreshFails_signsOutOnce', async () => {
    const signOut = vi.spyOn(session, 'signOut');
    const calls = ['a', 'b'].map((p) => firstValueFrom(http.get(`${api}/${p}`)).catch((e) => e));
    for (const p of ['a', 'b']) backend.expectOne(`${api}/${p}`).flush(null, { status: 401, statusText: 'Unauthorized' });
    await new Promise((r) => setTimeout(r));
    backend.expectOne(`${api}/auth/refresh`).flush({ code: 'refresh_invalid' }, { status: 401, statusText: 'Unauthorized' });

    const errors = await Promise.all(calls);
    expect(errors.every((e) => e instanceof ApiError && e.status === 401)).toBe(true);
    expect(signOut).toHaveBeenCalledTimes(1);
    expect(session.accessToken()).toBeNull();
  });

  it('timeout_mapsToOfflineApiError', async () => {
    vi.useFakeTimers();
    const call = firstValueFrom(http.get(`${api}/slow`)).catch((e) => e);
    backend.expectOne(`${api}/slow`);
    await vi.advanceTimersByTimeAsync(environment.requestTimeoutMs + 1);
    const error = await call;
    expect(error).toBeInstanceOf(ApiError);
    expect(error.offline).toBe(true);
    expect(error.message).toBe('No connection.');
  });

  it('problemDetails_mapsCodeAndTranslatedMessage', async () => {
    const call = firstValueFrom(http.put(`${api}/loads/1/my-bid`, {})).catch((e) => e);
    backend.expectOne(`${api}/loads/1/my-bid`).flush(
      { title: 'Bidding on this load has closed.', status: 409, code: 'bidding_closed' },
      { status: 409, statusText: 'Conflict' },
    );
    const error = await call;
    expect(error).toBeInstanceOf(ApiError);
    expect(error.code).toBe('bidding_closed');
    expect(error.status).toBe(409);
    expect(error.message).toBe('Bidding has closed on this load.');
  });

  it('unknownCode_usesApiTitle_andKeepsDetails', async () => {
    const call = firstValueFrom(http.put(`${api}/loads/1/my-bid`, {})).catch((e) => e);
    backend.expectOne(`${api}/loads/1/my-bid`).flush(
      { title: "You can't bid on this load yet.", status: 409, code: 'not_eligible', details: { reasons: ['truck_type_mismatch'] } },
      { status: 409, statusText: 'Conflict' },
    );
    const error = (await call) as ApiError;
    expect(error.message).toBe("You can't bid on this load yet.");
    expect(error.details).toEqual({ reasons: ['truck_type_mismatch'] });
  });
});
