import { expect, test } from '@playwright/test';

import { api, API, newPhone, signInViaApi, tinyJpegFile, tokenFromPage, verifyCarrier } from './helpers/api';
import { signIn } from './helpers/ui';

// A driver at a drop-off with no signal: the proof is kept on the phone and sent, with its original time, once back online.
test('carrierOffline_delivery_isQueued_andSentWhenOnline', async ({ browser }) => {
  const carrierPhone = newPhone();
  const ctx = await browser.newContext({ geolocation: { latitude: 14.277, longitude: 39.462 }, permissions: ['geolocation'] });
  const page = await ctx.newPage();

  // Set-up through the API: a verified owner-driver, a paid award, picked up.
  await signIn(page, carrierPhone);
  const carrierToken = await tokenFromPage(page);
  const me = await api.get<{ userId: string }>('/me', carrierToken);
  await api.post('/carriers', carrierToken, { name: 'Offline Transport', isCompany: false, ownerAlsoDrives: true });
  const truck = await api.post<{ id: string }>('/carriers/me/trucks', carrierToken, { plateNumber: `3-OFF${Date.now() % 10000}`, truckTypeCode: 'flatbed', capacityTonnes: 8 });
  await verifyCarrier(carrierToken, carrierPhone);

  const shipper = await signInViaApi(newPhone());
  const start = new Date(Date.now() + 4 * 3_600_000);
  const load = await api.post<{ id: string }>('/loads', shipper.accessToken, {
    pickupLat: 13.4967, pickupLng: 39.4753, pickupLandmark: 'Offline pickup', dropoffLat: 14.277, dropoffLng: 39.462, dropoffLandmark: 'Adigrat',
    cargoTypeCode: 'cement', weightTonnes: 5, requiredTruckTypeCode: 'flatbed', pickupWindowStart: start.toISOString(),
    pickupWindowEnd: new Date(start.getTime() + 6 * 3_600_000).toISOString(), bidDeadline: new Date(start.getTime() - 2 * 3_600_000).toISOString(), publish: true,
  });
  const bid = await api.put<{ id: string }>(`/loads/${load.id}/my-bid`, carrierToken, { amount: 15000, truckId: truck.id, driverUserId: me.userId });
  const checkout = await api.post<{ txRef: string }>(`/loads/${load.id}/award`, shipper.accessToken, { bidId: bid.id });
  await fetch(`${API}/dev/checkout/${checkout.txRef}/pay`, { method: 'POST', redirect: 'manual' });
  await api.post(`/loads/${load.id}/pickup`, carrierToken, { lat: 13.4967, lng: 39.4753 });

  // The delivery itself, in the app, with the connection gone.
  await page.goto(`/c/job/${load.id}/deliver`);
  // In the browser the screen's code comes from the dev server; on a phone it ships inside the app.
  await expect(page.getByRole('button', { name: 'Choose photo' })).toBeVisible();
  await ctx.setOffline(true);
  const chooser = page.waitForEvent('filechooser');
  await page.getByRole('button', { name: 'Choose photo' }).click();
  await (await chooser).setFiles(tinyJpegFile());
  await expect(page.locator('app-deliver .photos img')).toHaveCount(1);
  // If the location isn't available, the driver taps where they are (the app's fallback).
  if (await page.locator('app-deliver .map').isVisible()) await page.locator('app-deliver .map').click();
  const pressedAt = Date.now();
  await page.getByRole('button', { name: 'Send proof of delivery' }).click();
  await expect(page.getByText('Saved on your phone.', { exact: false })).toBeVisible();
  expect((await api.get<{ status: string }>(`/loads/${load.id}`, shipper.accessToken)).status).toBe('InTransit');

  await page.waitForTimeout(3000); // time passes before the signal returns
  await ctx.setOffline(false);

  await expect.poll(async () => (await api.get<{ status: string }>(`/loads/${load.id}`, shipper.accessToken)).status, { timeout: 30_000 }).toBe('Delivered');
  const proof = await api.get<{ kind: string; capturedAt: string; receivedAt: string }[]>(`/loads/${load.id}/delivery`, shipper.accessToken);
  const delivery = proof.find((p) => p.kind === 'Delivery')!;
  // Sent with the time the photo was taken, not when the upload finally went through.
  expect(new Date(delivery.capturedAt).getTime()).toBeLessThanOrEqual(pressedAt);
  expect(new Date(delivery.receivedAt).getTime()).toBeGreaterThan(new Date(delivery.capturedAt).getTime() + 2000);

  await ctx.close();
});
