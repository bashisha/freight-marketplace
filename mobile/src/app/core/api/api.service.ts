import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';
import {
  AddTruckRequest, BidView, PaymentCheck, CarrierBidItem, CarrierView, CheckoutSession, CodeName, Contacts, CreateCarrierRequest,
  DeliveryCheckpoint, DisputeItem, DocumentItem, Eligibility, IdResponse, Invitation, LoadView, Me, NearbyQuery,
  NearbyResult, PayoutAccountItem, PayoutAccountRequest, PayoutBank, PayoutBreakdown, PlaceBidRequest, PostLoadRequest,
  TokenPair, TruckView, UpdateLoadRequest,
} from './api.types';

/** One method per API endpoint the app uses. Errors arrive as ApiError (see error.interceptor). */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = environment.apiBaseUrl;

  private url(path: string): string {
    return `${this.base}${path}`;
  }

  private static params(values: object): HttpParams {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(values)) if (v !== undefined && v !== null && v !== '') params = params.set(k, String(v));
    return params;
  }

  // Auth and profile
  requestOtp(phone: string): Observable<void> { return this.http.post<void>(this.url('/auth/otp'), { phone }); }
  verifyOtp(phone: string, code: string): Observable<TokenPair> { return this.http.post<TokenPair>(this.url('/auth/verify'), { phone, code }); }
  logout(refreshToken: string): Observable<void> { return this.http.post<void>(this.url('/auth/logout'), { refreshToken }); }
  me(): Observable<Me> { return this.http.get<Me>(this.url('/me')); }
  updateMe(displayName: string): Observable<void> { return this.http.patch<void>(this.url('/me'), { displayName }); }
  registerDevice(token: string, platform: string): Observable<void> { return this.http.post<void>(this.url('/me/devices'), { token, platform }); }
  unregisterDevice(token: string): Observable<void> { return this.http.delete<void>(this.url(`/me/devices/${encodeURIComponent(token)}`)); }
  shareLocation(lat: number, lng: number, truckId?: string): Observable<void> {
    return this.http.post<void>(this.url('/me/location'), { lat, lng, truckId: truckId ?? null });
  }

  // Catalogues
  truckTypes(): Observable<CodeName[]> { return this.http.get<CodeName[]>(this.url('/truck-types')); }
  cargoTypes(): Observable<CodeName[]> { return this.http.get<CodeName[]>(this.url('/cargo-types')); }
  payoutBanks(): Observable<PayoutBank[]> { return this.http.get<PayoutBank[]>(this.url('/payout-banks')); }

  // Carriers
  createCarrier(req: CreateCarrierRequest): Observable<IdResponse> { return this.http.post<IdResponse>(this.url('/carriers'), req); }
  myCarrier(): Observable<CarrierView> { return this.http.get<CarrierView>(this.url('/carriers/me')); }
  myTrucks(): Observable<TruckView[]> { return this.http.get<TruckView[]>(this.url('/carriers/me/trucks')); }
  addTruck(req: AddTruckRequest): Observable<IdResponse> { return this.http.post<IdResponse>(this.url('/carriers/me/trucks'), req); }
  inviteDriver(phone: string, canBid: boolean): Observable<IdResponse> { return this.http.post<IdResponse>(this.url('/carriers/me/invitations'), { phone, canBid }); }
  setCanBid(userId: string, canBid: boolean): Observable<void> { return this.http.patch<void>(this.url(`/carriers/me/members/${userId}`), { canBid }); }
  removeMember(userId: string): Observable<void> { return this.http.delete<void>(this.url(`/carriers/me/members/${userId}`)); }
  myInvitations(): Observable<Invitation[]> { return this.http.get<Invitation[]>(this.url('/invitations/mine')); }
  acceptInvitation(id: string): Observable<void> { return this.http.post<void>(this.url(`/invitations/${id}/accept`), null); }
  carrierBids(status?: 'active' | 'won' | 'closed'): Observable<CarrierBidItem[]> {
    return this.http.get<CarrierBidItem[]>(this.url('/carriers/me/bids'), { params: ApiService.params({ status }) });
  }

  // Verification
  uploadDocument(form: FormData): Observable<IdResponse> { return this.http.post<IdResponse>(this.url('/documents'), form); }
  myDocuments(): Observable<DocumentItem[]> { return this.http.get<DocumentItem[]>(this.url('/documents/me')); }
  eligibility(truckId: string, driverUserId: string, loadId?: string): Observable<Eligibility> {
    return this.http.get<Eligibility>(this.url('/me/eligibility'), { params: ApiService.params({ truckId, driverUserId, loadId }) });
  }
  requestPayoutOtp(): Observable<void> { return this.http.post<void>(this.url('/carriers/me/payout-account/otp'), null); }
  submitPayoutAccount(req: PayoutAccountRequest): Observable<IdResponse> { return this.http.post<IdResponse>(this.url('/carriers/me/payout-account'), req); }
  payoutAccounts(): Observable<PayoutAccountItem[]> { return this.http.get<PayoutAccountItem[]>(this.url('/carriers/me/payout-account')); }

  // Loads
  postLoad(req: PostLoadRequest): Observable<IdResponse> { return this.http.post<IdResponse>(this.url('/loads'), req); }
  updateLoad(id: string, req: UpdateLoadRequest): Observable<void> { return this.http.patch<void>(this.url(`/loads/${id}`), req); }
  cancelLoad(id: string): Observable<void> { return this.http.post<void>(this.url(`/loads/${id}/cancel`), null); }
  addLoadPhoto(id: string, form: FormData): Observable<void> { return this.http.post<void>(this.url(`/loads/${id}/photos`), form); }
  load(id: string): Observable<LoadView> { return this.http.get<LoadView>(this.url(`/loads/${id}`)); }
  myLoads(): Observable<LoadView[]> { return this.http.get<LoadView[]>(this.url('/loads/mine')); }
  nearby(q: NearbyQuery): Observable<NearbyResult> {
    return this.http.get<NearbyResult>(this.url('/loads/nearby'), { params: ApiService.params(q) });
  }

  // Bids
  bidQuote(loadId: string, amount: number): Observable<PayoutBreakdown> {
    return this.http.get<PayoutBreakdown>(this.url(`/loads/${loadId}/bid-quote`), { params: ApiService.params({ amount }) });
  }
  placeBid(loadId: string, req: PlaceBidRequest): Observable<IdResponse> { return this.http.put<IdResponse>(this.url(`/loads/${loadId}/my-bid`), req); }
  withdrawBid(loadId: string): Observable<void> { return this.http.delete<void>(this.url(`/loads/${loadId}/my-bid`)); }
  myBid(loadId: string): Observable<BidView> { return this.http.get<BidView>(this.url(`/loads/${loadId}/my-bid`)); }
  bidsForLoad(loadId: string, sort: 'price' | 'completed' = 'price'): Observable<BidView[]> {
    return this.http.get<BidView[]>(this.url(`/loads/${loadId}/bids`), { params: ApiService.params({ sort }) });
  }

  // Award, payment, delivery, disputes
  award(loadId: string, bidId: string): Observable<CheckoutSession> { return this.http.post<CheckoutSession>(this.url(`/loads/${loadId}/award`), { bidId }); }
  verifyPayment(loadId: string): Observable<PaymentCheck> { return this.http.post<PaymentCheck>(this.url(`/loads/${loadId}/payment/verify`), null); }
  contacts(loadId: string): Observable<Contacts> { return this.http.get<Contacts>(this.url(`/loads/${loadId}/contacts`)); }
  pickup(loadId: string, lat: number, lng: number): Observable<void> { return this.http.post<void>(this.url(`/loads/${loadId}/pickup`), { lat, lng }); }
  deliver(loadId: string, form: FormData): Observable<void> { return this.http.post<void>(this.url(`/loads/${loadId}/deliver`), form); }
  delivery(loadId: string): Observable<DeliveryCheckpoint[]> { return this.http.get<DeliveryCheckpoint[]>(this.url(`/loads/${loadId}/delivery`)); }
  confirmDelivery(loadId: string): Observable<void> { return this.http.post<void>(this.url(`/loads/${loadId}/confirm-delivery`), null); }
  openDispute(loadId: string, form: FormData): Observable<IdResponse> { return this.http.post<IdResponse>(this.url(`/loads/${loadId}/disputes`), form); }
  disputes(loadId: string): Observable<DisputeItem[]> { return this.http.get<DisputeItem[]>(this.url(`/loads/${loadId}/disputes`)); }
}
