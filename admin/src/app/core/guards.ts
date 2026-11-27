import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

import { StaffRole } from './api.types';
import { SessionService } from './session.service';

/** Signed-in staff only; others go to the sign-in page. */
export const authGuard: CanActivateFn = () =>
  inject(SessionService).signedIn() || inject(Router).createUrlTree(['/login']);

/** Admin-only areas send Support staff back to the queue. The API refuses them regardless. */
export const roleGuard = (role: StaffRole): CanActivateFn => () => {
  const me = inject(SessionService).me();
  return me?.role === role || role === 'Support' || inject(Router).createUrlTree(['/queue']);
};
