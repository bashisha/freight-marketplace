import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter, Router, UrlTree } from '@angular/router';
import { of, throwError } from 'rxjs';

import { testI18n } from '../../../testing/test-i18n';
import { ApiError } from '../../core/api/api-error';
import { ApiService } from '../../core/api/api.service';
import { authGuard } from '../../core/auth/auth.guard';
import { SessionService } from '../../core/auth/session.service';
import { CodePage } from './code.page';
import { PhonePage } from './phone.page';

const tokens = { accessToken: 'a', refreshToken: 'r', userId: 'u1', isNewUser: true };

function setup(api: Partial<Record<keyof ApiService, unknown>>, query: Record<string, string> = {}) {
  localStorage.clear();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      testI18n(),
      { provide: ApiService, useValue: api },
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: new Map(Object.entries(query)) } } },
    ],
  });
  const router = TestBed.inject(Router);
  const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
  return { router, navigate };
}

describe('PhonePage', () => {
  it('phonePage_continueDisabledUntilValid', () => {
    setup({ requestOtp: vi.fn() });
    const page = TestBed.createComponent(PhonePage).componentInstance;
    page.phone.set('0911');
    expect(page.valid()).toBe(false);
    page.phone.set('0911 23 45 67');
    expect(page.valid()).toBe(true);
  });

  it('phonePage_submitsAndNavigates', async () => {
    const requestOtp = vi.fn().mockReturnValue(of(undefined));
    const { navigate } = setup({ requestOtp });
    const page = TestBed.createComponent(PhonePage).componentInstance;
    page.phone.set('0911 23 45 67');
    await page.submit();
    expect(requestOtp).toHaveBeenCalledWith('+251911234567');
    expect(navigate).toHaveBeenCalledWith(['/auth/code'], { queryParams: { phone: '+251911234567' } });
  });

  it('phonePage_rateLimited_showsMessage', async () => {
    const requestOtp = vi.fn().mockReturnValue(throwError(() => new ApiError('Too many codes requested.', 429, 'otp_rate_limited')));
    const { navigate } = setup({ requestOtp });
    const fixture = TestBed.createComponent(PhonePage);
    fixture.componentInstance.phone.set('0911 23 45 67');
    await fixture.componentInstance.submit();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Too many codes requested.');
    expect(navigate).not.toHaveBeenCalled();
  });
});

describe('CodePage', () => {
  it('codePage_autoSubmitsOnSixDigits', async () => {
    const verifyOtp = vi.fn().mockReturnValue(of(tokens));
    const me = vi.fn().mockReturnValue(of({ userId: 'u1', phone: '+251911234567', displayName: null }));
    const { navigate } = setup({ verifyOtp, me }, { phone: '+251911234567' });
    const page = TestBed.createComponent(CodePage).componentInstance;

    await page.onCode('12345');
    expect(verifyOtp).not.toHaveBeenCalled();
    await page.onCode('123456');

    expect(verifyOtp).toHaveBeenCalledWith('+251911234567', '123456');
    expect(TestBed.inject(SessionService).accessToken()).toBe('a');
    expect(TestBed.inject(SessionService).user()?.phone).toBe('+251911234567');
    expect(navigate).toHaveBeenCalledWith(['/start'], { replaceUrl: true });
  });

  it('codePage_wrongCode_staysAndShowsError', async () => {
    const verifyOtp = vi.fn().mockReturnValue(throwError(() => new ApiError('That code is wrong or has expired.', 401, 'otp_invalid')));
    const { navigate } = setup({ verifyOtp }, { phone: '+251911234567' });
    const fixture = TestBed.createComponent(CodePage);
    await fixture.componentInstance.onCode('000000');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('That code is wrong or has expired.');
    expect(fixture.componentInstance.code()).toBe('');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('codePage_resendEnabledAfter60s', async () => {
    vi.useFakeTimers();
    try {
      const requestOtp = vi.fn().mockReturnValue(of(undefined));
      setup({ requestOtp }, { phone: '+251911234567' });
      const page = TestBed.createComponent(CodePage).componentInstance;
      expect(page.canResend()).toBe(false);
      await vi.advanceTimersByTimeAsync(60_000);
      expect(page.canResend()).toBe(true);
      await page.resend();
      expect(requestOtp).toHaveBeenCalledWith('+251911234567');
      expect(page.canResend()).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });
});

describe('authGuard', () => {
  it('guard_redirectsWhenSignedOut', () => {
    setup({});
    const result = TestBed.runInInjectionContext(() => authGuard({} as never, {} as never));
    expect((result as UrlTree).toString()).toBe('/auth/phone');
  });

  it('guard_allowsWhenSignedIn', async () => {
    setup({});
    await TestBed.inject(SessionService).setTokens(tokens);
    expect(TestBed.runInInjectionContext(() => authGuard({} as never, {} as never))).toBe(true);
  });
});
