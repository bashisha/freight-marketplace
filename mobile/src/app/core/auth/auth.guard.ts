import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

import { SessionService } from './session.service';

/** Sends signed-out users to phone sign-in. */
export const authGuard: CanActivateFn = () =>
  inject(SessionService).isSignedIn() ? true : inject(Router).createUrlTree(['/auth/phone']);
