import { inject, Injectable } from '@angular/core';

import { environment } from '../../environments/environment';
import { SessionService } from './session.service';

const ACTIVITY = ['mousedown', 'keydown', 'wheel', 'touchstart'] as const;

/** Signs the person out after 30 minutes without mouse or keyboard use: office PCs are shared on a shift. */
@Injectable({ providedIn: 'root' })
export class IdleService {
  private readonly session = inject(SessionService);
  private lastActivity = Date.now();
  private timer: ReturnType<typeof setInterval> | null = null;
  private readonly onActivity = () => (this.lastActivity = Date.now());

  start(): void {
    if (this.timer) return;
    this.lastActivity = Date.now();
    ACTIVITY.forEach((e) => document.addEventListener(e, this.onActivity, { passive: true }));
    this.timer = setInterval(() => this.check(), 30_000);
  }

  stop(): void {
    ACTIVITY.forEach((e) => document.removeEventListener(e, this.onActivity));
    if (this.timer) clearInterval(this.timer);
    this.timer = null;
  }

  check(now = Date.now()): void {
    if (this.session.signedIn() && now - this.lastActivity >= environment.idleMinutes * 60_000) void this.session.signOut('idle');
  }
}
