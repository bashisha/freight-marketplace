import { CarrierView, DocumentItem, DocumentType, PayoutAccountItem } from '../../core/api/api.types';

export type CheckState = 'missing' | 'pending' | 'approved' | 'rejected';

export interface CheckItem {
  /** e.g. 'nationalId', 'truckInsurance:t1' */
  key: string;
  /** Translation key for the label. */
  label: string;
  /** Extra label text (e.g. the plate number). */
  detail?: string;
  state: CheckState;
  reason?: string | null;
  /** Where to fix it. */
  link: string[];
  queryParams?: Record<string, string>;
}

export interface ChecklistInput {
  userId: string | null;
  carrier: CarrierView;
  docs: DocumentItem[];
  payoutAccounts: PayoutAccountItem[];
  today: Date;
}

const NEEDS_EXPIRY: DocumentType[] = ['DriverLicense', 'TruckInsurance'];

/**
 * What still stands between this person (and, for owners, their carrier) and bidding — the same rules the API
 * applies in BidEligibility, presented as a to-do list. Documents come newest first from the API.
 */
export function buildChecklist(input: ChecklistInput): CheckItem[] {
  const { carrier, docs, payoutAccounts, today } = input;
  const me = carrier.members.find((m) => m.userId === input.userId);
  const isOwner = !!me?.isOwner;
  const todayIso = today.toISOString().slice(0, 10);

  const stateOf = (type: DocumentType, truckId: string | null = null): Pick<CheckItem, 'state' | 'reason'> => {
    const matching = docs.filter((d) => d.type === type && (truckId === null ? d.truckId === null : d.truckId === truckId));
    const valid = (d: DocumentItem) => !NEEDS_EXPIRY.includes(type) || (d.expiresOn !== null && d.expiresOn >= todayIso);
    if (matching.some((d) => d.status === 'Pending')) return { state: 'pending' };
    if (matching.some((d) => d.status === 'Approved' && valid(d))) return { state: 'approved' };
    const rejected = matching.find((d) => d.status === 'Rejected');
    if (rejected) return { state: 'rejected', reason: rejected.rejectReason };
    return { state: 'missing' };
  };
  const doc = (key: string, label: string, type: DocumentType, truckId: string | null = null, detail?: string): CheckItem => ({
    key, label, detail, ...stateOf(type, truckId), link: ['/c/documents'], queryParams: truckId ? { type, truckId } : { type },
  });

  const items: CheckItem[] = [doc('nationalId', 'checklist.nationalId', 'NationalId')];
  if (me?.isDriver) items.push(doc('driverLicense', 'checklist.driverLicense', 'DriverLicense'));
  if (!isOwner) return items;

  if (carrier.isCompany) items.push(doc('businessLicense', 'checklist.businessLicense', 'BusinessLicense'));
  if (carrier.trucks.length === 0) {
    items.push({ key: 'truck', label: 'checklist.truck', state: 'missing', link: ['/c/trucks'] });
  }
  for (const t of carrier.trucks) {
    items.push(doc(`truckRegistration:${t.id}`, 'checklist.truckRegistration', 'TruckRegistration', t.id, t.plateNumber));
    items.push(doc(`truckInsurance:${t.id}`, 'checklist.truckInsurance', 'TruckInsurance', t.id, t.plateNumber));
  }
  const payout: CheckState = payoutAccounts.some((a) => a.status === 'Approved') ? 'approved'
    : payoutAccounts.some((a) => a.status === 'Pending') ? 'pending'
    : payoutAccounts.some((a) => a.status === 'Rejected') ? 'rejected' : 'missing';
  items.push({
    key: 'payoutAccount', label: 'checklist.payoutAccount', state: payout, link: ['/c/payout'],
    reason: payout === 'rejected' ? payoutAccounts.find((a) => a.status === 'Rejected')?.rejectReason : undefined,
  });
  return items;
}
