import { expect, Page, test } from '@playwright/test';

import { carrierWithPendingDocs, code, disputedLoad, seedAdmin, staffToken } from './helpers/seed';

async function signIn(page: Page, email: string, password: string, totpKey: string): Promise<void> {
  await page.goto('/login');
  await page.locator('input[name="email"]').fill(email);
  await page.locator('input[name="password"]').fill(password);
  await page.locator('input[name="code"]').fill(code(totpKey));
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL(/\/queue$/);
}

async function resolveAsRefund(page: Page, note: string): Promise<void> {
  await page.getByRole('button', { name: 'Resolve…' }).click();
  const dialog = page.locator('mat-dialog-container');
  await dialog.locator('input[value="FullRefund"]').check();
  await dialog.locator('textarea[name="note"]').fill(note);
  await dialog.getByRole('button', { name: 'Continue' }).click();
  await expect(dialog).toContainText('Refund ETB 20,000.00');
  await dialog.getByRole('button', { name: 'Confirm' }).click();
}

test('adminCreatesSupport_supportVerifiesAndResolves_secondSessionSeesAlreadyHandled', async ({ browser }) => {
  // The scene: one paid load under dispute, and a new carrier whose documents wait in the queue.
  const admin = await seedAdmin();
  const { disputeId } = await disputedLoad(await staffToken(admin));
  await carrierWithPendingDocs('E2E Haile Transport');

  // The Admin signs in and adds a Support colleague; the setup link is shown once.
  const adminPage = await (await browser.newContext()).newPage();
  await signIn(adminPage, admin.email, admin.password, admin.totpKey);
  await adminPage.getByRole('link', { name: 'Staff' }).click();
  await adminPage.getByRole('button', { name: 'Add staff…' }).click();
  const add = adminPage.locator('mat-dialog-container');
  await add.locator('input[name="name"]').fill('Selam Tesfay');
  const supportEmail = `e2e-support-${Date.now()}@example.test`;
  await add.locator('input[name="email"]').fill(supportEmail);
  await add.locator('select[name="role"]').selectOption('Support');
  await add.getByRole('button', { name: 'Add' }).click();
  const setupUrl = (await adminPage.locator('mat-dialog-container .link code').textContent())!.trim();
  expect(setupUrl).toContain('/setup#');
  await adminPage.getByRole('button', { name: 'Done' }).click();
  await expect(adminPage.locator('tr.staff', { hasText: 'Selam Tesfay' })).toContainText('Setup not finished');

  // Selam opens the link in her own browser: password, authenticator, then signs in.
  const supportPage = await (await browser.newContext()).newPage();
  await supportPage.goto(setupUrl.replace(/^https?:\/\/[^/]+/, ''));
  const password = 'Selam-Strong-Pass-1!';
  await supportPage.locator('input[name="password"]').fill(password);
  await supportPage.locator('input[name="confirm"]').fill(password);
  await supportPage.getByRole('button', { name: 'Continue' }).click();
  await expect(supportPage.locator('img.qr')).toBeVisible();
  const key = (await supportPage.locator('.key code').textContent())!.trim();
  await supportPage.locator('input[name="code"]').fill(code(key));
  await supportPage.getByRole('button', { name: 'Finish setup' }).click();
  await expect(supportPage).toHaveURL(/\/login$/);
  await expect(supportPage.locator('input[name="email"]')).toHaveValue(supportEmail);
  await supportPage.locator('input[name="password"]').fill(password);
  await supportPage.locator('input[name="code"]').fill(code(key));
  await supportPage.getByRole('button', { name: 'Sign in' }).click();
  await expect(supportPage).toHaveURL(/\/queue$/);

  // Support sees no Admin areas, and is sent back from them.
  const nav = supportPage.locator('nav');
  await expect(nav).toContainText('Disputes');
  for (const hidden of ['Money', 'Audit', 'Settings', 'Staff']) await expect(nav).not.toContainText(hidden);
  await supportPage.goto('/settings');
  await expect(supportPage).toHaveURL(/\/queue$/);

  // Selam works through the new carrier's four documents.
  await expect(supportPage.getByRole('tab', { name: 'Documents (4)' })).toBeVisible();
  await supportPage.locator('tr.row').first().click();
  for (let i = 0; i < 4; i++) {
    await expect(supportPage.getByRole('button', { name: 'Approve' })).toBeEnabled();
    await supportPage.getByRole('button', { name: 'Approve' }).click();
  }
  await expect(supportPage).toHaveURL(/\/queue$/);
  await expect(supportPage.getByRole('tab', { name: 'Documents (0)' })).toBeVisible();

  // Both open the same dispute. Selam refunds; the Admin, a moment later, is told who already did.
  await supportPage.goto(`/disputes/${disputeId}`);
  await adminPage.goto(`/disputes/${disputeId}`);
  await expect(supportPage.getByText('The driver never came to the pickup point.')).toBeVisible();
  await expect(adminPage.getByRole('button', { name: 'Resolve…' })).toBeVisible();

  await resolveAsRefund(supportPage, 'Driver confirmed he never went. Full refund.');
  await expect(supportPage.locator('h1')).toContainText('Resolved');

  await resolveAsRefund(adminPage, 'Refund.');
  await expect(adminPage.getByText(/Already handled by Selam Tesfay at .* EAT\./)).toBeVisible();
  await expect(adminPage.locator('h1')).toContainText('Resolved');

  // The Admin sees Selam's decision in the audit log.
  await adminPage.getByRole('link', { name: 'Audit' }).click();
  await expect(adminPage.locator('tr.audit', { hasText: 'dispute.resolve' })).toContainText('Selam Tesfay');
});
