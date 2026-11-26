// Direct API calls for the parts of a journey the test isn't about (staff approvals, setup shortcuts).
import { spawnSync } from 'node:child_process';
import { resolve } from 'node:path';
import { Page } from '@playwright/test';
import { generateSync } from 'otplib';

export const API = 'http://localhost:5219';

let phoneCounter = Math.floor(Math.random() * 1_000_000);
/** A unique Ethio telecom number per call (fresh database each run, but unique within it too). */
export function newPhone(): string {
  phoneCounter = (phoneCounter + 1) % 100_000_000;
  return `+2519${String(phoneCounter).padStart(8, '0')}`;
}

async function call<T>(method: string, path: string, token?: string, body?: unknown): Promise<T> {
  const isForm = body instanceof FormData;
  const res = await fetch(`${API}${path}`, {
    method,
    headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(body && !isForm ? { 'Content-Type': 'application/json' } : {}) },
    body: body === undefined ? undefined : isForm ? body : JSON.stringify(body),
  });
  if (!res.ok) throw new Error(`${method} ${path} → ${res.status} ${await res.text()}`);
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}
export const api = {
  get: <T>(path: string, token?: string) => call<T>('GET', path, token),
  post: <T>(path: string, token?: string, body?: unknown) => call<T>('POST', path, token, body),
  put: <T>(path: string, token?: string, body?: unknown) => call<T>('PUT', path, token, body),
};

export async function lastSmsCode(phone: string): Promise<string> {
  for (let i = 0; i < 20; i++) {
    const res = await fetch(`${API}/dev/last-sms?phone=${encodeURIComponent(phone)}`);
    if (res.ok) {
      const { text } = (await res.json()) as { text: string };
      const code = /\b\d{6}\b/.exec(text)?.[0];
      if (code) return code;
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`No SMS code for ${phone}`);
}

export async function signInViaApi(phone: string): Promise<{ accessToken: string; userId: string }> {
  await api.post('/auth/otp', undefined, { phone });
  return api.post('/auth/verify', undefined, { phone, code: await lastSmsCode(phone) });
}

/** The access token the app stored for the signed-in user in this page. */
export async function tokenFromPage(page: Page): Promise<string> {
  const raw = await page.evaluate(() => localStorage.getItem('CapacitorStorage.session.tokens'));
  if (!raw) throw new Error('Not signed in in this page');
  return (JSON.parse(raw) as { accessToken: string }).accessToken;
}

let staffToken: string | null = null;
/** Creates the first admin with the API's own CLI command, sets up TOTP and signs in. Cached per run. */
export async function staff(): Promise<string> {
  if (staffToken) return staffToken;
  const email = `e2e-admin-${Date.now()}@example.test`;
  const run = spawnSync('dotnet', ['run', '--project', resolve('../api/src/Freight.Api'), '--no-launch-profile', '--no-build', '--', 'seed-admin', '--email', email], {
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', ConnectionStrings__Default: process.env['E2E_CONNECTION']!, Jobs__Enabled: 'false' },
    encoding: 'utf8',
  });
  const out = `${run.stdout}
${run.stderr}
(exit ${run.status}${run.error ? `, ${run.error.message}` : ''})`;
  const password = /One-time password: (\S+)/.exec(out)?.[1];
  if (!password) throw new Error(`seed-admin printed no password:\n${out}`);
  const { setupKey } = await api.post<{ setupKey: string }>('/staff/auth/totp/setup', undefined, { email, password });
  await api.post('/staff/auth/totp/confirm', undefined, { email, password, totpCode: generateSync({ secret: setupKey }) });
  const tokens = await api.post<{ accessToken: string }>('/staff/auth/login', undefined, { email, password, totpCode: generateSync({ secret: setupKey }) });
  staffToken = tokens.accessToken;
  return staffToken;
}

/** Approves everything waiting in the verification queue. */
export async function approveQueue(): Promise<void> {
  const token = await staff();
  const queue = await api.get<{ documents: { id: string }[]; payoutAccounts: { id: string }[] }>('/admin/verification/queue', token);
  for (const d of queue.documents) await api.post(`/admin/documents/${d.id}/approve`, token);
  for (const a of queue.payoutAccounts) await api.post(`/admin/payout-accounts/${a.id}/approve`, token);
}

const jpeg = () => new Blob([new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0, 16, 0x4a, 0x46, 0x49, 0x46, 0, 1, 0xff, 0xd9])], { type: 'image/jpeg' });

export async function uploadDocument(token: string, type: string, opts: { truckId?: string; expiresOn?: string } = {}): Promise<void> {
  const form = new FormData();
  form.append('type', type);
  if (opts.truckId) form.append('truckId', opts.truckId);
  if (opts.expiresOn) form.append('expiresOn', opts.expiresOn);
  form.append('file', jpeg(), 'doc.jpg');
  await api.post('/documents', token, form);
}

/** Everything an owner-driver with one truck needs to bid and be paid, uploaded and approved by staff. */
export async function verifyCarrier(token: string, ownerPhone: string): Promise<void> {
  const trucks = await api.get<{ id: string }[]>('/carriers/me/trucks', token);
  const inTwoYears = new Date(Date.now() + 2 * 365 * 86_400_000).toISOString().slice(0, 10);
  await uploadDocument(token, 'NationalId');
  await uploadDocument(token, 'DriverLicense', { expiresOn: inTwoYears });
  for (const t of trucks) {
    await uploadDocument(token, 'TruckRegistration', { truckId: t.id });
    await uploadDocument(token, 'TruckInsurance', { truckId: t.id, expiresOn: inTwoYears });
  }
  await api.post('/carriers/me/payout-account/otp', token);
  await api.post('/carriers/me/payout-account', token, {
    kind: 'Telebirr', accountNumber: ownerPhone, accountName: 'E2E Owner', otpCode: await lastSmsCode(ownerPhone),
  });
  await approveQueue();
}

export const tinyJpegFile = () => ({
  name: 'photo.jpg',
  mimeType: 'image/jpeg',
  // A real 1×1 JPEG so the browser can decode and resize it.
  buffer: Buffer.from(
    '/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAP//////////////////////////////////////////////////////////////////////////////////////wAALCAABAAEBAREA/8QAFAABAAAAAAAAAAAAAAAAAAAAA//EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8AN//Z',
    'base64',
  ),
});
