import { Component, effect, inject } from '@angular/core';
import { Router, RouterOutlet } from '@angular/router';

import { IdleService } from './core/idle.service';
import { SessionService } from './core/session.service';

/** Root: sends people to sign-in whenever the session ends, and watches for 30 minutes without activity. */
@Component({
  selector: 'adm-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
export class App {
  constructor() {
    const session = inject(SessionService);
    const router = inject(Router);
    const idle = inject(IdleService);
    session.signedOut.subscribe(() => void router.navigate(['/login']));
    effect(() => (session.signedIn() ? idle.start() : idle.stop()));
  }
}
