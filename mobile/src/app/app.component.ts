import { Component, DestroyRef, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { IonApp, IonRouterOutlet } from '@ionic/angular';

import { SessionService } from './core/auth/session.service';
import { RoleService } from './core/context/role.service';
import { PushService } from './core/device/push.service';
import { clearUserData } from './core/storage/local-data';
import { OutboxService } from './core/offline/outbox.service';
import { PaymentReturnService } from './core/payments/payment-return.service';

@Component({
  selector: 'app-root',
  templateUrl: 'app.component.html',
  imports: [IonApp, IonRouterOutlet],
})
export class AppComponent {
  constructor() {
    const router = inject(Router);
    const session = inject(SessionService);
    const payments = inject(PaymentReturnService);
    const outbox = inject(OutboxService);
    const push = inject(PushService);
    const roles = inject(RoleService);
    // Once signed in, re-check any Chapa payment left pending (app killed during checkout) and listen for returns.
    effect(() => {
      if (session.isSignedIn()) untracked(() => {
        void payments.init();
        // Send any delivery proof saved while offline, and keep sending as the connection returns.
        void outbox.init();
        void push.init();
      });
    });
    // Whenever the session ends (signed out, or the refresh token was rejected), go back to sign-in.
    session
      .signedOut.pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(() => {
        // Same clean-up however the session ended (signed out, or expired): a shared phone must not keep
        // the previous person's area, cache, pending payment, carrier or push registration.
        roles.reset();
        push.reset();
        void clearUserData();
        void router.navigate(['/auth/phone'], { replaceUrl: true });
      });
  }
}
