import { HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, switchMap, throwError } from 'rxjs';

import { environment } from '../../../environments/environment';
import { SessionService } from '../auth/session.service';
import { ApiError } from './api-error';

/**
 * Adds the access token to API requests. On a 401 it renews the token once (shared by every request
 * that failed at the same time) and retries each request once; if renewal fails the user is signed out.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const session = inject(SessionService);
  const api = environment.apiBaseUrl;
  if (!req.url.startsWith(api) || req.url.startsWith(`${api}/auth/`)) return next(req);

  const withToken = (r: HttpRequest<unknown>) => {
    const token = session.accessToken();
    return token ? r.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : r;
  };

  return next(withToken(req)).pipe(
    catchError((err: unknown) => {
      if (!(err instanceof ApiError) || err.status !== 401 || !session.canRefresh()) return throwError(() => err);
      return from(session.refreshOnce()).pipe(switchMap((ok) => (ok ? next(withToken(req)) : throwError(() => err))));
    }),
  );
};
