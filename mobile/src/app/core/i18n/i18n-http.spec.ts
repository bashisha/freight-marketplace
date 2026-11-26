import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationInitStatus } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslateService } from '@ngx-translate/core';

import { authInterceptor } from '../api/auth.interceptor';
import { errorInterceptor } from '../api/error.interceptor';
import { provideI18n } from './i18n';

// Same wiring as main.ts: the real file loader and the app's HTTP interceptors.
describe('i18n with the real loader and interceptors', () => {
  it('appStart_fetchesTigrinyaAndEnglishFiles', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor, errorInterceptor])), provideHttpClientTesting(), provideI18n()],
    });
    const backend = TestBed.inject(HttpTestingController);
    const translate = TestBed.inject(TranslateService);
    const init = TestBed.inject(ApplicationInitStatus).donePromise;

    backend.expectOne('./assets/i18n/ti.json').flush({});
    backend.expectOne('./assets/i18n/en.json').flush({ common: { retry: 'Try again' } });
    await init;
    expect(translate.instant('common.retry')).toBe('Try again');
  });
});
