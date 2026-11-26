import { PostLoadRequest } from '../../core/api/api.types';
import { LatLng } from '../../core/device/location.service';

export interface PostLoadForm {
  pickup: LatLng | null;
  pickupLandmark: string;
  dropoff: LatLng | null;
  dropoffLandmark: string;
  cargoTypeCode: string;
  cargoOther: string;
  weightTonnes: number | null;
  requiredTruckTypeCode: string;
  windowStart: Date | null;
  windowEnd: Date | null;
  bidDeadline: Date | null;
  targetPrice: number | null;
  notes: string;
}

export type FormErrors = Partial<Record<keyof PostLoadForm, string>>;

export function emptyLoadForm(): PostLoadForm {
  return {
    pickup: null, pickupLandmark: '', dropoff: null, dropoffLandmark: '', cargoTypeCode: '', cargoOther: '',
    weightTonnes: null, requiredTruckTypeCode: '', windowStart: null, windowEnd: null, bidDeadline: null,
    targetPrice: null, notes: '',
  };
}

/** Same bounding box as the API: catches wrong pins and swapped coordinates before they leave the phone. */
const inEthiopia = (p: LatLng) => p.lat >= 3 && p.lat <= 15 && p.lng >= 33 && p.lng <= 48;

/** Mirrors the API's rules so users see problems before submitting. Values are translation keys. */
export function validateLoadForm(f: PostLoadForm, now: Date): FormErrors {
  const e: FormErrors = {};
  if (!f.pickup) e.pickup = 'postLoad.errors.pin';
  else if (!inEthiopia(f.pickup)) e.pickup = 'errors.location_outside_ethiopia';
  if (!f.dropoff) e.dropoff = 'postLoad.errors.pin';
  else if (!inEthiopia(f.dropoff)) e.dropoff = 'errors.location_outside_ethiopia';
  if (!f.pickupLandmark.trim()) e.pickupLandmark = 'postLoad.errors.landmark';
  if (!f.dropoffLandmark.trim()) e.dropoffLandmark = 'postLoad.errors.landmark';
  if (!f.cargoTypeCode) e.cargoTypeCode = 'postLoad.errors.required';
  if (f.cargoTypeCode === 'other' && !f.cargoOther.trim()) e.cargoOther = 'postLoad.errors.cargoOther';
  if (f.weightTonnes === null || f.weightTonnes <= 0 || f.weightTonnes > 100) e.weightTonnes = 'postLoad.errors.weight';
  if (!f.requiredTruckTypeCode) e.requiredTruckTypeCode = 'postLoad.errors.required';
  if (!f.windowStart) e.windowStart = 'postLoad.errors.required';
  if (!f.windowEnd) e.windowEnd = 'postLoad.errors.required';
  else if (f.windowStart && f.windowEnd <= f.windowStart) e.windowEnd = 'postLoad.errors.windowEnd';
  if (!f.bidDeadline) e.bidDeadline = 'postLoad.errors.required';
  else if (f.bidDeadline <= now) e.bidDeadline = 'postLoad.errors.deadlineInFuture';
  else if (f.windowStart && f.bidDeadline > f.windowStart) e.bidDeadline = 'postLoad.errors.deadlineBeforePickup';
  if (f.targetPrice !== null && f.targetPrice <= 0) e.targetPrice = 'postLoad.errors.price';
  return e;
}

export function toPostLoadRequest(f: PostLoadForm, publish: boolean): PostLoadRequest {
  return {
    pickupLat: f.pickup!.lat, pickupLng: f.pickup!.lng, pickupLandmark: f.pickupLandmark.trim(),
    dropoffLat: f.dropoff!.lat, dropoffLng: f.dropoff!.lng, dropoffLandmark: f.dropoffLandmark.trim(),
    cargoTypeCode: f.cargoTypeCode, cargoOther: f.cargoTypeCode === 'other' ? f.cargoOther.trim() : null,
    weightTonnes: f.weightTonnes!, requiredTruckTypeCode: f.requiredTruckTypeCode,
    pickupWindowStart: f.windowStart!.toISOString(), pickupWindowEnd: f.windowEnd!.toISOString(),
    targetPrice: f.targetPrice, bidDeadline: f.bidDeadline!.toISOString(), notes: f.notes.trim() || null, publish,
  };
}

/** Value for <input type="datetime-local"> in the phone's own time zone. */
export function toLocalInput(d: Date | null): string {
  if (!d) return '';
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

export function fromLocalInput(value: string): Date | null {
  if (!value) return null;
  const d = new Date(value);
  return isNaN(d.getTime()) ? null : d;
}
