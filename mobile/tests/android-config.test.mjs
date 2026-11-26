// Checks the native Android project keeps what the app relies on. Run: npm run test:android
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const manifest = () => readFileSync(new URL('../android/app/src/main/AndroidManifest.xml', import.meta.url), 'utf8');
const capConfig = () => readFileSync(new URL('../capacitor.config.ts', import.meta.url), 'utf8');

test('manifest_hasDeepLinkIntentFilter', () => {
  // Chapa checkout returns to et.freight.app://payment-return (Chapa:ReturnUrl in the API).
  const m = manifest();
  assert.match(m, /<data android:scheme="et\.freight\.app" android:host="payment-return"\s*\/>/);
  assert.match(m, /android\.intent\.action\.VIEW/);
  assert.match(m, /android\.intent\.category\.BROWSABLE/);
});

test('manifest_hasLocationCameraNotificationPermissions', () => {
  const m = manifest();
  for (const p of ['INTERNET', 'ACCESS_FINE_LOCATION', 'ACCESS_COARSE_LOCATION', 'CAMERA', 'POST_NOTIFICATIONS']) {
    assert.match(m, new RegExp(`android\.permission\.${p}"`), `missing ${p}`);
  }
});

test('capacitorConfig_appIdAndHttpsScheme', () => {
  const c = capConfig();
  assert.match(c, /appId:\s*'et\.freight\.app'/);
  assert.match(c, /androidScheme:\s*'https'/);
  assert.match(c, /webDir:\s*'www'/);
});
