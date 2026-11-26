import { Component, DestroyRef, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { IonApp, IonRouterOutlet } from '@ionic/angular';

import { SessionService } from './core/auth/session.service';

@Component({
  selector: 'app-root',
  templateUrl: 'app.component.html',
  imports: [IonApp, IonRouterOutlet],
})
export class AppComponent {
  constructor() {
    const router = inject(Router);
    // Whenever the session ends (signed out, or the refresh token was rejected), go back to sign-in.
    inject(SessionService)
      .signedOut.pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(() => void router.navigate(['/auth/phone'], { replaceUrl: true }));
  }
}
