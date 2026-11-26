import { HttpErrorResponse } from '@angular/common/http';

import { eat } from './format';

/**
 * Every failed API call surfaces as an ApiError. `code` is the API's ProblemDetails `code`; `message` is ready to show.
 * `already_handled` carries who handled the item and when, and its message says so.
 */
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly code: string,
    readonly details?: Record<string, unknown>,
  ) {
    super(message);
    this.name = 'ApiError';
  }

  get handledBy(): string | undefined {
    return this.details?.['handledBy'] as string | undefined;
  }

  get handledAt(): string | undefined {
    return this.details?.['handledAt'] as string | undefined;
  }

  get offline(): boolean {
    return this.status === 0;
  }

  static from(err: unknown): ApiError {
    if (err instanceof ApiError) return err;
    if (err instanceof HttpErrorResponse) {
      if (err.status === 0) return new ApiError("Can't reach the server. Check the connection and try again.", 0, 'offline');
      const body = (err.error ?? {}) as { code?: string; title?: string; detail?: string; details?: Record<string, unknown> };
      const code = body.code ?? `http_${err.status}`;
      if (code === 'already_handled') {
        const by = (body.details?.['handledBy'] as string) ?? 'another staff member';
        const at = body.details?.['handledAt'] as string | undefined;
        return new ApiError(`Already handled by ${by}${at ? ` at ${eat(at)}` : ''}.`, err.status, code, body.details);
      }
      const message = body.title ?? body.detail ?? (err.status === 403 ? "You don't have access to that." : 'Something went wrong. Try again.');
      return new ApiError(message, err.status, code, body.details);
    }
    if (err instanceof Error && err.name === 'TimeoutError')
      return new ApiError('The server took too long to answer. Try again.', 0, 'timeout');
    return new ApiError(err instanceof Error ? err.message : String(err), 0, 'unknown');
  }
}
