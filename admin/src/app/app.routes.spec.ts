import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../environments/environment';
import { settle } from '../testing/dom';
import { setupCore } from '../testing/setup-core';
import { routes } from './app.routes';

describe('App routes', () => {
  it('appRoutes_lazyScreensOpen', async () => {
    const { session, http } = setupCore(routes);
    session.setTokens('A1', 'R1');
    session.me.set({ id: 'u', email: 'a@example.test', name: 'A', role: 'Support' });
    const h = await RouterTestingHarness.create('/disputes');
    await settle(h);
    expect(TestBed.inject(Router).url).toBe('/disputes');
    expect(document.body.textContent).toContain('Disputes');
    await h.navigateByUrl('/queue');
    await settle(h);
    expect(document.body.textContent).toContain('Verification queue');
    http.match((r) => r.url.startsWith(environment.apiBaseUrl));
  });
});
