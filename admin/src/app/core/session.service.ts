import { HttpClient, HttpContext, HttpContextToken } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, Subject } from 'rxjs';

import { environment } from '../../environments/environment';
import { StaffMe, TokenPair } from './api.types';

/** Requests that must not trigger a token refresh on 401 (the sign-in calls themselves). */
export const SKIP_REFRESH = new HttpContextToken<boolean>(() => false);

export type SignOutReason = 'user' | 'idle' | 'expired' | 'disabled';

const REFRESH_KEY = 'adm.refreshToken';
const NOTICES: Record<SignOutReason, string | null> = {
  user: null,
  idle: 'You were signed out after 30 minutes without activity.',
  expired: 'Your session ended. Sign in again.',
  disabled: 'Your staff account was disabled.',
};

/**
 * Staff session. Office PCs are shared on a shift: the access token lives in memory only and the refresh token in
 * sessionStorage, so closing the tab or browser signs the person out.
 */
@Injectable({ providedIn: 'root' })
export class SessionService {
  private readonly http = inject(HttpClient);
  private readonly base = environment.apiBaseUrl;
  private readonly noRefresh = () => ({ context: new HttpContext().set(SKIP_REFRESH, true) });
  private inflight: Promise<boolean> | null = null;
  /** The last refresh was refused because the account is disabled (not merely expired). */
  refreshRevoked = false;

  readonly accessToken = signal<string | null>(null);
  readonly me = signal<StaffMe | null>(null);
  readonly signedIn = computed(() => this.accessToken() !== null);
  readonly isAdmin = computed(() => this.me()?.role === 'Admin');
  /** Shown on the sign-in page: why the person was signed out, or that setup finished. */
  readonly notice = signal<string | null>(null);
  readonly signedOut = new Subject<SignOutReason>();
  /** Email to pre-fill on the sign-in page after setup (kept in memory, never in the URL). */
  readonly prefillEmail = signal('');

  setTokens(access: string, refresh: string): void {
    this.accessToken.set(access);
    sessionStorage.setItem(REFRESH_KEY, refresh);
  }

  async signIn(email: string, password: string, totpCode: string): Promise<void> {
    const pair = await firstValueFrom(this.http.post<TokenPair>(`${this.base}/staff/auth/login`, { email, password, totpCode }, this.noRefresh()));
    this.setTokens(pair.accessToken, pair.refreshToken);
    await this.loadMe();
    this.notice.set(null);
  }

  /** On start-up: a refresh token left in this tab (e.g. after a reload) gets the session back. */
  async restore(): Promise<void> {
    if (!sessionStorage.getItem(REFRESH_KEY)) return;
    if (await this.refresh()) await this.loadMe().catch(() => this.clearLocal());
  }

  /** One refresh at a time, however many requests hit 401 together. */
  refresh(): Promise<boolean> {
    this.inflight ??= this.doRefresh().finally(() => (this.inflight = null));
    return this.inflight;
  }

  async signOut(reason: SignOutReason): Promise<void> {
    const refreshToken = sessionStorage.getItem(REFRESH_KEY);
    this.clearLocal();
    this.notice.set(NOTICES[reason]);
    if (refreshToken) void firstValueFrom(this.http.post(`${this.base}/auth/logout`, { refreshToken }, this.noRefresh())).catch(() => undefined);
    this.signedOut.next(reason);
  }

  clearLocal(): void {
    this.accessToken.set(null);
    this.me.set(null);
    sessionStorage.removeItem(REFRESH_KEY);
  }

  private async loadMe(): Promise<void> {
    this.me.set(await firstValueFrom(this.http.get<StaffMe>(`${this.base}/staff/me`)));
  }

  private async doRefresh(): Promise<boolean> {
    const refreshToken = sessionStorage.getItem(REFRESH_KEY);
    if (!refreshToken) return false;
    try {
      const pair = await firstValueFrom(this.http.post<TokenPair>(`${this.base}/auth/refresh`, { refreshToken }, this.noRefresh()));
      this.setTokens(pair.accessToken, pair.refreshToken);
      return true;
    } catch (e) {
      this.refreshRevoked = (e as { code?: string })?.code === 'access_revoked';
      return false;
    }
  }
}
