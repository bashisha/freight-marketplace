import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';

import { environment } from '../../../environments/environment';
import { ApiService } from './api.service';

const api = environment.apiBaseUrl;

describe('ApiService', () => {
  let service: ApiService;
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    service = TestBed.inject(ApiService);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  it('requestOtp_postsPhone', async () => {
    const call = firstValueFrom(service.requestOtp('0911 23 45 67'));
    const req = backend.expectOne(`${api}/auth/otp`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ phone: '0911 23 45 67' });
    req.flush(null, { status: 202, statusText: 'Accepted' });
    await call;
  });

  it('nearby_buildsQueryOmittingUndefined', async () => {
    const call = firstValueFrom(service.nearby({ lat: 13.5, lng: 39.47, truckId: undefined, sort: 'distance', pageSize: 50 }));
    const req = backend.expectOne((r) => r.url === `${api}/loads/nearby`);
    expect(req.request.params.keys().sort()).toEqual(['lat', 'lng', 'pageSize', 'sort']);
    expect(req.request.params.get('lat')).toBe('13.5');
    req.flush({ items: [], lastUpdated: '2026-12-01T08:00:00Z' });
    expect((await call).items).toEqual([]);
  });

  it('bidQuote_passesAmount', async () => {
    const call = firstValueFrom(service.bidQuote('L1', 20000));
    const req = backend.expectOne((r) => r.url === `${api}/loads/L1/bid-quote`);
    expect(req.request.params.get('amount')).toBe('20000');
    req.flush({ bid: 20000, commission: 1600, collectionFee: 0, transferFee: 0, payout: 18400 });
    expect((await call).payout).toBe(18400);
  });
});
