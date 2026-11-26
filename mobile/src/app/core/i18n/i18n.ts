import { EnvironmentProviders, inject, provideAppInitializer, Provider } from '@angular/core';
import { provideTranslateService, TranslateService } from '@ngx-translate/core';
import { firstValueFrom } from 'rxjs';
import { provideTranslateHttpLoader } from '@ngx-translate/http-loader';

/** Tigrinya is the app's language; anything not yet translated shows in English. */
export const APP_LANG = 'ti';
export const FALLBACK_LANG = 'en';

/**
 * Sets up UI text. Files live in src/assets/i18n/{lang}.json. The owner supplies Tigrinya in ti.json;
 * keys missing there fall back to en.json, so users never see raw keys.
 * Tests pass their own loader provider.
 */
export function provideI18n(loader?: Provider): (Provider | EnvironmentProviders)[] {
  return [
    provideTranslateService({
      lang: APP_LANG,
      fallbackLang: FALLBACK_LANG,
      // The files ship inside the app, so load them directly rather than through the API interceptors
      // (which themselves use TranslateService: going through them is a circular dependency).
      loader: loader ?? provideTranslateHttpLoader({ prefix: './assets/i18n/', suffix: '.json', useHttpBackend: true }),
    }),
    // Load the text before the first screen renders, so users never see raw keys. A failure here must not
    // stop the app from starting.
    provideAppInitializer(() => firstValueFrom(inject(TranslateService).use(APP_LANG)).catch(() => undefined)),
  ];
}
