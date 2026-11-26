import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, switchMap, throwError } from 'rxjs';

import { environment } from '../../environments/environment';
import { SessionService, SKIP_REFRESH } from './session.service';

/**
 * Adds the staff token to API calls. On 401: a disabled account signs out at once with that message; an expired token
 * is refreshed once (shared by all waiting calls) and the call is sent again, once.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith(environment.apiBaseUrl)) return next(req);
  const session = inject(SessionService);
  const withToken = (r: HttpRequest<unknown>) => {
    const token = session.accessToken();
    return token ? r.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : r;
  };

  return next(withToken(req)).pipe(
    catchError((err: unknown) => {
      if (!(err instanceof HttpErrorResponse) || err.status !== 401 || req.context.get(SKIP_REFRESH)) return throwError(() => err);
      if ((err.error as { code?: string } | null)?.code === 'staff_access_revoked') {
        void session.signOut('disabled');
        return throwError(() => err);
      }
      return from(session.refresh()).pipe(
        switchMap((ok) => {
          if (ok) return next(withToken(req));
          void session.signOut(session.refreshRevoked ? 'disabled' : 'expired');
          return throwError(() => err);
        }),
      );
    }),
  );
};
