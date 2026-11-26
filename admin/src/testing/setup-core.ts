import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { provideRouter, Routes } from '@angular/router';

import { ApiService } from '../app/core/api.service';
import { authInterceptor } from '../app/core/auth.interceptor';
import { errorInterceptor } from '../app/core/error.interceptor';
import { SessionService } from '../app/core/session.service';

/** The real interceptors and session over HttpTestingController, with the given routes. */
export function setupCore(routes: Routes = []) {
  sessionStorage.clear();
  localStorage.clear();
  TestBed.configureTestingModule({
    providers: [
      provideRouter(routes),
      provideHttpClient(withInterceptors([errorInterceptor, authInterceptor])),
      provideHttpClientTesting(),
      // Dialogs close at once (jsdom never fires the end of a CSS animation).
      { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
    ],
  });
  return {
    http: TestBed.inject(HttpTestingController),
    session: TestBed.inject(SessionService),
    api: TestBed.inject(ApiService),
  };
}
