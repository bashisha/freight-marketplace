// Direct API calls that set the scene (carriers, loads, payments, disputes) for what the staff test is about.
import { spawnSync } from 'node:child_process';
import { resolve } from 'node:path';
import { generateSync } from 'otplib';

export const API = 'http://localhost:5219';

let phoneCounter = Math.floor(Math.random() * 1_000_000);
export function newPhone(): string {
  phoneCounter = (phoneCounter + 1) % 100_000_000;
  return `+2519${String(phoneCounter).padStart(8, '0')}`;
}

async function call<T>(method: string, path: string, token?: string, body?: unknown): Promise<T> {
  const isForm = body instanceof FormData;
  const res = await fetch(`${API}${path}`, {
    method,
    redirect: 'manual', // the dev checkout redirects to the app's deep link
    headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(body && !isForm ? { 'Content-Type': 'application/json' } : {}) },
    body: body === undefined ? undefined : isForm ? body : JSON.stringify(body),
  });
  if (res.status >= 400) throw new Error(`${method} ${path} → ${res.status} ${await res.text()}`);
  const text = await res.text();
  return (text && res.headers.get('content-type')?.includes('json') ? JSON.parse(text) : undefined) as T;
}

export const api = {
  get: <T>(path: string, token?: string) => call<T>('GET', path, token),
  post: <T>(path: string, token?: string, body?: unknown) => call<T>('POST', path, token, body),
  put: <T>(path: string, token?: string, body?: unknown) => call<T>('PUT', path, token, body),
};

async function lastSmsCode(phone: string): Promise<string> {
  for (let i = 0; i < 20; i++) {
    const res = await fetch(`${API}/dev/last-sms?phone=${encodeURIComponent(phone)}`);
    if (res.ok) {
      const code = /\b\d{6}\b/.exec(((await res.json()) as { text: string }).text)?.[0];
      if (code) return code;
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`No SMS code for ${phone}`);
}

async function signIn(phone: string): Promise<{ accessToken: string; userId: string }> {
  await api.post('/auth/otp', undefined, { phone });
  return api.post('/auth/verify', undefined, { phone, code: await lastSmsCode(phone) });
}

export interface StaffLogin { email: string; password: string; totpKey: string }

/** The first Admin, made with the API's own `seed-admin` command, with two-step sign-in set up. */
export async function seedAdmin(): Promise<StaffLogin> {
  const email = `e2e-admin-${Date.now()}@example.test`;
  const run = spawnSync('dotnet', ['run', '--project', resolve('../api/src/Freight.Api'), '--no-launch-profile', '--no-build', '--', 'seed-admin', '--email', email], {
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', ConnectionStrings__Default: process.env['E2E_CONNECTION']!, Jobs__Enabled: 'false' },
    encoding: 'utf8',
  });
  const password = /One-time password: (\S+)/.exec(`${run.stdout}\n${run.stderr}`)?.[1];
  if (!password) throw new Error(`seed-admin printed no password:\n${run.stdout}\n${run.stderr}`);
  const { setupKey } = await api.post<{ setupKey: string }>('/staff/auth/totp/setup', undefined, { email, password });
  await api.post('/staff/auth/totp/confirm', undefined, { email, password, totpCode: code(setupKey) });
  return { email, password, totpKey: setupKey };
}

export const code = (secret: string) => generateSync({ secret });

export async function staffToken(login: StaffLogin): Promise<string> {
  return (await api.post<{ accessToken: string }>('/staff/auth/login', undefined, { email: login.email, password: login.password, totpCode: code(login.totpKey) })).accessToken;
}

const jpeg = () => new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0, 16, 0x4a, 0x46, 0x49, 0x46, 0, 1, 0xff, 0xd9])], { type: 'image/jpeg' });

async function upload(token: string, type: string, opts: { truckId?: string; expiresOn?: string } = {}): Promise<void> {
  const form = new FormData();
  form.append('type', type);
  if (opts.truckId) form.append('truckId', opts.truckId);
  if (opts.expiresOn) form.append('expiresOn', opts.expiresOn);
  form.append('file', jpeg(), 'doc.jpg');
  await api.post('/documents', token, form);
}

interface Owner { token: string; userId: string; phone: string; truckId: string; name: string }

/** An owner-driver with one flatbed, documents uploaded (pending until staff review them). */
export async function carrierWithPendingDocs(name: string): Promise<Owner> {
  const phone = newPhone();
  const { accessToken: token, userId } = await signIn(phone);
  await api.post('/carriers', token, { name, isCompany: false, ownerAlsoDrives: true });
  const truck = await api.post<{ id: string }>('/carriers/me/trucks', token, {
    plateNumber: `AA-3-${Math.floor(10000 + Math.random() * 89999)}`, truckTypeCode: 'flatbed', capacityTonnes: 10,
  });
  const inTwoYears = new Date(Date.now() + 2 * 365 * 86_400_000).toISOString().slice(0, 10);
  await upload(token, 'NationalId');
  await upload(token, 'DriverLicense', { expiresOn: inTwoYears });
  await upload(token, 'TruckRegistration', { truckId: truck.id });
  await upload(token, 'TruckInsurance', { truckId: truck.id, expiresOn: inTwoYears });
  return { token, userId, phone, truckId: truck.id, name };
}

/** A paid load whose shipper has opened a dispute. Approves everything waiting, so call it before seeding pending work. */
export async function disputedLoad(adminToken: string): Promise<{ disputeId: string; loadId: string }> {
  const owner = await carrierWithPendingDocs('E2E Kidane Trucking');
  await api.post('/carriers/me/payout-account/otp', owner.token);
  await api.post('/carriers/me/payout-account', owner.token, {
    kind: 'Telebirr', accountNumber: owner.phone, accountName: 'Kidane', otpCode: await lastSmsCode(owner.phone),
  });
  const queue = await api.get<{ documents: { id: string }[]; payoutAccounts: { id: string }[] }>('/admin/verification/queue', adminToken);
  for (const d of queue.documents) await api.post(`/admin/documents/${d.id}/approve`, adminToken);
  for (const a of queue.payoutAccounts) await api.post(`/admin/payout-accounts/${a.id}/approve`, adminToken);

  const shipper = await signIn(newPhone());
  const now = Date.now();
  const load = await api.post<{ id: string }>('/loads', shipper.accessToken, {
    pickupLat: 13.4967, pickupLng: 39.4753, pickupLandmark: 'Behind Mekelle bus station',
    dropoffLat: 14.277, dropoffLng: 39.462, dropoffLandmark: 'Adigrat grain market',
    cargoTypeCode: 'grain', weightTonnes: 6, requiredTruckTypeCode: 'flatbed',
    pickupWindowStart: new Date(now + 2 * 86_400_000).toISOString(), pickupWindowEnd: new Date(now + 2 * 86_400_000 + 6 * 3_600_000).toISOString(),
    targetPrice: null, bidDeadline: new Date(now + 86_400_000).toISOString(), notes: 'Bags of teff', publish: true,
  });
  const bid = await api.put<{ id: string }>(`/loads/${load.id}/my-bid`, owner.token, { amount: 20000, truckId: owner.truckId, driverUserId: owner.userId });
  const award = await api.post<{ txRef: string }>(`/loads/${load.id}/award`, shipper.accessToken, { bidId: bid.id });
  await api.post(`/dev/checkout/${award.txRef}/pay`);
  const form = new FormData();
  form.append('reason', 'not_picked_up');
  form.append('description', 'The driver never came to the pickup point.');
  const dispute = await api.post<{ id: string }>(`/loads/${load.id}/disputes`, shipper.accessToken, form);
  return { disputeId: dispute.id, loadId: load.id };
}
