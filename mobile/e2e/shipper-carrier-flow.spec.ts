import { expect, test } from '@playwright/test';

import { newPhone, tinyJpegFile, tokenFromPage, verifyCarrier } from './helpers/api';
import { choose, confirmAlert, fillField, localInput, signIn } from './helpers/ui';

// The whole Phase 1 happy path through the app's own screens, with a shipper and a carrier on two phones.
test('shipperPostsLoad_carrierBids_shipperAwardsAndPays_carrierDelivers_shipperConfirms', async ({ browser }) => {
  const shipperCtx = await browser.newContext({ geolocation: { latitude: 13.4967, longitude: 39.4753 }, permissions: ['geolocation'] });
  const carrierCtx = await browser.newContext({ geolocation: { latitude: 13.4967, longitude: 39.4753 }, permissions: ['geolocation'] });
  const shipper = await shipperCtx.newPage();
  const carrier = await carrierCtx.newPage();
  const shipperPhone = newPhone();
  const carrierPhone = newPhone();
  const landmark = `E2E pickup ${Date.now()}`;

  await test.step('UI text loads with the Ge\'ez font', async () => {
    await shipper.goto('/auth/phone');
    await expect(shipper.getByText('Enter your mobile number')).toBeVisible();
    const font = await shipper.locator('ion-app').evaluate((el) => getComputedStyle(el).fontFamily);
    expect(font).toContain('Noto Sans Ethiopic');
  });

  await test.step('shipper posts a load', async () => {
    await signIn(shipper, shipperPhone);
    await shipper.getByRole('button', { name: 'I have goods to move' }).click();
    await expect(shipper).toHaveURL(/\/s\/post/);
    await shipper.locator('.map').first().click(); // pin at the map's centre: Mekelle
    await fillField(shipper, 'Landmark', landmark);
    await shipper.getByRole('button', { name: 'Continue' }).click();
    await shipper.locator('.map').first().click({ position: { x: 60, y: 40 } });
    await fillField(shipper, 'Landmark', 'E2E drop-off');
    await shipper.getByRole('button', { name: 'Continue' }).click();
    await choose(shipper, 'Cargo', 'Grain');
    await fillField(shipper, 'Weight', '6');
    await choose(shipper, 'Truck type needed', 'Flatbed');
    await shipper.getByRole('button', { name: 'Continue' }).click();
    const start = new Date(Date.now() + 4 * 3_600_000);
    await fillField(shipper, 'Pickup from', localInput(start));
    await fillField(shipper, 'Pickup until', localInput(new Date(start.getTime() + 6 * 3_600_000)));
    await shipper.getByRole('button', { name: 'Post load' }).click();
    await expect(shipper).toHaveURL(/\/s\/load\//);
    await expect(shipper.getByText('Open for bids')).toBeVisible();
  });

  await test.step('carrier sets up, gets verified, finds the load and bids', async () => {
    await signIn(carrier, carrierPhone);
    await carrier.getByRole('button', { name: 'I own or drive a truck' }).click();
    await fillField(carrier, 'Business or owner name', 'E2E Transport');
    await carrier.getByRole('button', { name: 'Create' }).click();
    await expect(carrier.getByText('Your ID')).toBeVisible();
    await carrier.goto('/c/trucks');
    await fillField(carrier, 'Plate number', `3-E2E${Date.now() % 10000}`);
    await choose(carrier, 'Truck type needed', 'Flatbed');
    await fillField(carrier, 'Capacity', '8');
    await carrier.getByRole('button', { name: 'Add truck' }).click();
    await expect(carrier.locator('ion-item', { hasText: '8 t' })).toBeVisible();
    await verifyCarrier(await tokenFromPage(carrier), carrierPhone); // staff review happens in the admin panel

    await carrier.goto('/c/find');
    await carrier.locator('ion-card', { hasText: landmark }).click();
    await fillField(carrier, 'Your price (ETB)', '20000');
    await expect(carrier.getByText('You receive ETB 18,400 after fees.')).toBeVisible();
    await carrier.getByRole('button', { name: 'Place bid' }).click();
    await expect(carrier.getByText('Waiting for the shipper')).toBeVisible();
  });

  await test.step('shipper compares bids, awards and pays', async () => {
    await shipper.reload();
    await shipper.getByText('See bids', { exact: true }).click();
    await expect(shipper.getByText('E2E Transport')).toBeVisible();
    await expect(shipper.getByText('Verified')).toBeVisible();
    const checkout = shipper.waitForEvent('popup');
    await shipper.getByRole('button', { name: 'Choose this bid' }).click();
    await confirmAlert(shipper, 'Pay now');
    const pay = await checkout;
    await expect(pay.getByText('ETB 20,000')).toBeVisible();
    await pay.getByRole('button', { name: 'Pay' }).click().catch(() => undefined); // then redirects to the app's custom scheme
    await pay.close().catch(() => undefined);
    await shipper.getByRole('button', { name: "I've paid – check again" }).click();
    await expect(shipper.getByText('Paid – waiting for pickup')).toBeVisible();
    await expect(shipper.getByText(carrierPhone).first()).toBeVisible(); // owner and driver are the same person here
  });

  await test.step('carrier picks up and delivers with a photo', async () => {
    await carrier.goto('/c/bids');
    await carrier.locator('ion-segment-button[value="won"]').click();
    await carrier.locator('ion-item', { hasText: landmark }).click();
    await carrier.getByRole('button', { name: 'I picked up the load' }).click();
    await expect(carrier.getByText('On the way')).toBeVisible();
    await carrier.getByText('Deliver – take photos', { exact: true }).click();
    const chooser = carrier.waitForEvent('filechooser');
    await carrier.getByRole('button', { name: 'Choose photo' }).click();
    await (await chooser).setFiles(tinyJpegFile());
    await expect(carrier.locator('app-deliver .photos img')).toHaveCount(1);
    await carrier.getByRole('button', { name: 'Send proof of delivery' }).click();
    await expect(carrier.getByText('Waiting for the shipper to confirm', { exact: false })).toBeVisible();
  });

  await test.step('shipper confirms; carrier sees payment sent', async () => {
    await shipper.reload();
    await expect(shipper.getByText('Proof of delivery')).toBeVisible();
    await shipper.getByRole('button', { name: 'Confirm delivery' }).click();
    await confirmAlert(shipper, 'Yes');
    await expect(shipper.locator('app-status-chip', { hasText: 'Completed' })).toBeVisible();
    await carrier.reload();
    await expect(carrier.getByText('Completed. Your payment has been sent.')).toBeVisible();
  });

  await shipperCtx.close();
  await carrierCtx.close();
});
