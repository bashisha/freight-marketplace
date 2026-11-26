import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

import { testI18n } from '../testing/test-i18n';
import { AppComponent } from './app.component';
import { SessionService } from './core/auth/session.service';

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
});
