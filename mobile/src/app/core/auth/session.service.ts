import { HttpBackend, HttpClient, HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, Injector, signal } from '@angular/core';
import { Preferences } from '@capacitor/preferences';
import { firstValueFrom, Subject, timeout } from 'rxjs';

import { environment } from '../../../environments/environment';
import { Me, TokenPair } from '../api/api.types';
import { ApiService } from '../api/api.service';

const TOKENS_KEY = 'session.tokens';

export type SignOutReason = 'user' | 'expired';

/**
 * Holds the signed-in session. Tokens persist in Capacitor Preferences (app-private storage on Android).
 * Refresh uses a client without interceptors so it can't recurse.
 */
@Injectable({ providedIn: 'root' })
export class SessionService {
  /** Bypasses interceptors. */
  private readonly raw = new HttpClient(inject(HttpBackend));
  /** ApiService is looked up lazily: it goes through the interceptors, which themselves use this service. */
  private readonly injector = inject(Injector);
  private refreshToken: string | null = null;
  private refreshing: Promise<boolean> | null = null;

  readonly accessToken = signal<string | null>(null);
  readonly userId = signal<string | null>(null);
  readonly isSignedIn = computed(() => this.accessToken() !== null);
  readonly user = signal<Me | null>(null);
  /** Emits when the session ends, so the app can return to sign-in. */
  readonly signedOut = new Subject<SignOutReason>();

  /** Loads saved tokens at app start. */
  async restore(): Promise<void> {
    const { value } = await Preferences.get({ key: TOKENS_KEY });
    if (!value) return;
    const pair = JSON.parse(value) as TokenPair;
    this.apply(pair);
  }

  async setTokens(pair: TokenPair): Promise<void> {
    this.apply(pair);
    await Preferences.set({ key: TOKENS_KEY, value: JSON.stringify(pair) });
  }

  /** Loads the signed-in user's profile. */
  async loadMe(): Promise<Me> {
    const me = await firstValueFrom(this.injector.get(ApiService).me());
    this.user.set(me);
    return me;
  }

  canRefresh(): boolean {
    return this.refreshToken !== null;
  }

  /** Renews the access token. Concurrent callers share one request. Resolves false (and signs out) on failure. */
  refreshOnce(): Promise<boolean> {
    this.refreshing ??= this.doRefresh().finally(() => (this.refreshing = null));
    return this.refreshing;
  }

  /** The refresh token, for server-side sign-out. */
  currentRefreshToken(): string | null {
    return this.refreshToken;
  }

  async signOut(reason: SignOutReason): Promise<void> {
    this.refreshToken = null;
    this.accessToken.set(null);
    this.userId.set(null);
    this.user.set(null);
    await Preferences.remove({ key: TOKENS_KEY });
    this.signedOut.next(reason);
  }

  private async doRefresh(): Promise<boolean> {
    const token = this.refreshToken;
    if (!token) return false;
    try {
      const pair = await firstValueFrom(
        this.raw.post<TokenPair>(`${environment.apiBaseUrl}/auth/refresh`, { refreshToken: token }).pipe(timeout(environment.requestTimeoutMs)),
      );
      await this.setTokens(pair);
      return true;
    } catch (e) {
      // The server said no: the sign-in is over. Anything else (no signal, timeout, server error) keeps the
      // session so a driver on a weak connection isn't signed out; the request just fails and can be retried.
      if (e instanceof HttpErrorResponse && (e.status === 400 || e.status === 401)) await this.signOut('expired');
      return false;
    }
  }

  private apply(pair: TokenPair): void {
    this.refreshToken = pair.refreshToken;
    this.accessToken.set(pair.accessToken);
    this.userId.set(pair.userId);
  }
}
