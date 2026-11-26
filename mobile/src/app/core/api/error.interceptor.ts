import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject, Injector } from '@angular/core';
import { TranslateService } from '@ngx-translate/core';
import { catchError, throwError, timeout, TimeoutError } from 'rxjs';

import { environment } from '../../../environments/environment';
import { ApiError } from './api-error';

/** Applies the request timeout and turns any failure into an ApiError with a user-facing message. */
export const errorInterceptor: HttpInterceptorFn = (req, next) => {
  // Looked up only when an error happens, so creating TranslateService never depends on this interceptor.
  const injector = inject(Injector);
  return next(req).pipe(
    // Multipart uploads (photos, documents) need far longer on 2G/EDGE than ordinary requests.
    timeout(req.body instanceof FormData ? environment.uploadTimeoutMs : environment.requestTimeoutMs),
    catchError((err: unknown) => throwError(() => toApiError(err, injector.get(TranslateService)))),
  );
};

export function toApiError(err: unknown, translate: TranslateService): ApiError {
  if (err instanceof ApiError) return err;
  const text = (key: string, fallback: string) => {
    const value = translate.instant(key) as string;
    return value && value !== key ? value : fallback;
  };

  if (err instanceof TimeoutError || (err instanceof HttpErrorResponse && err.status === 0)) {
    return new ApiError(text('errors.offline', 'No connection. Check your internet and try again.'), 0, 'offline');
  }
  if (err instanceof HttpErrorResponse) {
    const body = (err.error ?? {}) as { code?: string; title?: string; details?: unknown };
    const code = body.code ?? `http_${err.status}`;
    const message = text(`errors.${code}`, body.title || text('errors.generic', 'Something went wrong. Please try again.'));
    return new ApiError(message, err.status, code, body.details);
  }
  return new ApiError(text('errors.generic', 'Something went wrong. Please try again.'), -1, 'unknown');
}
