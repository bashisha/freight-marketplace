import { ApplicationInitStatus } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TranslateLoader, TranslateService, TranslationObject } from '@ngx-translate/core';
import { firstValueFrom, Observable, of } from 'rxjs';

import { provideI18n } from './i18n';

class StaticLoader implements TranslateLoader {
  constructor(private readonly files: Record<string, TranslationObject>) {}
  getTranslation(lang: string): Observable<TranslationObject> {
    return of(this.files[lang] ?? {});
  }
}

describe('i18n', () => {
  function setup(files: Record<string, TranslationObject>) {
    TestBed.configureTestingModule({
      providers: [provideI18n({ provide: TranslateLoader, useValue: new StaticLoader(files) })],
    });
    return TestBed.inject(TranslateService);
  }

  it('defaultLanguage_isTigrinya', async () => {
    const translate = setup({ en: {}, ti: {} });
    // No explicit use(): the configured default must already be Tigrinya.
    expect(translate.getCurrentLang()).toBe('ti');
    expect(translate.getFallbackLang()).toBe('en');
  });

  it('missingTiKey_fallsBackToEnglish', async () => {
    const translate = setup({ en: { common: { retry: 'Try again' } }, ti: {} });
    await firstValueFrom(translate.use('ti'));
    expect(translate.instant('common.retry')).toBe('Try again');
  });

  it('presentTiKey_usesTigrinya', async () => {
    const translate = setup({ en: { common: { retry: 'Try again' } }, ti: { common: { retry: 'እንደገና ፈትን' } } });
    await firstValueFrom(translate.use('ti'));
    expect(translate.instant('common.retry')).toBe('እንደገና ፈትን');
  });

  it('appStart_loadsTextBeforeFirstRender_withoutCallingUse', async () => {
    const translate = setup({ en: { common: { retry: 'Try again' } }, ti: {} });
    // What the app does at start-up: run the initializers; no test-side use().
    await TestBed.inject(ApplicationInitStatus).donePromise;
    expect(translate.instant('common.retry')).toBe('Try again');
  });
});
