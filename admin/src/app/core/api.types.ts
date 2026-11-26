/** Shapes returned by the staff API (`/staff/*`, `/admin/*`). Dates are ISO strings. */
export type StaffRole = 'Admin' | 'Support';

export interface TokenPair { accessToken: string; refreshToken: string; userId: string }
export interface StaffMe { id: string; email: string; name: string; role: StaffRole }
export interface Paged<T> { items: T[]; total: number }
export interface Link { url: string }

// Verification
export interface QueueDocument {
  id: string; type: string; ownerUserId: string; ownerPhone: string | null; ownerName: string | null;
  carrierName: string | null; truckPlate: string | null; expiresOn: string | null; createdAt: string;
}
export interface QueuePayoutAccount {
  id: string; carrierName: string; ownerName: string | null; ownerPhone: string | null;
  kind: string; bankCode: string | null; accountNumber: string; accountName: string; createdAt: string;
}
export interface VerificationQueue {
  documents: QueueDocument[]; payoutAccounts: QueuePayoutAccount[]; documentsTotal: number; payoutAccountsTotal: number;
}

// Disputes
export interface DisputeRow {
  id: string; loadId: string; reason: string; description: string; openedByUserId: string; status: string;
  outcome: string | null; statusBefore: string; photos: number; createdAt: string; resolvedAt: string | null;
}
export interface Person { id: string; name: string | null; phone: string | null }
export interface LoadView {
  id: string; status: string; pickupLandmark: string; dropoffLandmark: string; pickupLat: number; pickupLng: number;
  dropoffLat: number; dropoffLng: number; weightTonnes: number; distanceKm: number; cargoTypeCode: string;
  requiredTruckTypeCode: string; pickupWindowStart: string; pickupWindowEnd: string; bidDeadline: string;
  targetPrice: number | null; [key: string]: unknown;
}
export interface Checkpoint { kind: 'Pickup' | 'Delivery'; lat: number; lng: number; capturedAt: string; photoCount?: number; photos?: number }
export interface DisputeDetail {
  dispute: {
    id: string; reason: string; description: string; status: string; outcome: string | null; statusBefore: string;
    resolutionNote: string | null; createdAt: string; resolvedAt: string | null; photoCount: number; openedBy: Person | null;
  };
  load: LoadView;
  timeline: { at: string; event: string }[];
  checkpoints: Checkpoint[];
  amounts: { held: number; releaseToCarrier: number; refundToShipper: number };
  shipper: Person | null;
  carrier: { id: string; name: string; ownerName: string | null; ownerPhone: string | null; driverName: string | null; driverPhone: string | null } | null;
  dropoffDistanceKm: number | null;
}
export type DisputeOutcome = 'FullRelease' | 'FullRefund';
/** Resolved, but the release or refund never happened (a crash or provider error after the decision was saved). */
export interface UnfinishedDispute {
  id: string; loadId: string; outcome: DisputeOutcome; loadStatus: string; resolvedAt: string; resolutionNote: string | null; moneyFinishedAt: string | null;
}

// Loads
export interface LoadRow {
  id: string; status: string; pickupLandmark: string; dropoffLandmark: string; weightTonnes: number; bidDeadline: string;
  createdAt: string; bidCount: number;
}
export interface AdminLoadDetail {
  load: LoadView;
  lockedRates: Record<string, number | null>;
  bids: { id: string; amount: number; status: string; note: string | null; carrier: string; truck: string; driverUserId: string; placedByUserId: string; createdAt: string }[];
  payments: { txRef: string; amount: number; status: string; providerRef: string | null; createdAt: string }[];
  ledger: { type: string; amount: number; externalRef: string | null; createdAt: string }[];
  payouts: Record<string, unknown>[];
  refunds: Record<string, unknown>[];
  disputes: Record<string, unknown>[];
  checkpoints: Checkpoint[];
}

// People
export interface UserRow {
  id: string; phone: string | null; email: string | null; displayName: string | null; isSuspended: boolean; accessBlocked: boolean;
  createdAt: string; carrierName: string | null; isOwner: boolean; isDriver: boolean;
}
export interface UserDetail {
  id: string; phone: string | null; email: string | null; name: string | null; isSuspended: boolean; accessBlocked: boolean; createdAt: string;
  carrierId: string | null; carrierName: string | null; isOwner: boolean; isDriver: boolean; canBid: boolean;
  documents: { id: string; type: string; status: string; expiresOn: string | null; truckId: string | null; createdAt: string }[];
  postedLoads: { id: string; status: string; pickupLandmark: string; dropoffLandmark: string; createdAt: string }[];
}
export interface CarrierRow {
  id: string; name: string; isCompany: boolean; isSuspended: boolean; ownerName: string | null; ownerPhone: string | null; truckCount: number; createdAt: string;
}
export interface CarrierDetail {
  id: string; name: string; isCompany: boolean; isSuspended: boolean; ownerUserId: string; createdAt: string;
  members: { userId: string; name: string | null; phone: string | null; isOwner: boolean; isDriver: boolean; canBid: boolean; isSuspended: boolean; accessBlocked: boolean }[];
  trucks: { id: string; plateNumber: string; truckType: string; capacityTonnes: number; isSuspended: boolean; lastLocationAt: string | null }[];
  documents: { id: string; type: string; status: string; expiresOn: string | null; ownerUserId: string; truckId: string | null; rejectReason: string | null; createdAt: string }[];
  payoutAccounts: { id: string; kind: string; bankCode: string | null; accountNumber: string; accountName: string; status: string; activeFrom: string | null; createdAt: string }[];
  recentBids: { id: string; loadId: string; amount: number; status: string; driverUserId: string; truckId: string; createdAt: string }[];
  recentLoads: { id: string; status: string; pickupLandmark: string; dropoffLandmark: string; amount: number; createdAt: string }[];
}
export interface ActiveJob { loadId: string; status: string; pickupLandmark: string; dropoffLandmark: string; role: string }

// Money
export interface PayoutRow {
  id: string; loadId: string; carrier: string; amount: number; status: string; attempts: number; lastError: string | null;
  nextAttemptAt: string | null; sentAt: string | null; createdAt: string;
}
export interface RefundRow { id: string; loadId: string; amount: number; status: string; txRef: string; lastError: string | null; note: string | null; createdAt: string }
export interface OrphanRow { id: string; txRef: string; amount: number; reason: string; loadId: string | null; createdAt: string }

// Audit, settings, types, staff
export interface AuditRow {
  id: string; actorUserId: string | null; actorName: string | null; action: string; entityType: string; entityId: string; detailsJson: string | null; createdAt: string;
}
export interface AuditFilter { entityType?: string; entityId?: string; actor?: string; from?: string; to?: string; page?: number; pageSize?: number }
export type PlatformSettings = Record<string, number>;
export interface TypeRow { id: string; code: string; name: string; isRetired: boolean }
export interface StaffRow { id: string; email: string; name: string; role: StaffRole; status: 'Active' | 'Disabled' | 'SetupPending'; lastSignInAt: string | null }
