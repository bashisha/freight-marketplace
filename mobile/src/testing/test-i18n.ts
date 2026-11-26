import { TranslateLoader, TranslationObject } from '@ngx-translate/core';
import { Observable, of } from 'rxjs';

import en from '../assets/i18n/en.json';
import { provideI18n } from '../app/core/i18n/i18n';

/** Real English text for component tests (no HTTP); Tigrinya empty, so English shows via fallback like in the app. */
class EnglishLoader implements TranslateLoader {
  getTranslation(lang: string): Observable<TranslationObject> {
    return of(lang === 'en' ? (en as TranslationObject) : {});
  }
}

export function testI18n() {
  return provideI18n({ provide: TranslateLoader, useClass: EnglishLoader });
}
