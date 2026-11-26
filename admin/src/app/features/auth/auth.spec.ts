import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { environment } from '../../../environments/environment';
import { setupCore } from '../../../testing/setup-core';
import { LoginPage } from './login.page';
import { SetupPage } from './setup.page';

@Component({ template: 'queue' })
class Queue {}

const api = environment.apiBaseUrl;
const routes = [
  { path: 'login', component: LoginPage },
  { path: 'setup', component: SetupPage },
  { path: 'queue', component: Queue },
];

function type(root: HTMLElement, name: string, value: string) {
  const input = root.querySelector<HTMLInputElement>(`input[name="${name}"]`)!;
  input.value = value;
  input.dispatchEvent(new Event('input'));
}

function click(root: HTMLElement, text: string) {
  const button = [...root.querySelectorAll<HTMLButtonElement>('button')].find((b) => b.textContent!.trim() === text)!;
  button.click();
}

const settle = async (h: RouterTestingHarness) => {
  for (let i = 0; i < 5; i++) {
    await new Promise((r) => setTimeout(r));
    h.detectChanges();
  }
};

describe('Sign-in and setup', () => {
  it('setupPage_readsTokenFromFragment_showsQr_thenConfirms', async () => {
    const { http } = setupCore(routes);
    const h = await RouterTestingHarness.create('/setup#tok-123');
    const root = h.routeNativeElement!;

    type(root, 'password', 'A-strong-password-1!');
    type(root, 'confirm', 'A-strong-password-1!');
    h.detectChanges();
    click(root, 'Continue');
    const setup = http.expectOne(`${api}/staff/auth/setup`);
    expect(setup.request.body).toEqual({ token: 'tok-123', password: 'A-strong-password-1!' });
    setup.flush({ email: 'selam@example.test' });
    await settle(h);
    const totp = http.expectOne(`${api}/staff/auth/totp/setup`);
    expect(totp.request.body).toEqual({ email: 'selam@example.test', password: 'A-strong-password-1!' });
    totp.flush({ setupKey: 'JBSWY3DPEHPK3PXP', otpAuthUri: 'otpauth://totp/Freight:selam?secret=JBSWY3DPEHPK3PXP&issuer=Freight&digits=6' });
    await settle(h);
    expect(root.querySelector<HTMLImageElement>('img.qr')!.src).toMatch(/^data:image\/svg\+xml/);
    expect(root.textContent).toContain('JBSWY3DPEHPK3PXP'); // typed by hand if the camera won't scan

    type(root, 'code', '123456');
    h.detectChanges();
    click(root, 'Finish setup');
    const confirm = http.expectOne(`${api}/staff/auth/totp/confirm`);
    expect(confirm.request.body).toEqual({ email: 'selam@example.test', password: 'A-strong-password-1!', totpCode: '123456' });
    confirm.flush(null);
    await settle(h);
    expect(TestBed.inject(Router).url).toBe('/login'); // no personal data in the URL
    expect(h.routeNativeElement!.querySelector<HTMLInputElement>('input[name="email"]')!.value).toBe('selam@example.test');
    expect(h.routeNativeElement!.textContent).toContain('Setup finished');
  });

  it('setupPage_mismatchedPasswords_doesNotSend', async () => {
    const { http } = setupCore(routes);
    const h = await RouterTestingHarness.create('/setup#tok-123');
    const root = h.routeNativeElement!;
    type(root, 'password', 'A-strong-password-1!');
    type(root, 'confirm', 'Different-password-1!');
    h.detectChanges();
    click(root, 'Continue');
    h.detectChanges();
    http.expectNone(`${api}/staff/auth/setup`);
    expect(root.textContent).toContain("The passwords don't match");
  });

  it('loginPage_signsIn_andOpensQueue', async () => {
    const { http } = setupCore(routes);
    const h = await RouterTestingHarness.create('/login');
    const root = h.routeNativeElement!;
    type(root, 'email', 'selam@example.test');
    type(root, 'password', 'pw');
    type(root, 'code', '123456');
    h.detectChanges();
    click(root, 'Sign in');
    http.expectOne(`${api}/staff/auth/login`).flush({ accessToken: 'A1', refreshToken: 'R1', userId: 'u1' });
    await settle(h);
    http.expectOne(`${api}/staff/me`).flush({ id: 'u1', email: 'selam@example.test', name: 'Selam', role: 'Support' });
    await settle(h);
    expect(TestBed.inject(Router).url).toBe('/queue');
  });

  it('loginPage_setupNotFinished_saysWhatToDo', async () => {
    const { http } = setupCore(routes);
    const h = await RouterTestingHarness.create('/login');
    const root = h.routeNativeElement!;
    type(root, 'email', 'selam@example.test');
    type(root, 'password', 'pw');
    type(root, 'code', '123456');
    h.detectChanges();
    click(root, 'Sign in');
    http.expectOne(`${api}/staff/auth/login`).flush(
      { code: 'totp_setup_required', title: 'Set up two-step sign-in first.' }, { status: 403, statusText: 'Forbidden' });
    await settle(h);
    expect(root.textContent).toContain('Open the setup link an Admin gave you');
  });
});
