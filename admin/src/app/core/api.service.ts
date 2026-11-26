import { HttpClient, HttpParams, HttpResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';

import { environment } from '../../environments/environment';
import {
  ActiveJob, AdminLoadDetail, AuditFilter, AuditRow, CarrierDetail, CarrierRow, DisputeDetail, DisputeOutcome, DisputeRow, Link,
  LoadRow, OrphanRow, Paged, PayoutRow, PlatformSettings, RefundRow, StaffMe, StaffRole, StaffRow, TypeRow, UnfinishedDispute, UserDetail, UserRow,
  VerificationQueue,
} from './api.types';

export interface PageQuery { page?: number; pageSize?: number }

/** One method per staff endpoint. Errors arrive as ApiError (see error.interceptor). */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = environment.apiBaseUrl;

  private url(path: string): string {
    return `${this.base}${path}`;
  }

  private static params(values: object): HttpParams {
    let p = new HttpParams();
    for (const [k, v] of Object.entries(values)) if (v !== undefined && v !== null && v !== '') p = p.set(k, String(v));
    return p;
  }

  /** Paged lists: items in the body, the total in X-Total-Count. */
  private paged<T>(path: string, query: object): Observable<Paged<T>> {
    return this.http.get<T[]>(this.url(path), { params: ApiService.params(query), observe: 'response' }).pipe(
      map((res: HttpResponse<T[]>) => ({ items: res.body ?? [], total: Number(res.headers.get('X-Total-Count') ?? res.body?.length ?? 0) })),
    );
  }

  // Staff self
  me(): Observable<StaffMe> { return this.http.get<StaffMe>(this.url('/staff/me')); }
  setupPassword(token: string, password: string): Observable<{ email: string }> {
    return this.http.post<{ email: string }>(this.url('/staff/auth/setup'), { token, password });
  }
  totpSetup(email: string, password: string): Observable<{ setupKey: string; otpAuthUri: string }> {
    return this.http.post<{ setupKey: string; otpAuthUri: string }>(this.url('/staff/auth/totp/setup'), { email, password });
  }
  totpConfirm(email: string, password: string, totpCode: string): Observable<void> {
    return this.http.post<void>(this.url('/staff/auth/totp/confirm'), { email, password, totpCode });
  }
  changePassword(currentPassword: string, newPassword: string): Observable<void> {
    return this.http.post<void>(this.url('/staff/auth/password'), { currentPassword, newPassword });
  }

  // Verification
  verificationQueue(type?: string): Observable<VerificationQueue> {
    return this.http.get<VerificationQueue>(this.url('/admin/verification/queue'), { params: ApiService.params({ type }) });
  }
  documentFile(id: string): Observable<Link> { return this.http.get<Link>(this.url(`/admin/documents/${id}/file`)); }
  approveDocument(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/documents/${id}/approve`), null); }
  rejectDocument(id: string, reason: string): Observable<void> { return this.http.post<void>(this.url(`/admin/documents/${id}/reject`), { reason }); }
  approvePayoutAccount(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/payout-accounts/${id}/approve`), null); }
  rejectPayoutAccount(id: string, reason: string): Observable<void> {
    return this.http.post<void>(this.url(`/admin/payout-accounts/${id}/reject`), { reason });
  }

  // Disputes
  disputes(status = 'Open', q: PageQuery = {}): Observable<Paged<DisputeRow>> { return this.paged<DisputeRow>('/admin/disputes', { status, ...q }); }
  dispute(id: string): Observable<DisputeDetail> { return this.http.get<DisputeDetail>(this.url(`/admin/disputes/${id}`)); }
  disputePhoto(id: string, index: number): Observable<Link> { return this.http.get<Link>(this.url(`/admin/disputes/${id}/photos/${index}`)); }
  checkpointPhoto(loadId: string, kind: string, index: number): Observable<Link> {
    return this.http.get<Link>(this.url(`/admin/loads/${loadId}/checkpoints/${kind}/photos/${index}`));
  }
  unfinishedDisputes(): Observable<UnfinishedDispute[]> { return this.http.get<UnfinishedDispute[]>(this.url('/admin/disputes/unfinished')); }
  finishDispute(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/disputes/${id}/finish`), null); }
  resolveDispute(id: string, outcome: DisputeOutcome, note: string): Observable<void> {
    return this.http.post<void>(this.url(`/admin/disputes/${id}/resolve`), { outcome, note });
  }

  // Loads and people
  loads(query: { status?: string; query?: string } & PageQuery = {}): Observable<Paged<LoadRow>> { return this.paged<LoadRow>('/admin/loads', query); }
  load(id: string): Observable<AdminLoadDetail> { return this.http.get<AdminLoadDetail>(this.url(`/admin/loads/${id}`)); }
  users(query = '', q: PageQuery = {}): Observable<Paged<UserRow>> { return this.paged<UserRow>('/admin/users', { query, ...q }); }
  user(id: string): Observable<UserDetail> { return this.http.get<UserDetail>(this.url(`/admin/users/${id}`)); }
  activeJobs(userId: string): Observable<ActiveJob[]> { return this.http.get<ActiveJob[]>(this.url(`/admin/users/${userId}/active-jobs`)); }
  carriers(query = '', q: PageQuery = {}): Observable<Paged<CarrierRow>> { return this.paged<CarrierRow>('/admin/carriers', { query, ...q }); }
  carrier(id: string): Observable<CarrierDetail> { return this.http.get<CarrierDetail>(this.url(`/admin/carriers/${id}`)); }

  // Suspension (Admin)
  suspendUser(id: string, reason: string): Observable<void> { return this.http.post<void>(this.url(`/admin/users/${id}/suspend`), { reason }); }
  unsuspendUser(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/users/${id}/unsuspend`), null); }
  lockOutUser(id: string, reason: string): Observable<void> { return this.http.post<void>(this.url(`/admin/users/${id}/lock-out`), { reason }); }
  unlockUser(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/users/${id}/unlock`), null); }
  suspendCarrier(id: string, reason: string): Observable<{ withdrawnBids: number }> {
    return this.http.post<{ withdrawnBids: number }>(this.url(`/admin/carriers/${id}/suspend`), { reason });
  }
  unsuspendCarrier(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/carriers/${id}/unsuspend`), null); }
  suspendTruck(id: string, reason: string): Observable<{ withdrawnBids: number }> {
    return this.http.post<{ withdrawnBids: number }>(this.url(`/admin/trucks/${id}/suspend`), { reason });
  }
  unsuspendTruck(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/trucks/${id}/unsuspend`), null); }

  // Money (retry, mark-done and orphans are Admin)
  payouts(status?: string, q: PageQuery = {}): Observable<Paged<PayoutRow>> { return this.paged<PayoutRow>('/admin/payouts', { status, ...q }); }
  retryPayout(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/payouts/${id}/retry`), null); }
  refunds(status?: string, q: PageQuery = {}): Observable<Paged<RefundRow>> { return this.paged<RefundRow>('/admin/refunds', { status, ...q }); }
  markRefundDone(id: string, note: string): Observable<void> { return this.http.post<void>(this.url(`/admin/refunds/${id}/mark-done`), { note }); }
  orphanedPayments(): Observable<OrphanRow[]> { return this.http.get<OrphanRow[]>(this.url('/admin/payments/orphaned')); }
  resolveOrphan(id: string, note: string): Observable<void> { return this.http.post<void>(this.url(`/admin/orphaned-payments/${id}/resolve`), { note }); }

  // Audit, settings, types, staff (Admin)
  audit(filter: AuditFilter = {}): Observable<Paged<AuditRow>> { return this.paged<AuditRow>('/admin/audit', filter); }
  settings(): Observable<PlatformSettings> { return this.http.get<PlatformSettings>(this.url('/admin/settings')); }
  saveSettings(s: PlatformSettings): Observable<void> { return this.http.put<void>(this.url('/admin/settings'), s); }
  truckTypes(): Observable<TypeRow[]> { return this.http.get<TypeRow[]>(this.url('/admin/truck-types')); }
  cargoTypes(): Observable<TypeRow[]> { return this.http.get<TypeRow[]>(this.url('/admin/cargo-types')); }
  addType(kind: 'truck' | 'cargo', code: string, name: string): Observable<{ id: string }> {
    return this.http.post<{ id: string }>(this.url(`/admin/${kind}-types`), { code, name });
  }
  updateType(kind: 'truck' | 'cargo', id: string, change: { name?: string; isRetired?: boolean }): Observable<void> {
    return this.http.patch<void>(this.url(`/admin/${kind}-types/${id}`), change);
  }
  staff(): Observable<StaffRow[]> { return this.http.get<StaffRow[]>(this.url('/admin/staff')); }
  addStaff(email: string, name: string, role: StaffRole): Observable<{ id: string; setupUrl: string }> {
    return this.http.post<{ id: string; setupUrl: string }>(this.url('/admin/staff'), { email, name, role });
  }
  changeRole(id: string, role: StaffRole): Observable<void> { return this.http.patch<void>(this.url(`/admin/staff/${id}`), { role }); }
  disableStaff(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/staff/${id}/disable`), null); }
  enableStaff(id: string): Observable<void> { return this.http.post<void>(this.url(`/admin/staff/${id}/enable`), null); }
  reset2fa(id: string): Observable<{ setupUrl: string }> { return this.http.post<{ setupUrl: string }>(this.url(`/admin/staff/${id}/reset-2fa`), null); }
}
