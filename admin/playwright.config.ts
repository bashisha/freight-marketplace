import { defineConfig, devices } from '@playwright/test';

// One fresh database per run; workers inherit the env var from the main process.
process.env['E2E_DB'] ??= `freight_e2e_${Date.now()}`;
export const API_URL = 'http://localhost:5219';
const appURL = 'http://localhost:4300';
const connection = `Server=(localdb)\\MSSQLLocalDB;Database=${process.env['E2E_DB']};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True`;
process.env['E2E_CONNECTION'] = connection;

/**
 * End-to-end: the real API (Development + dev fakes: local Chapa checkout, readable SMS codes) on a fresh LocalDB
 * database, and this staff site served by Angular, driven in desktop Chrome.
 */
export default defineConfig({
  testDir: './e2e',
  globalTeardown: './e2e/global-teardown.ts',
  fullyParallel: false,
  workers: 1,
  timeout: 240_000,
  expect: { timeout: 15_000 },
  forbidOnly: !!process.env['CI'],
  retries: 0,
  reporter: 'list',
  use: { baseURL: appURL, trace: 'retain-on-failure', screenshot: 'only-on-failure', ...devices['Desktop Chrome'], viewport: { width: 1366, height: 900 } },
  webServer: [
    {
      command: 'dotnet run --project ../api/src/Freight.Api --no-launch-profile',
      url: `${API_URL}/health`,
      reuseExistingServer: false,
      timeout: 240_000,
      // The whole environment (LocalDB needs the Windows profile variables), plus the test settings.
      env: {
        ...(process.env as Record<string, string>),
        ASPNETCORE_ENVIRONMENT: 'Development',
        ASPNETCORE_URLS: API_URL,
        Dev__Fakes: 'true',
        Dev__PublicBaseUrl: API_URL,
        Jobs__Enabled: 'false',
        Database__MigrateOnStartup: 'true',
        ConnectionStrings__Default: connection,
      },
    },
    { command: 'npx ng serve --port 4300', url: appURL, reuseExistingServer: true, timeout: 240_000 },
  ],
});
