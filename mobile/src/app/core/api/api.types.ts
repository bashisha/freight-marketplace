// Mirrors of the Freight API's request and response shapes (JSON is camelCase; enums are strings).
// Keep in step with api/src/Freight.Api. Dates are ISO strings.

export type LoadStatus =
  | 'Draft' | 'Open' | 'AwardedPaymentPending' | 'AwardedPaid' | 'InTransit' | 'Delivered'
  | 'Completed' | 'Cancelled' | 'Expired' | 'Disputed' | 'Refunded';
export type BidStatus = 'Active' | 'Withdrawn' | 'Awarded' | 'Lost';
export type DocumentType = 'NationalId' | 'DriverLicense' | 'TruckRegistration' | 'TruckInsurance' | 'BusinessLicense';
export type DocStatus = 'Pending' | 'Approved' | 'Rejected';
export type PayoutKind = 'Telebirr' | 'Bank';

export interface TokenPair { accessToken: string; refreshToken: string; userId: string; isNewUser: boolean }
export interface Me { userId: string; phone: string | null; displayName: string | null }

export interface MemberView { userId: string; phone: string | null; displayName: string | null; isOwner: boolean; isDriver: boolean; canBid: boolean }
export interface TruckView { id: string; plateNumber: string; truckTypeCode: string; capacityTonnes: number; lastLocationAt?: string | null }
export interface CarrierView { id: string; name: string; isCompany: boolean; members: MemberView[]; trucks: TruckView[] }
export interface CreateCarrierRequest { name: string; isCompany: boolean; ownerAlsoDrives: boolean }
export interface AddTruckRequest { plateNumber: string; truckTypeCode: string; capacityTonnes: number }
export interface CodeName { id: string; code: string; name: string }
export interface Invitation { id: string; carrierName: string; canBid: boolean }
export interface IdResponse { id: string }

export interface DocumentItem { id: string; type: DocumentType; status: DocStatus; rejectReason: string | null; expiresOn: string | null; truckId: string | null }
export interface Eligibility { ok: boolean; reasons: string[] }
export interface PayoutAccountItem {
  id: string; kind: PayoutKind; bankCode: string | null; accountNumber: string; accountName: string;
  status: DocStatus; rejectReason: string | null; activeFrom: string | null;
}
export interface PayoutAccountRequest { kind: PayoutKind; bankCode?: string | null; accountNumber: string; accountName: string; otpCode: string }
export interface PayoutBank { code: string; name: string }

export interface PostLoadRequest {
  pickupLat: number; pickupLng: number; pickupLandmark: string;
  dropoffLat: number; dropoffLng: number; dropoffLandmark: string;
  cargoTypeCode: string; cargoOther?: string | null; weightTonnes: number; requiredTruckTypeCode: string;
  pickupWindowStart: string; pickupWindowEnd: string; targetPrice?: number | null; bidDeadline: string;
  notes?: string | null; publish: boolean;
}
export interface UpdateLoadRequest { bidDeadline?: string | null; targetPrice?: number | null; notes?: string | null; publish?: boolean | null }
export interface LoadView {
  id: string; status: LoadStatus;
  pickupLat: number; pickupLng: number; pickupLandmark: string;
  dropoffLat: number; dropoffLng: number; dropoffLandmark: string;
  distanceKm: number; cargoTypeCode: string; cargoOther: string | null; weightTonnes: number; requiredTruckTypeCode: string;
  pickupWindowStart: string; pickupWindowEnd: string; targetPrice: number | null; bidDeadline: string; notes: string | null;
  photoCount: number; awardedBidId: string | null; createdAt: string;
  /** Live bids; only present for the shipper's own loads (GET /loads/mine). */
  bidCount?: number | null;
}

export interface NearbyQuery {
  lat?: number; lng?: number; radiusKm?: number; truckId?: string; pickupFrom?: string; pickupTo?: string;
  sort?: 'distance' | 'pickup' | 'price'; page?: number; pageSize?: number;
}
export interface NearbyItem {
  loadId: string; distanceToPickupKm: number; pickupLandmark: string; dropoffLandmark: string; distanceKm: number;
  cargo: string; cargoOther: string | null; weightTonnes: number; requiredTruckType: string;
  pickupWindowStart: string; pickupWindowEnd: string; targetPrice: number | null; bidDeadline: string;
  pickupLat: number; pickupLng: number; myBidAmount: number | null;
}
export interface NearbyResult { items: NearbyItem[]; lastUpdated: string }

export interface PlaceBidRequest { amount: number; truckId: string; driverUserId: string; note?: string | null }
export interface PayoutBreakdown { bid: number; commission: number; collectionFee: number; transferFee: number; payout: number }
export interface BidView {
  bidId: string; amount: number; note: string | null;
  truck: { type: string; capacityTonnes: number; plate: string };
  driver: { userId: string; displayName: string | null; verified: boolean; completedLoads: number };
  carrier: { id: string; name: string; completedLoads: number };
  createdAt: string; status: BidStatus;
}
export interface CarrierBidItem {
  bidId: string; loadId: string; amount: number; status: BidStatus; loadStatus: LoadStatus;
  pickupLandmark: string; dropoffLandmark: string; pickupWindowStart: string; bidDeadline: string;
  driverUserId: string; truckPlate: string;
}

export interface CheckoutSession { checkoutUrl: string; txRef: string }
/** POST /loads/{id}/payment/verify: the load's status, and while still unpaid the checkout to (re)open. */
export interface PaymentCheck { status: string; checkoutUrl?: string | null; txRef?: string | null }
export interface Person { name: string | null; phone: string | null }
export interface Contacts { shipper: Person[]; carrier: { name: string; owner: Person; driver: Person } }
export interface DeliveryCheckpoint { kind: 'Pickup' | 'Delivery'; lat: number; lng: number; capturedAt: string; receivedAt: string; photoUrls: string[] }
export interface DisputeItem {
  id: string; reason: string; description: string; status: 'Open' | 'Resolved'; outcome: string | null;
  resolutionNote: string | null; createdAt: string; resolvedAt: string | null;
}
