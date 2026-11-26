import { HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError, timeout } from 'rxjs';

import { environment } from '../../environments/environment';
import { ApiError } from './api-error';

/** Outermost interceptor: a time limit on every call, and every failure turned into an ApiError. */
export const errorInterceptor: HttpInterceptorFn = (req, next) =>
  next(req).pipe(
    timeout(environment.requestTimeoutMs),
    catchError((err: unknown) => throwError(() => ApiError.from(err))),
  );
