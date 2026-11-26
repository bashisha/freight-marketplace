import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

import { testI18n } from '../testing/test-i18n';
import { AppComponent } from './app.component';
import { SessionService } from './core/auth/session.service';
import { PaymentReturnService } from './core/payments/payment-return.service';

describe('AppComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter([]), testI18n()],
    }).compileComponents();
  });

  it('should create the app', () => {
    expect(TestBed.createComponent(AppComponent).componentInstance).toBeTruthy();
  });

  it('sessionEnds_returnsToSignIn', async () => {
    TestBed.createComponent(AppComponent);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await TestBed.inject(SessionService).signOut('expired');
    expect(navigate).toHaveBeenCalledWith(['/auth/phone'], { replaceUrl: true });
  });

  it('signedIn_checksPendingPayment', async () => {
    const init = vi.spyOn(TestBed.inject(PaymentReturnService), 'init').mockResolvedValue();
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    expect(init).not.toHaveBeenCalled();
    await TestBed.inject(SessionService).setTokens({ accessToken: 'a', refreshToken: 'r', userId: 'u', isNewUser: false });
    fixture.detectChanges();
    await fixture.whenStable();
    expect(init).toHaveBeenCalledTimes(1);
  });
});
