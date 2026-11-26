import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, inject, provideAppInitializer, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';

import { routes } from './app.routes';
import { authInterceptor } from './core/auth.interceptor';
import { errorInterceptor } from './core/error.interceptor';
import { SessionService } from './core/session.service';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    // errorInterceptor is outermost so the auth interceptor sees raw 401s.
    provideHttpClient(withInterceptors([errorInterceptor, authInterceptor])),
    // A reload in the same tab keeps the session (refresh token in sessionStorage).
    provideAppInitializer(() => inject(SessionService).restore()),
  ],
};
