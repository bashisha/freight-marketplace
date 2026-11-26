import { expect, Page } from '@playwright/test';

import { lastSmsCode } from './api';

/** Signs in through the real screens, reading the SMS code from the API's dev SMS log. */
export async function signIn(page: Page, phone: string): Promise<void> {
  await page.goto('/auth/phone');
  await page.locator('app-phone ion-input input').fill(phone.replace('+251', '0'));
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page).toHaveURL(/\/auth\/code/);
  await page.locator('app-code ion-input input').fill(await lastSmsCode(phone));
  await expect(page).not.toHaveURL(/\/auth\//);
}

/** Opens an ion-select by its label and picks an option (works for action-sheet and alert interfaces). */
export async function choose(page: Page, label: string, option: string): Promise<void> {
  await page.locator('ion-select', { hasText: label }).last().click();
  const sheetButton = page.locator('ion-action-sheet button', { hasText: option });
  const alertOption = page.locator('ion-alert button', { hasText: option });
  await expect(sheetButton.or(alertOption).first()).toBeVisible();
  if (await sheetButton.count()) {
    await sheetButton.first().click();
  } else {
    await alertOption.first().click();
    await page.locator('ion-alert button', { hasText: 'OK' }).click();
  }
  await expect(page.locator('ion-action-sheet, ion-alert')).toHaveCount(0);
}

/** Types into an ion-input / ion-textarea found by its label and commits the value. */
export async function fillField(page: Page, label: string, value: string): Promise<void> {
  const field = page.locator('ion-input, ion-textarea').filter({ hasText: label }).last();
  const native = field.locator('input, textarea').first();
  await native.fill(value);
  await native.press('Tab');
}

export function localInput(d: Date): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

/** Answers an Ionic confirm dialog. */
export async function confirmAlert(page: Page, button: string): Promise<void> {
  await page.locator('ion-alert button', { hasText: button }).click();
}
