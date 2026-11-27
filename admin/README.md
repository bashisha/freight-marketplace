# Freight staff (admin web app)

Angular + Angular Material site for Freight staff: verification queue, disputes, look-ups, money, audit, settings
and staff accounts. Two roles: **Admin** (everything) and **Support** (verification, disputes, look-ups). The API
enforces the roles; this app only hides what a role can't use.

## Run locally

1. Start the API in Development (it allows this site's origin `http://localhost:4300` and turns on the dev fakes):
   `dotnet run --project ../api/src/Freight.Api`
2. Create the first Admin once: `dotnet run --project ../api/src/Freight.Api -- seed-admin --email you@example.com`
   (prints a one-time password; sign in, set up the authenticator, then change the password under Account).
3. `npm install`, then `npm start` and open http://localhost:4300.

Everyone else is added from **Staff → Add staff**, which shows a one-time setup link (valid 24 hours) to hand over.

## Tests

- `npm run test:unit` — unit tests (Vitest).
- `npm run test:e2e` — Playwright against a real API with a fresh database (see `playwright.config.ts`).

## Sessions on shared office PCs

The access token is kept in memory and the refresh token in `sessionStorage`: closing the tab or browser signs the
person out. 30 minutes without mouse or keyboard use also signs them out. Disabling a staff member takes effect on
their next request.

## Deploy

Build with `npm run build` and serve `dist/admin/browser` as a static site, for example on Azure Static Web Apps.
`public/staticwebapp.config.json` (copied into the build) sets the SPA fallback and security headers. Before going
live, set in `src/environments/environment.prod.ts` and in that file's Content-Security-Policy:

- the production API address (`apiBaseUrl` and `connect-src`);
- the map tile provider (`mapTileUrl` and `img-src`) — the default OpenStreetMap tiles are not for production use;
- the file storage host used for document and evidence links (`img-src`, `frame-src`).

Set the API's `Admin:Origin` to this site's address. Add a CORS rule on the Blob Storage account allowing `GET` from this site's address so
document and evidence photos preview inline; without it the site falls back to an "Open the file" link.
