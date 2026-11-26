import { Observable, of, throwError } from 'rxjs';

import { ApiError } from '../app/core/api/api-error';
import { ApiService } from '../app/core/api/api.service';

export type ApiMock = { [K in keyof ApiService]?: ReturnType<typeof vi.fn> };

/** Observable that fails like the API does (ApiError with status and code). */
export function apiFail(status: number, code: string, message = code, details?: unknown): Observable<never> {
  return throwError(() => new ApiError(message, status, code, details));
}

export const ok = <T>(value: T) => vi.fn().mockReturnValue(of(value));
export const fail = (status: number, code: string, message = code, details?: unknown) =>
  vi.fn().mockReturnValue(apiFail(status, code, message, details));
