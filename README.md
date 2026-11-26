# Freight Marketplace (Tigray) — API and staff site

The .NET 9 Web API for the Phase 1 pilot: phone sign-in, carriers and verification, loads, nearby search,
private bidding, Chapa escrow payments, delivery proof, release and payout, disputes, notifications and the
admin API. Design: [docs/superpowers/specs/2026-11-25-freight-marketplace-design.md](docs/superpowers/specs/2026-11-25-freight-marketplace-design.md).
Build plan: [docs/superpowers/plans/2026-11-25-phase1-api.md](docs/superpowers/plans/2026-11-25-phase1-api.md).

The admin web app and the Ionic mobile app are separate plans (not built yet).

## Run locally (Windows)

Needs the .NET 9 SDK and SQL Server LocalDB (installed with Visual Studio).

```powershell
cd api
dotnet tool restore
dotnet run --project src/Freight.Api
```

The API listens on the URL printed at start-up (launch profile, e.g. http://localhost:5219), creates the
`freight_dev` LocalDB database and applies migrations. With no SMS or push provider configured, SMS codes and
notifications are written to the console log instead of being sent.

Create the first admin (prints a one-time password). Then sign in to the staff site (`admin/`, see below): the
first sign-in asks you to set up two-step sign-in with an authenticator app; change the password under Account.
Everyone else is added from the staff site's **Staff** page, which shows a one-time setup link to hand over.

```powershell
dotnet run --project src/Freight.Api -- seed-admin --email you@example.com
```

### Staff site (admin web app)

`admin/` is the staff website (Angular + Angular Material), for **Admin** (everything) and **Support**
(verification, disputes, look-ups). With the API running in Development:

```powershell
cd admin; npm install; npm start
```

Open http://localhost:4300. See `admin/README.md` for tests and deployment.

### Development fakes

`appsettings.Development.json` turns on `Dev:Fakes`. That works only when the environment is Development, so it never runs on a server set to Production. It replaces Chapa with a local checkout page (`/dev/checkout/{txRef}`, a "Pay" button, no real money) and keeps the last SMS per phone readable at `GET /dev/last-sms?phone=…`. This lets you demo the whole post → bid → award → pay → deliver flow, and run the mobile end-to-end tests, without Chapa or SMS accounts.

## Test

```powershell
cd api
dotnet test
```

Integration tests create and drop a throwaway LocalDB database per test class. External services (Chapa,
SMS, push, file storage, job scheduler) are replaced with fakes.

## Configuration

Put secrets in Azure Key Vault (set `KeyVault:Uri`; the app reads it with its managed identity) or in
environment variables (`Section__Key`). Never commit them.

| Key | What |
|---|---|
| `ConnectionStrings:Default` | SQL Server / Azure SQL connection string |
| `Jwt:Issuer`, `Jwt:Audience`, `Jwt:SigningKey` | Token settings; signing key ≥ 32 characters (startup fails without it) |
| `Chapa:SecretKey` | Chapa secret key (test key on staging) |
| `Chapa:WebhookSecret` | Webhook secret hash set in the Chapa dashboard; point the webhook at `POST /payments/chapa/webhook` |
| `Chapa:TelebirrBankCode` | Chapa's `bank_code` for telebirr — **look it up with `GET https://api.chapa.co/v1/banks`**; it isn't documented |
| `Chapa:ReturnUrl` | Where Chapa returns the shipper after checkout (app deep link) |
| `Chapa:Banks` | Banks and wallets a carrier can be paid out to: a list of `{ Code, Name }` using Chapa's bank codes (`GET https://api.chapa.co/v1/banks`). Served at `GET /payout-banks`; the API logs a warning at start-up when it's empty |
| `Sms:AfroMessage:Token`, `:IdentifierId`, `:SenderId` | AfroMessage SMS gateway; sender ID must be registered with the Ethiopian Communications Authority |
| `Push:Fcm:CredentialsJson` | Firebase service-account JSON for push notifications |
| `Files:Provider` | `Local` (disk, dev/on-prem) or `Blob` |
| `Files:BlobConnectionString`, `Files:BlobContainer` | Azure Blob Storage (account-key connection string, needed to sign read links) |
| `Admin:Origin` | Staff site address(es), comma-separated: allowed for CORS, and the first one is used in staff setup links (`<origin>/setup#…`) |
| `Cors:Origins` | Other allowed origins, comma-separated. Production ships `https://localhost`, which is the Android app's WebView origin; add others only if you need them |
| `Jobs:Enabled` | Run the Hangfire job server (payment timeouts, auto-release, payout retries, load expiry). Dashboard: `/hangfire` (Admin only) |
| `Database:MigrateOnStartup` | Apply migrations at start-up (fine for a single instance; use a migration bundle when scaling out) |
| `Notifications:Culture` | `ti` (default) or `en` |

Business settings (commission, fees, search radius, auto-release hours, payment timeout, award grace period,
payout-account hold) are edited by admins at `PUT /admin/settings`.

## Deploy (Azure)

Docker isn't installed on the development machine, so the image is built in CI or by Azure:

```powershell
az acr build --registry <registry> --image freight-api:latest ./api
```

Run it on Azure Container Apps (or App Service for containers) with port 8080, a liveness/readiness probe on
`GET /health`, Azure SQL, Blob Storage and Key Vault. Serve the staff site (`admin/dist/admin/browser`) from Azure Static Web
Apps on its own address, set `Admin:Origin` to it, and add a CORS rule on the Blob Storage account allowing `GET`
from that address so document and evidence photos preview inline (without it, staff open them in a new tab). To run in an Ethiopian data centre instead, use the same
image with self-hosted SQL Server and `Files:Provider=Local` on a persistent volume.

## Before going live

- Staff site: set the production API address, map tile provider and storage host in
  `admin/src/environments/environment.prod.ts` and `admin/public/staticwebapp.config.json` (see `admin/README.md`).

- Legal: confirm with Ethiopian counsel whether personal data must stay in Ethiopia (2024 data protection law).
  The escrow licence is settled: the owner confirms the platform holds it.
- Chapa: confirm in writing that the merchant balance isn't auto-settled to the bank on a schedule and that
  holding funds for days then paying carriers via Transfers is allowed; open the merchant account and set fee rates.
- Copy: supply Tigrinya text in `api/src/Freight.Api/Modules/Notifications/notification-templates.ti.json` and for
  the sign-in SMS (`OtpService`).
