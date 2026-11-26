# Phase 1 Mobile App Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the Ionic + Angular + Capacitor Android app for the Phase 1 pilot. Shippers post loads, compare bids, award and pay through Chapa, and confirm delivery. Carriers onboard and get verified, find nearby loads, bid, and run awarded jobs through pickup and delivery with photos. It works on low-end Android over weak connections.

**Architecture:**
- **One app for every non-staff role.** After sign-in it shows the shipper area, the carrier area, or both with a switch, based on what the API says about the user.
- **Feature folders.** Each area has standalone pages and a signal-based service over a thin typed API client.
- **One interceptor stack.** It handles the bearer token, single-flight token refresh, and mapping API errors (`code`) to messages.
- **Device features through Capacitor plugins:** location, camera, push, browser, files, network.
- **Two kinds of local storage:**
  - a cached copy of the last nearby-loads list;
  - an outbox for delivery proof captured offline.

**Tech Stack:**
- **App:** Ionic 8 (standalone components), and whichever Angular version `ionic start` scaffolds (it must be one Ionic supports).
- **Device plugins:** Capacitor 7+ and its official plugins (Preferences, Geolocation, Camera, Browser, App, Network, Filesystem, PushNotifications).
- **Text and maps:** `@ngx-translate/core` + `@ngx-translate/http-loader` for UI text, Leaflet for map pins, Noto Sans Ethiopic for Ge'ez script.
- **Tests:** Vitest for unit tests (the Angular builder's unit-test target), Playwright for end-to-end tests against the real API.

**Spec:** `docs/superpowers/specs/2026-11-25-freight-marketplace-design.md` (§5–§7, §9, §10 Phase 1). API: `api/` (merged; plan `docs/superpowers/plans/2026-11-25-phase1-api.md`, decisions in `…-phase1-api-decisions.md`).

**This is plan 3 of 3 for Phase 1.** Plan 2 (admin web app) comes next.

## Global Constraints

- **Phase 1 scope:** Android only, Tigrinya only (`ti` default, English fallback; i18n wired from the start), phone + SMS code sign-in only.
- **Units:** money in ETB with no decimals shown when whole (`ETB 18,500`); distances in km; times in East Africa Time (UTC+3), shown in Ethiopian local time.
- **Search radius:** default 80 km. The app sends `radiusKm` only when the user changes it, and the API clamps it.
- **Bid privacy:** a carrier never sees another carrier's bid. Shipper bid lists come only from `GET /loads/{id}/bids`.
- **Every screen works with Ge'ez text.** No hard-coded user-facing strings: all text goes through translate keys in `src/assets/i18n/en.json`. `ti.json` exists and starts empty (the owner supplies Tigrinya). A missing key must show English, never the raw key.
- **Low-end Android:**
  - lazy-loaded routes;
  - JS bundle for first load ≤ 1 MB (gzipped ≤ 350 kB);
  - photos compressed to the longest side ≤ 1600 px and JPEG quality 70 before upload (the API limit is 10 MB);
  - touch targets ≥ 44 px.
- **Weak connections:**
  - every request has a 20 s timeout;
  - errors are shown in plain words with a retry;
  - the nearby list is cached;
  - delivery proof is queued offline with its original capture time.
- **API base URL and map tile URL come from `src/environments/*.ts`**, never inline.
- **Secrets:** none in the app. Tokens are stored with Capacitor Preferences (Phase 1; see Decisions).

## Review Focus

1. **Access token expires mid-session, with several requests in flight.** Exactly one refresh call is made, all requests retry once with the new token, and a failed refresh signs the user out once (no loop). → Task 2 test `parallel401s_triggerOneRefresh_thenRetry`.
2. **Connection drops while submitting delivery proof.** The proof (photos, GPS, capture time) is saved to the outbox and sent automatically when back online with the original `capturedAt`. The driver sees "saved, will send when online". → Task 9 test `deliver_offline_queuesAndSendsWithOriginalCapturedAt`.
3. **The shipper returns from Chapa checkout, or the app was killed and reopened while a payment was pending.** The app calls `POST /loads/{id}/payment/verify` and shows the real status. It never awards twice. → Task 6 tests `paymentReturn_verifiesAndShowsPaid` and `reopenWithPendingPayment_verifiesOnStart`.
4. **A translation key is missing in Tigrinya.** English shows instead of the raw key. → Task 1 test `missingTiKey_fallsBackToEnglish`.
5. **GPS permission is denied or the location times out.** The carrier can pick a place on the map or use a truck's last location, and search still works. → Task 8 test `gpsDenied_offersMapPick_andSearchUsesPickedPoint`.

## Decisions made in this plan (not in the spec)

- **One app with role areas,** not separate shipper/driver apps. A user who is both can switch areas from the profile tab.
- **Maps:** Leaflet with OpenStreetMap-style tiles from a configurable URL. OSM's public tile servers aren't for production apps, so production needs a tile provider (e.g. MapTiler or Stadia) set in the environment file.
- **Tokens in Capacitor Preferences** (Android app-private storage) for Phase 1. Moving to an encrypted secure-storage plugin is a Phase 2 item.
- **Dev-only fakes in the API** (Task 0), enabled only when `ASPNETCORE_ENVIRONMENT=Development` and `Dev:Fakes=true`:
  - a page that reads back the last SMS code;
  - a fake Chapa checkout.

  These allow local demos and end-to-end tests without Chapa test keys. They are never registered in Production.
- **Chapa return:**
  - Checkout opens in the Capacitor Browser.
  - `Chapa:ReturnUrl` is a deep link `et.freight.app://payment-return`.
  - On `appUrlOpen` and on app resume, the app verifies any pending payment it remembers.
- **The Android application ID is `et.freight.app`** (placeholder until the owner picks a name).

---

## File Structure

```
freight-marketplace/
  api/                                   (Task 0 additions)
    src/Freight.Api/Modules/Bids/CarrierBidEndpoints.cs     GET /carriers/me/bids
    src/Freight.Api/Modules/Payments/PayoutBanks.cs         GET /payout-banks (from config Chapa:Banks)
    src/Freight.Api/Dev/DevEndpoints.cs, DevEscrowProvider.cs, CapturingSmsSender.cs
  mobile/
    capacitor.config.ts, ionic.config.json, angular.json, package.json, vitest setup
    playwright.config.ts, e2e/*.spec.ts
    android/                             (Task 11, generated by Capacitor)
    src/
      environments/environment.ts, environment.prod.ts
      assets/i18n/en.json, ti.json
      assets/fonts/NotoSansEthiopic-*.woff2
      theme/variables.scss, global.scss
      app/
        app.config.ts, app.routes.ts, app.component.ts
        core/
          api/api.types.ts            all request/response interfaces (mirror of API DTOs)
          api/api.service.ts          typed methods, one per endpoint used
          api/auth.interceptor.ts     bearer + single-flight refresh
          api/error.interceptor.ts    timeout + ProblemDetails → ApiError
          api/api-error.ts            ApiError { status, code, message, details }
          auth/session.service.ts     tokens, current user, sign out
          auth/auth.guard.ts
          i18n/i18n.ts                translate setup with en fallback
          device/location.service.ts  GPS with timeout/permission handling
          device/photo.service.ts     camera/file pick + compression
          device/network.service.ts   online signal
          device/push.service.ts      register, token → API, tap routing
          payments/payment-return.service.ts
          offline/outbox.service.ts   queued deliveries
          offline/cache.service.ts    keyed JSON cache in Preferences
          format/money.pipe.ts, km.pipe.ts, local-time.pipe.ts
          context/role.service.ts     which areas the user has, current area
        shared/
          map-picker/map-picker.component.ts
          error-banner/error-banner.component.ts
          status-chip/status-chip.component.ts
        features/
          auth/phone.page.ts, code.page.ts
          onboarding/welcome.page.ts (choose role / accept invitation), profile.page.ts
          shipper/ tabs, post-load.page.ts, my-loads.page.ts, load-detail.page.ts, bids.page.ts, dispute.page.ts
          carrier/ tabs, setup.page.ts, trucks.page.ts, documents.page.ts, drivers.page.ts, payout-account.page.ts,
                   find-loads.page.ts, load-for-carrier.page.ts, bid-sheet.component.ts, my-bids.page.ts,
                   job.page.ts (pickup/deliver), deliver.page.ts
```

**Conventions:**
- **Pages are standalone Ionic components.** Each feature service exposes `signal`s and async methods returning `Promise<T>`; the API client returns `Observable`s converted with `firstValueFrom`.
- **Tests sit next to the code** (`*.spec.ts`) and use `HttpTestingController` for the API client and services.
- **Page tests** cover behaviour: rendering states, calling the right service methods, navigation. They don't check pixels.

---

### Task 0: API additions the app needs

**Files:**
- Create: `api/src/Freight.Api/Modules/Bids/CarrierBidEndpoints.cs`, `Modules/Payments/PayoutBanks.cs`, `Dev/DevEndpoints.cs`, `Dev/DevEscrowProvider.cs`, `Dev/CapturingSmsSender.cs`
- Modify: `Program.cs` (CORS reads `Cors:Origins` in addition to `Admin:Origin`; dev registration), `appsettings.Development.json`, `README.md`
- Test: `api/tests/Freight.Api.IntegrationTests/Mobile/MobileSupportTests.cs`

**Interfaces:**
- Produces: `GET /carriers/me/bids?status=active|won|closed` returns `[{ bidId, loadId, amount, status, loadStatus, pickupLandmark, dropoffLandmark, pickupWindowStart, bidDeadline, driverUserId, truckPlate }]` for the caller's carrier.
  - `active` means bid Active.
  - `won` means bid Awarded and load in AwardedPaid / InTransit / Delivered / Disputed.
  - `closed` covers everything else.
  - Newest first, max 100.
  - Callers who aren't carrier members get 403.
- Produces: `GET /payout-banks` returns `[{ code, name }]` from config `Chapa:Banks` (array of `{Code, Name}`). It's anonymous. Telebirr is not in this list (it's its own kind).
- Produces (Development + `Dev:Fakes=true` only):
  - `CapturingSmsSender` replaces `ISmsSender`;
  - `GET /dev/last-sms?phone=` returns `{ text }`;
  - `DevEscrowProvider` replaces `IEscrowProvider`:
    - its checkout URL is `{api}/dev/checkout/{txRef}`, an HTML page with a "Pay" button;
    - the button posts to `/dev/checkout/{txRef}/pay`, which marks the payment paid and redirects to `Chapa:ReturnUrl`;
    - payouts and refunds always succeed;
    - verify reads from its in-memory state.
- Config: `Cors:Origins` (comma-separated; dev default `http://localhost:8100,https://localhost,capacitor://localhost`).

- [ ] **Step 1: Write failing tests:**
  - `CarrierBids_ListsOwnBidsByStatus` (active, then won after award+pay);
  - `CarrierBids_NonCarrier_403`;
  - `PayoutBanks_FromConfig`;
  - `DevEndpoints_NotMappedOutsideDevelopment` (`ApiFactory` runs as `Testing`, so `/dev/last-sms` returns 404);
  - `Cors_AllowsConfiguredMobileOrigin`.
- [ ] **Step 2:** Run `dotnet test api/Freight.sln`. Expected: the new tests FAIL.
- [ ] **Step 3:** Implement. Dev types are registered inside `if (app.Environment.IsDevelopment() && config.GetValue("Dev:Fakes", false))` and are only mapped in that branch.
- [ ] **Step 4:** Run `dotnet test api/Freight.sln`. Expected: all PASS.
- [ ] **Step 5:** Commit `feat(api): carrier bid list, payout banks, dev fakes and mobile CORS`.

### Task 1: Scaffold the app, i18n and theme

**Files:**
- Create: `mobile/` via `ionic start mobile blank --type=angular --capacitor --package-id=et.freight.app --no-git`
- Create: `src/app/core/i18n/i18n.ts`, `src/assets/i18n/en.json`, `ti.json`, `src/theme/*`, fonts, `src/environments/*`
- Test: `src/app/core/i18n/i18n.spec.ts`, `src/app/app.component.spec.ts`

**Interfaces:**
- Produces: `provideI18n()`, which sets default and current language `ti`, fallback `en`, loader `./assets/i18n/{lang}.json`, and a `MissingTranslationHandler` that returns the English value.
- Produces: `environment` with these values:

  | Key | Dev value |
  |---|---|
  | `apiBaseUrl` | `http://localhost:5219` |
  | `mapTileUrl` | `https://tile.openstreetmap.org/{z}/{x}/{y}.png` |
  | `mapAttribution` | (set per tile provider) |
  | `requestTimeoutMs` | `20000` |
  | `defaultCenter` | `{ lat: 13.4967, lng: 39.4753 }` (Mekelle) |

- Produces: the Ge'ez font loaded through `@font-face`; `--ion-font-family: 'Noto Sans Ethiopic', system-ui, sans-serif`.

- [ ] **Step 1:** Scaffold the app. Add `@ngx-translate/core`, `@ngx-translate/http-loader`, `leaflet` and the Capacitor plugins listed in Tech Stack. Configure Vitest through the Angular unit-test builder; if the scaffolded Angular version predates it, use `@analogjs/vitest-angular` instead and record a ruling. Add the `npm test` and `npm run e2e` scripts.
- [ ] **Step 2: Write failing tests:**
  - `missingTiKey_fallsBackToEnglish`: with `en.json` `{ "common.retry": "Try again" }` and an empty `ti.json`, `translate.instant('common.retry')` returns `'Try again'`;
  - `defaultLanguage_isTigrinya`;
  - `appRenders_withEthiopicFontVariable`.
- [ ] **Step 3:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 4:** Implement the i18n provider, theme and environment.
- [ ] **Step 5:** Run `npm test -- --run`. Expected: PASS. Run `npm run build`. Expected: success, with the initial bundle inside the budget (set `budgets` in `angular.json`: initial warning 900 kB, error 1 MB).
- [ ] **Step 6:** Commit `chore(mobile): scaffold Ionic app with i18n and Ethiopic theme`.

### Task 2: API client, errors and token refresh

**Files:**
- Create: `core/api/api.types.ts`, `api.service.ts`, `api-error.ts`, `auth.interceptor.ts`, `error.interceptor.ts`, `core/auth/session.service.ts` (token storage part)
- Test: `core/api/auth.interceptor.spec.ts`, `error.interceptor.spec.ts`, `api.service.spec.ts`

**Interfaces:**
- Produces: `api.types.ts` with interfaces mirroring the API exactly (camelCase), including:
  - `TokenPair`, `Me`, `CarrierView`, `MemberView`, `TruckView`, `TruckType`, `CargoType`, `Invitation`, `DocumentItem`, `Eligibility { ok; reasons: string[] }`;
  - `PayoutAccountItem`, `PayoutBank`;
  - `PostLoadRequest`, `LoadView`, `NearbyItem`, `NearbyResult`, `BidView`, `PlaceBidRequest`, `PayoutBreakdown`, `CarrierBidItem`;
  - `CheckoutSession`, `Contacts`, `DeliveryCheckpoint`, `DisputeItem`;
  - `type LoadStatus = 'Draft'|'Open'|'AwardedPaymentPending'|'AwardedPaid'|'InTransit'|'Delivered'|'Completed'|'Cancelled'|'Expired'|'Disputed'|'Refunded'`.
- Produces: `class ApiError extends Error { status: number; code: string; details?: unknown; offline: boolean }`.
  - `code` comes from the ProblemDetails `code` extension.
  - `offline` is true for status 0 or a timeout.
  - The message is translated from `errors.<code>` when that key exists; otherwise it's the API's `title`.
- Produces: `ApiService` with one method per endpoint the app uses. Each returns `Observable<T>` and is named after the route, e.g. `requestOtp(phone)`, `verifyOtp(phone, code)`, `refresh(token)`, `me()`, `nearby(q: NearbyQuery)`, `placeBid(loadId, req)`, `award(loadId, bidId)`, `verifyPayment(loadId)`, `deliver(loadId, form: FormData)`, and so on.
- Produces: `authInterceptor`:
  - adds `Authorization: Bearer <access>` for requests to `environment.apiBaseUrl` (except `/auth/*`);
  - on a 401, runs one shared refresh through `SessionService.refreshOnce(): Promise<boolean>`, then retries the original request once;
  - if the refresh fails, calls `SessionService.signOut('expired')` once and rethrows.
- Produces: `errorInterceptor` applies `timeout(environment.requestTimeoutMs)` and maps `HttpErrorResponse`/`TimeoutError` to `ApiError`.
- Produces: `SessionService` token part: `accessToken: Signal<string|null>`, `setTokens(pair)`, `refreshOnce()` (single-flight through a shared promise), `signOut(reason)`. Tokens persist in Preferences under `session.tokens`.

- [ ] **Step 1: Write failing tests:**
  - `addsBearer_onlyForApiHost`;
  - `parallel401s_triggerOneRefresh_thenRetry`: three requests get 401 at once, one `/auth/refresh` call is flushed, and all three retry with the new token;
  - `refreshFails_signsOutOnce`;
  - `timeout_mapsToOfflineApiError`;
  - `problemDetails_mapsCodeAndTranslatedMessage`: `{ code: 'bidding_closed', title: '…' }` with `errors.bidding_closed` in `en.json` gives the translated text.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): typed API client with refresh and error mapping`.

### Task 3: Phone sign-in

**Files:**
- Create: `features/auth/phone.page.ts`, `code.page.ts`, `core/auth/auth.guard.ts`; complete `session.service.ts` (user part)
- Test: `features/auth/phone.page.spec.ts`, `code.page.spec.ts`, `core/auth/session.service.spec.ts`

**Interfaces:**
- Produces: `SessionService.user: Signal<Me|null>`, `loadMe()`, `isSignedIn: Signal<boolean>`.
- Produces: `authGuard`. It redirects to `/auth/phone` when there are no tokens.
- Produces: `formatPhoneHint(input): string|null`, the client-side twin of the API's `PhoneNumber.TryNormalize`. It accepts the same formats, including `00251`. It only decides whether the Continue button is enabled; the API stays the authority.

**Behaviour:**
- **Phone page:** submits `requestOtp`. On 202 it goes to the code page. A 429 `otp_rate_limited` shows its message. A 422 shows "Enter an Ethiopian mobile number".
- **Code page:** a 6-digit input that auto-submits on the 6th digit. A resend link is enabled after 60 s. On success it stores the tokens, loads `/me`, and navigates to `/start`.

- [ ] **Step 1: Write failing tests:**
  - `phoneHint_acceptsLocalFormats` (same table as the API test, plus `00251911234567`);
  - `phonePage_submitsAndNavigates`;
  - `phonePage_rateLimited_showsMessage`;
  - `codePage_autoSubmitsOnSixDigits`;
  - `codePage_wrongCode_staysAndShowsError`;
  - `guard_redirectsWhenSignedOut`.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): phone and SMS-code sign-in`.

### Task 4: Start screen, roles and profile

**Files:**
- Create: `core/context/role.service.ts`, `features/onboarding/welcome.page.ts`, `profile.page.ts`, `app.routes.ts` (shipper tabs at `/s`, carrier tabs at `/c`)
- Test: `core/context/role.service.spec.ts`, `features/onboarding/welcome.page.spec.ts`

**Interfaces:**
- Produces: `RoleService` with:
  - `refresh()`, which calls `/carriers/me` (404 means not a carrier), `/loads/mine` (any rows means a shipper) and `/invitations/mine`;
  - `isCarrier: Signal<boolean>`, `isOwner: Signal<boolean>`, `canBid: Signal<boolean>`, `isDriver: Signal<boolean>`, `isShipper: Signal<boolean>`;
  - `area: Signal<'shipper'|'carrier'|null>`, persisted in Preferences under `context.area`;
  - `pendingInvitations: Signal<Invitation[]>`.
- **`/start` decision:**
  - pending invitations → welcome page, which shows them with Accept;
  - else a saved area → that area;
  - else a carrier → `/c`;
  - else a shipper → `/s`;
  - else the welcome page with two choices: "I have goods to move" (→ `/s/post`) and "I own or drive a truck" (→ `/c/setup`).
- **Profile page:**
  - display name (`PATCH /me`) and phone shown read-only;
  - a language note ("ትግርኛ", the only language in Phase 1);
  - a "Switch to shipper/carrier" button when the user has both areas;
  - Sign out, which calls `POST /auth/logout`, clears the tokens and cached data, and removes the push token through `DELETE /me/devices/{token}`.

- [ ] **Step 1: Write failing tests:**
  - `start_withInvitation_showsAccept`;
  - `start_carrierOnly_goesToCarrierArea`;
  - `start_newUser_showsRoleChoice`;
  - `acceptInvitation_refreshesRolesAndEntersCarrier`;
  - `profile_saveDisplayName`;
  - `signOut_clearsEverything`.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): start screen, role areas and profile`.

### Task 5: Shipper — post load and my loads

**Files:**
- Create: `shared/map-picker/map-picker.component.ts`, `features/shipper/shipper.tabs.ts`, `post-load.page.ts`, `my-loads.page.ts`, `load-detail.page.ts` (shipper view; bids and payment are added in Task 6), `shared/status-chip`
- Test: `shared/map-picker/map-picker.component.spec.ts`, `features/shipper/post-load.page.spec.ts`, `my-loads.page.spec.ts`

**Interfaces:**
- Produces: `<app-map-picker [center] (picked)="…">`:
  - a Leaflet map with tiles from `environment.mapTileUrl`;
  - tapping sets a pin, and `picked` emits `{ lat, lng }` (lat/lng order checked by test);
  - a "Use my location" button calls `LocationService.current()`.
- **Post-load page:** a 4-step form.
  1. Pickup pin and landmark.
  2. Drop-off pin and landmark.
  3. Cargo type (`/cargo-types`; "other" shows a text field), weight in tonnes, and truck type (`/truck-types`).
  4. Pickup window (date and start/end time), bidding deadline (defaults to 2 hours before the pickup start), optional target price, notes, and optional photos (up to 10, compressed).

  Client validation mirrors the API rules: deadline in the future and before the pickup start; window end after start; weight 0–100; landmarks required. Submit calls `POST /loads`, then `POST /loads/{id}/photos` for each photo, then navigates to the load detail. A "Save as draft" option sends `publish: false`.
- **My loads page:** `GET /loads/mine` grouped as Open / In progress / Finished, with a status chip and bid count. Pull to refresh.
- **Load detail (shipper):**
  - summary with map pins and the straight-line distance;
  - status timeline;
  - Cancel (Draft/Open only, with a confirmation);
  - Edit deadline / target price / notes (Draft/Open);
  - Publish (Draft).

- [ ] **Step 1: Write failing tests:**
  - `mapPicker_emitsLatLngInRightOrder`;
  - `postLoad_deadlineAfterPickup_blocksSubmit`;
  - `postLoad_otherCargo_requiresDescription`;
  - `postLoad_submitsThenUploadsPhotos`;
  - `postLoad_apiValidationError_showsFieldMessage` (422 `location_outside_ethiopia`);
  - `myLoads_groupsByStatus`;
  - `loadDetail_cancelOnlyWhenOpenOrDraft`.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): shipper posts and tracks loads`.

### Task 6: Shipper — bids, award, payment, delivery confirmation, disputes

**Files:**
- Create: `features/shipper/bids.page.ts`, `core/payments/payment-return.service.ts`, `features/shipper/dispute.page.ts`; extend `load-detail.page.ts`
- Test: `features/shipper/bids.page.spec.ts`, `core/payments/payment-return.service.spec.ts`, `load-detail.page.spec.ts`

**Interfaces:**
- **Bids page:**
  - `GET /loads/{id}/bids?sort=price|completed`;
  - each card shows the amount, truck type and capacity, plate, driver name, a Verified badge, completed loads (driver and carrier), the note and the time;
  - Award opens a confirmation sheet ("Award ETB X to <carrier>? You will pay now through Chapa").
- Produces: `PaymentReturnService` with:
  - `startCheckout(loadId, bidId): Promise<void>`, which calls `award`, saves `{ loadId, txRef, checkoutUrl }` to Preferences under `payment.pending`, and opens `checkoutUrl` with `Browser.open`;
  - `reopenCheckout(loadId): Promise<void>`, which reopens the saved `checkoutUrl`;
  - `handleReturn(): Promise<LoadStatus|null>`, which, if there's a pending payment, calls `verifyPayment(loadId)`, clears the pending entry when the status is not `AwardedPaymentPending`, and returns the status;
  - wiring: `App.addListener('appUrlOpen')` for `et.freight.app://payment-return`, `App.addListener('resume')`, and app start all call `handleReturn()`.
- **Load detail (shipper), by state:**

  | State | What the shipper sees |
  |---|---|
  | AwardedPaymentPending | "Waiting for payment" with "Pay now" (reopens the saved `checkoutUrl`; `payment.pending` stores `{ loadId, txRef, checkoutUrl }`) and "Check payment" (calls `verifyPayment`). If the 30-minute timeout reopens the load, the bids list shows again and the shipper can award again. |
  | AwardedPaid and later | contacts (`GET /contacts`, tap to call through `tel:`) |
  | Delivered | the proof (`GET /delivery`, photo gallery) with "Confirm delivery" (calls `confirm-delivery`) and "Report a problem" (dispute) |

  When Delivered, a countdown shows "Payment releases automatically in N h".
- **Dispute page:** reason (a fixed list: damaged, not_delivered, late, not_picked_up, other), description, up to 5 photos. Calls `POST /loads/{id}/disputes`, then shows the dispute status from `GET …/disputes`.

- [ ] **Step 1: Write failing tests:**
  - `bids_sortedByPriceByDefault_andShowTrustSignals`;
  - `award_savesPendingAndOpensBrowser`;
  - `paymentReturn_verifiesAndShowsPaid`;
  - `reopenWithPendingPayment_verifiesOnStart`;
  - `paymentReturn_stillPending_keepsPending`;
  - `delivered_showsProofAndConfirm`;
  - `confirm_callsApiAndShowsCompleted`;
  - `dispute_requiresDescription_andSubmitsPhotos`.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): shipper awards, pays, confirms and disputes`.

### Task 7: Carrier — setup, trucks, documents, drivers, payout account

**Files:**
- Create: `features/carrier/carrier.tabs.ts`, `setup.page.ts`, `trucks.page.ts`, `documents.page.ts`, `drivers.page.ts`, `payout-account.page.ts`, `core/device/photo.service.ts`
- Test: `features/carrier/setup.page.spec.ts`, `documents.page.spec.ts`, `payout-account.page.spec.ts`, `core/device/photo.service.spec.ts`

**Interfaces:**
- Produces: `PhotoService` with:
  - `take(source: 'camera'|'gallery'): Promise<Blob>`, using the Capacitor Camera plugin, resized to a longest side of 1600 px at JPEG quality 70;
  - `pickDocument(): Promise<Blob>`, which also accepts PDFs through a file input on web/Android.
- **Setup page:** carrier name, "I'm a company" (which then asks for a business licence) and "I also drive". Calls `POST /carriers`, then shows a checklist driven by `/documents/me`, `/carriers/me`, the payout account list and `GET /me/eligibility`:
  - your ID;
  - your driver's licence (if you drive);
  - business licence (if a company);
  - at least one truck, with registration and insurance;
  - payout account.

  Each item shows Missing / Waiting for review / Approved / Rejected (with the reason) and links to its page.
- **Trucks page:** add a truck (plate, type, capacity) and list trucks, each with its document status.
- **Documents page:** upload with a type and an expiry date where required (DriverLicense, TruckInsurance). Truck documents pick the truck. Expired dates are blocked in the date picker.
- **Drivers page (owner):** invite by phone with a "can bid" toggle, list members with their roles, toggle `canBid`, and remove (not the owner).
- **Payout account page (owner):**
  - choose Telebirr (number prefilled with the owner's phone) or Bank (bank from `/payout-banks`, account number and name);
  - "Send code" calls `POST …/payout-account/otp`, then an OTP field, then Submit;
  - lists accounts with their status and `activeFrom`, and explains the 72-hour hold on a change.

- [ ] **Step 1: Write failing tests:**
  - `setup_createsCarrierAndShowsChecklist`;
  - `checklist_reflectsDocumentStatuses` (Pending / Approved / Rejected with reason);
  - `documents_licenceRequiresExpiry`;
  - `photoService_resizesToMax1600`;
  - `payoutAccount_requiresOtpThenSubmits`;
  - `payoutAccount_bankRequiresBank`;
  - `drivers_ownerTogglesCanBid`;
  - `drivers_nonOwnerSeesReadOnly`.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): carrier setup and verification`.

### Task 8: Carrier — find loads, bid, my bids

**Files:**
- Create: `core/device/location.service.ts`, `core/offline/cache.service.ts`, `core/device/network.service.ts`, `features/carrier/find-loads.page.ts`, `load-for-carrier.page.ts`, `bid-sheet.component.ts`, `my-bids.page.ts`
- Test: `core/device/location.service.spec.ts`, `features/carrier/find-loads.page.spec.ts`, `bid-sheet.component.spec.ts`, `my-bids.page.spec.ts`

**Interfaces:**
- Produces: `LocationService.current(): Promise<{lat,lng}|null>`. It uses a 10 s timeout and returns null when permission is denied or the request times out. It never throws.
- Produces: `CacheService.get<T>(key)` and `set<T>(key, value)`, storing `{ value, savedAt }` in Preferences.
- Produces: `NetworkService.online: Signal<boolean>`.
- **Find-loads page:**
  - **Origin selector:** My location (GPS), a truck's last location (one per truck), or Pick on map.
  - **Filters:** radius slider (10–200 km; default = the API default, shown as "80 km"), truck filter (a truck means type and capacity match) and sort (distance / pickup / price).
  - **Behaviour:**
    - when a truck and GPS are both chosen, it posts `/me/location { lat, lng, truckId }` before searching;
    - results are cached under `nearby.last`;
    - offline, it shows the cache with a "Last updated HH:mm" banner;
    - each card shows the distance to pickup, pickup → drop-off landmarks, cargo, weight, truck type, pickup date, target price ("Open to offers" if none), time left to bid, and "Your bid ETB X" when present.
- **Load-for-carrier page:** load details, plus a bid sheet, or "Your bid" with Edit and Withdraw.
- **Bid sheet:**
  - amount input with a live take-home figure through `GET /loads/{id}/bid-quote?amount=` (debounced 400 ms): "You receive ETB X after fees";
  - truck select (only the carrier's trucks), driver select (only drivers in the carrier), optional note;
  - before submitting, calls `GET /me/eligibility?truckId&driverUserId&loadId`;
  - each reason maps to a translated sentence with a link to fix it (e.g. `truck_insurance_missing_or_expired` → "Upload this truck's insurance" → documents page);
  - submit calls `PUT /loads/{id}/my-bid`.
- **My-bids page:** segments Active / Won / Closed from `GET /carriers/me/bids?status=`. Won items link to the job page (Task 9).

- [ ] **Step 1: Write failing tests:**
  - `gpsDenied_offersMapPick_andSearchUsesPickedPoint`;
  - `truckOrigin_postsLocationThenSearches`;
  - `offline_showsCachedListWithTimestamp`;
  - `card_showsOpenToOffers_whenNoTargetPrice`;
  - `bidSheet_showsTakeHomeFromQuote`;
  - `bidSheet_ineligible_showsReasonsWithFixLinks`;
  - `bidSheet_biddingClosed_showsMessage` (409 `bidding_closed`);
  - `myBids_segmentsByStatus`.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): find loads and bid with take-home quote`.

### Task 9: Carrier jobs — pickup, delivery with offline outbox, disputes

**Files:**
- Create: `core/offline/outbox.service.ts`, `features/carrier/job.page.ts`, `deliver.page.ts`; reuse `features/shipper/dispute.page.ts` (shared dispute form moved to `shared/dispute-form`)
- Test: `core/offline/outbox.service.spec.ts`, `features/carrier/deliver.page.spec.ts`, `job.page.spec.ts`

**Interfaces:**
- Produces: `OutboxService` with:
  - `enqueueDelivery(item: { loadId, lat, lng, capturedAt: string, photoPaths: string[] }): Promise<void>`, where photos are written with the Capacitor Filesystem plugin to `Directory.Data/outbox/{loadId}/` and the metadata goes to Preferences under `outbox.deliveries`;
  - `flush(): Promise<void>`, which sends each item as multipart `POST /loads/{id}/deliver` with its original `capturedAt`;
    - success → the item and its files are removed;
    - a 4xx that isn't 408 or 429 → the item is marked `failed` with the message, kept for the user to see, and not retried;
    - offline or 5xx → kept for the next flush;
  - `pending: Signal<OutboxItem[]>`.
  - Triggers: `NetworkService.online` turning true, app resume, and app start.
- **Job page (awarded carrier):**
  - load details, shipper contacts (call), and the pickup/drop-off map;
  - "I picked up the load" (GPS, map pick if denied) calls `POST /pickup`;
  - "Deliver" opens the deliver page;
  - "Report a problem" opens the dispute form;
  - after delivery it shows "Waiting for shipper confirmation", then Payout sent.
- **Deliver page:**
  - take 1–5 photos (compressed);
  - `capturedAt` is the device time when the first photo is taken; GPS is captured at the same time;
  - Submit: when online it sends directly; when offline, or if sending fails because of connectivity, it enqueues and shows "Saved. It will be sent automatically when you're back online."

- [ ] **Step 1: Write failing tests:**
  - `deliver_offline_queuesAndSendsWithOriginalCapturedAt`: offline submit, then online, then flush sends a form whose `capturedAt` equals the captured value and the outbox is empty;
  - `outbox_rejectedByApi_markedFailedNotRetried` (422 `captured_at_invalid`);
  - `outbox_serverError_keptForRetry`;
  - `deliver_requiresAtLeastOnePhoto`;
  - `job_pickupUsesGpsOrMapPick`;
  - `job_showsContactsAfterAward`.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): carrier pickup and delivery with offline outbox`.

### Task 10: Push notifications

**Files:**
- Create: `core/device/push.service.ts`
- Modify: `app.component.ts` (init after sign-in), `profile.page.ts` (sign-out unregisters)
- Test: `core/device/push.service.spec.ts`

**Interfaces:**
- Produces: `PushService.init()`. It runs only on the native platform and only after sign-in:
  - requests permission;
  - registers, then sends `POST /me/devices { token, platform: 'android' }`;
  - on `pushNotificationActionPerformed`, reads `data.type` and `data.loadId` and routes.
- **Routes by `data.type`:**

  | Type | Opens |
  |---|---|
  | `NewNearbyLoad` | `/c/load/{loadId}` |
  | `NewBid` | `/s/load/{loadId}/bids` |
  | `BidAwarded`, `PickedUp`, `PayoutSent`, `PayoutFailed`, `AutoReleased`, `DeliveryConfirmed` | the carrier job page or the shipper load detail, depending on the user's area for that load |
  | `Delivered`, `PaymentReceived`, `PaymentFailed`, `DisputeOpened`, `DisputeResolved` | the shipper load detail, or the job page if the user is the carrier |
  | `DocumentApproved`, `DocumentRejected` | `/c/documents` |
  | `LoadClosed` | `/c/bids?status=closed` |

- Produces: `PushService.unregister()`. It calls `DELETE /me/devices/{token}` and is used on sign-out.

- [ ] **Step 1: Write failing tests:**
  - `notNative_doesNothing`;
  - `registers_andSendsTokenToApi`;
  - `tapNewBid_routesToBids`;
  - `tapDocumentRejected_routesToDocuments`;
  - `signOut_unregisters`.

  Mock `@capacitor/push-notifications` and `Capacitor.isNativePlatform`.
- [ ] **Step 2:** Run `npm test -- --run`. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run `npm test -- --run`. Expected: PASS.
- [ ] **Step 5:** Commit `feat(mobile): push notifications`.

### Task 11: Android project and packaging

**Files:**
- Create: `mobile/android/` via `npx cap add android`; `capacitor.config.ts` (appId `et.freight.app`, appName from i18n default, `server.androidScheme: 'https'`); `mobile/README.md`
- Modify: `android/app/src/main/AndroidManifest.xml`:
  - permissions: INTERNET, ACCESS_FINE_LOCATION, ACCESS_COARSE_LOCATION, CAMERA, POST_NOTIFICATIONS;
  - an intent filter for `et.freight.app://payment-return`.
- Modify: `android/app/build.gradle` (minSdk per the Capacitor default; no change unless required)
- Test: `e2e/android-config.spec.ts` (Playwright test runner used as a plain Node test: parses the manifest and config files)

**Interfaces:**
- Placeholders for the app icon and splash screen generated with `@capacitor/assets` from `resources/icon.png` (a simple placeholder truck icon, which the owner replaces).
- `google-services.json` is not committed. The README explains where Firebase puts it (`android/app/`).

- [ ] **Step 1: Write failing tests:**
  - `manifest_hasDeepLinkIntentFilter`;
  - `manifest_hasLocationCameraNotificationPermissions`;
  - `capacitorConfig_appIdAndHttpsScheme`.
- [ ] **Step 2:** Run `npx playwright test e2e/android-config.spec.ts`. Expected: FAIL.
- [ ] **Step 3:** Run `npx cap add android` and `npx cap sync`, then apply the manifest edits.
- [ ] **Step 4:** Run `npx playwright test e2e/android-config.spec.ts`. Expected: PASS. Run `npm run build && npx cap sync android`. Expected: success.

  Building the APK (`cd android && ./gradlew assembleDebug`) needs the Android SDK, which isn't installed on the development machine. The README documents installing Android Studio and running this command. Record in the ledger that the APK build was not run.
- [ ] **Step 5:** Commit `chore(mobile): Android project, deep link and permissions`.

### Task 12: End-to-end flows against the real API

**Files:**
- Create: `mobile/playwright.config.ts`, `e2e/helpers/api.ts` (staff login with TOTP through `otplib`, document approval, reading SMS codes from `/dev/last-sms`), `e2e/shipper-carrier-flow.spec.ts`, `e2e/offline-delivery.spec.ts`
- Modify: `mobile/README.md` (how to run the e2e tests)

**Interfaces:**
- `playwright.config.ts`:
  - `webServer` entries:
    1. The API, run with `dotnet run --project ../api/src/Freight.Api` and `ASPNETCORE_ENVIRONMENT=Development`, `Dev__Fakes=true`, `ASPNETCORE_URLS=http://localhost:5219`, and a fresh database `ConnectionStrings__Default=…Database=freight_e2e_<timestamp>`.
    2. The app, run with `ng serve --port 8100`.
  - A mobile viewport (Pixel 5) and `geolocation` set to Mekelle, with permission granted.
- The staff user for the tests is created through `dotnet run -- seed-admin`. The test helper then sets up TOTP through the API and generates codes with `otplib`.

- [ ] **Step 1: Write failing e2e tests:**
  - `shipperPostsLoad_carrierBids_shipperAwardsAndPays_carrierDelivers_shipperConfirms`. It covers the whole Phase 1 happy path through the UI, in two browser contexts (shipper and carrier). Documents are approved through the staff API. Payment goes through the dev checkout page. It ends with the load showing Completed for the shipper and "Payout sent" for the carrier.
  - `carrierOffline_delivery_isQueued_andSentWhenOnline`, using `context.setOffline(true/false)`.
- [ ] **Step 2:** Run `npx playwright test`. Expected: FAIL at the first missing piece. If every earlier task is complete, the expected failure is selector or timing work in the tests themselves.
- [ ] **Step 3:** Make the flows pass. Fix app bugs found (each with a unit test where practical).
- [ ] **Step 4:** Run `npx playwright test`. Expected: PASS. Run `npm test -- --run` and `dotnet test api/Freight.sln`. Expected: all PASS.
- [ ] **Step 5:** Commit `test(mobile): end-to-end shipper and carrier flows`.
