/**
 * Every failed API call surfaces as an ApiError. `code` is the API's ProblemDetails `code`
 * (e.g. 'bidding_closed'); `message` is ready to show the user (translated when we have the text).
 */
export class ApiError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly code: string,
    readonly details?: unknown,
  ) {
    super(message);
    this.name = 'ApiError';
  }

  /** No response at all: no connection, or the request timed out. */
  get offline(): boolean {
    return this.status === 0;
  }

  /** Reasons from a 409 not_eligible (bid eligibility). */
  get reasons(): string[] {
    const d = this.details as { reasons?: unknown } | undefined;
    return Array.isArray(d?.reasons) ? (d!.reasons as string[]) : [];
  }
}
