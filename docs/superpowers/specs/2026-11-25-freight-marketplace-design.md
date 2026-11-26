# Freight Marketplace (Tigray) — Design / Build Prompt

*Working name: "Freight Marketplace". Date: 2026-11-25. Status: draft for owner approval.*

This document is the build prompt for a real, production product. A competent .NET + Angular team (or AI coding agent) should be able to plan and build version 1 from it without further input. Items marked **[builder's call]** are deliberately left to the builder; items marked **[proposed]** were proposed during design and accepted by the owner.

---

## 1. Intent

Connect **shippers** (people/businesses with goods to move) in **Tigray, Ethiopia** with **truck carriers** (owner-operators and fleet owners with hired drivers). Shippers post loads; verified carriers near the load bid on it; the shipper awards the job based on price and the carrier's track record. The shipper pays through the app at award time; the platform holds the money until delivery is confirmed, keeps a commission, and pays the rest to the carrier.

**Why:** today, matching loads to trucks in the region is informal (brokers, phone calls, lots at the bus/truck stations). The product makes it faster for shippers to find a trustworthy truck at a fair price, gives drivers access to more work near them, and guarantees drivers get paid. The business earns a commission on each completed load.

**Success looks like:** shippers getting multiple bids within hours of posting; carriers reliably paid after delivery; low dispute rate; the platform's commission covering its costs.

## 2. Goals, non-goals, anti-goals

**Goals (v1)**
- Shippers can post a load, receive private bids, compare them by price and carrier trust signals, award one, and pay in-app.
- Verified carriers can find open loads within a radius (default 80 km) of a location and bid.
- Funds are held from award until delivery is confirmed (or auto-released), then paid out minus commission.
- Staff can verify carriers, resolve disputes, issue refunds, and set commission via an admin web panel.
- Works for the local context: Tigrinya-first UI, ETB, kilometres, phone-number sign-in, weak connectivity, low-end Android.

**Non-goals (v1)** — explicitly deferred:
- Live in-transit GPS tracking on a map.
- In-app chat (phone numbers are revealed to both parties after award instead).
- Multi-stop loads.
- Invoices / tax documents.
- Managing how owners pay their hired drivers.

**Anti-goals** — failures even if the software "works":
- A bidder can see another bidder's price. (Bid privacy is a hard rule.)
- A driver delivers and doesn't get paid because the shipper went silent.
- An unverified carrier can bid or be awarded a load.
- The app is unusable on a cheap Android phone or a flaky 3G connection.
- Money moves without an auditable record.

## 3. Constraints

- **Stack (owner-decided):** Angular hybrid mobile app; .NET Web API; SQL Server.
- **Market:** Tigray, Ethiopia. Currency ETB. Distances in km. Languages: Tigrinya (Ge'ez script) primary, Amharic and English secondary.
- **Payments:** Stripe/PayPal unavailable. Use **Chapa** (Ethiopian gateway) — collects via telebirr, CBE Birr, M-Pesa, ebirr, cards/banks; pays out via its Transfers API to telebirr and bank accounts. See §7.
- **Regulatory:** **Escrow licence — owner decision (2026-11-26): assume the platform holds the licence to keep shipper funds in escrow** ("Assume the framework will have the license to hold money"). Holding funds between award and delivery is therefore not an open question and does not gate launch. **Still open:** Ethiopia's Personal Data Protection Proclamation (2024) may restrict storing personal data outside the country — the owner should get local legal advice on data residency. The system must be portable between Azure and a local Ethiopian data centre (see §9).
- **Connectivity:** intermittent; the app must degrade gracefully (cached lists, queued actions, retry).
- **Devices:** low-end Android first; iOS supported but secondary.

## 4. Approaches considered

| Option | Summary | Trade-off | Decision |
|---|---|---|---|
| **A. Modular monolith + 2 front ends** | One .NET 9 Web API with internal modules; one Ionic/Angular mobile app for all non-staff roles; separate Angular admin web app; in-process background jobs | One deployable, simple to operate and debug; modules can be extracted later | **Chosen** |
| B. Microservices | Separate services per domain with a message bus | Independent scaling, but multiplies hosting/monitoring/debugging cost before there is traffic | Rejected — premature |
| C. Admin inside the mobile app | Single Angular codebase with staff screens | Less code, but ships staff tooling in a public app on a money-handling platform | Rejected — security |

**Hosting:** Azure (nearest regions: South Africa North or UAE North), designed to be portable to a local Ethiopian data centre. Chosen by owner with Option A.

## 5. Users, roles, and accounts

- **Shipper** — individual or business. Modelled as a **shipper organisation with members** (an individual is an organisation of one) so businesses can add more staff logins later; v1 UI may expose only one member **[decided in review]**. Signs up with phone (SMS OTP), Google, or email/password. Individuals: verified phone only. Businesses: may upload a trade licence → "Verified business" badge after staff review.
- **Carrier** — the business entity that owns trucks (may be one person). Has members:
  - **Owner** — manages trucks and drivers, places bids, receives all payouts. Must be verified (ID + business/ownership docs) before the carrier can bid.
  - **Driver** — drives assigned loads, updates status, uploads proof of delivery. Owner may grant **"can bid"** permission so the driver can bid on the carrier's behalf.
  - **Owner-driver** — one person with both roles (the common case: sign up, add own truck, done).
  - A person belongs to at most one carrier in v1 **[proposed]**. Owners invite drivers by phone number; the driver accepts in-app.
- **Staff (admin)** — uses the admin web panel only. Roles: Admin (everything, incl. commission settings) and Support (verification, disputes) **[builder's call on finer split]**.
- One login identity can be both a shipper and a carrier member **[builder's call whether to support in v1; must not be blocked by the data model]**.

**Authentication**
- Phone number + SMS OTP (primary), Google sign-in, email/password. (Facebook optional **[builder's call]**.)
- ASP.NET Core Identity + JWT access tokens + refresh tokens; external logins linked to one account.
- SMS provider: an Ethiopian A2P gateway such as **AfroMessage** (connects to Ethio telecom and Safaricom). Sender ID must be registered with the Ethiopian Communications Authority. Provider behind an interface so it can be swapped.

## 6. Verification and trust

**Documents**
- Driver: driver's licence (with expiry), national ID / kebele ID.
- Truck: registration (libre), insurance (with expiry), photos, plate number, truck type (e.g. flatbed, box, tipper, tanker, refrigerated, livestock — list editable by staff), capacity in tonnes.
- Owner: ID, plus business licence if a company.
- **Payout account** (telebirr number or bank account) **[builder's call → decided in review]**: account holder name must match the verified owner or business; staff review it in the verification queue before any payout. Changing it requires re-verification, an SMS OTP to the owner's phone, and a **72-hour hold** on payouts to the new account (anti-fraud). If Chapa offers an account-name lookup, use it to pre-check.

Staff approve/reject each document in the admin panel with a reason. **Only carriers whose owner, the bidding driver, and the chosen truck are all verified may bid.** A document passing its expiry date automatically suspends the affected driver/truck from bidding and new awards until a replacement is approved; users are notified 14 days before expiry **[proposed]**.

**Trust signals shown to shippers on each bid** (owner-selected: the first four):
1. Number of completed loads (driver and carrier).
2. Rating from past shippers (1–5 stars + optional comment, given after delivery).
3. Verified badge (documents approved).
4. Truck type and capacity.

Shippers can sort bids by price, rating, or completed loads. Carriers also rate shippers after delivery (paid on time, cargo ready) **[proposed]**; the shipper's rating is shown to carriers on the load.

## 7. Core flows

### 7.1 Post a load (shipper)
Fields: pickup and drop-off (map pin **plus** free-text landmark description, since many places lack street addresses), cargo type (from list + "other"), weight (t), required truck type, pickup date and time window, optional photos, notes, **optional target price (ETB)** — shipper chooses per load whether to show it, and **bidding deadline** (editable; shipper may award earlier). Distance between pickup and drop-off is computed and shown.

Load states: `Draft → Open → Awarded (payment pending) → Awarded–Paid → InTransit → Delivered (awaiting confirmation) → Completed`; side states `Cancelled`, `Expired` (deadline passed, no award), `Disputed`, `Refunded`.

### 7.2 Find loads (carrier)
- Default: loads in `Open` within **80 km (configurable by staff; user can narrow/widen within limits)** of the **pickup point**, measured from:
  - a driver's current device GPS, or
  - for an owner not in a truck: a selected truck's last known location, or a place picked on the map.
- Filters: truck type match, weight ≤ truck capacity, pickup date. Sort by distance (default), pickup date, target price.
- Implemented with SQL Server `geography` points + spatial index; radius query on the server.
- List is cached on device for offline viewing, with a "last updated" time.

### 7.3 Bid
- One **active bid per carrier per load**; can be edited or withdrawn until the load is awarded or the deadline passes.
- A bid names: amount (ETB), truck, driver, optional note. Truck must meet the load's truck type and capacity.
- The bid screen shows the take-home amount after **both** the platform commission and Chapa's fees: "Bid ETB 20,000 → you receive ETB 18,1xx (8% platform fee + payment fees)." Fee rates come from admin settings so the estimate matches the actual payout.
- **Privacy:** a bid is readable only by its carrier (owner and the driver who placed it / is named on it) and by the load's shipper. Enforced in the API at the query level, not only in the UI. Bid counts are visible to the shipper only. **[builder's call whether carriers see "N bids so far"; default: no.]**
- Bids submitted offline are queued on-device and sent on reconnect; if the load closed in the meantime, the user is told.

### 7.4 Award and pay (shipper)
1. Shipper picks a bid → load goes to `Awarded (payment pending)`; bidding is frozen.
2. App starts a Chapa checkout for the **full bid amount** (telebirr / CBE Birr / M-Pesa / bank / card). Funds land in the **platform's Chapa balance** (no split at this stage — see note).
3. On Chapa's verified webhook (and server-side verify call), load → `Awarded–Paid`. The awarded carrier is notified; other bidders are told only "load closed". Shipper and carrier now see each other's phone numbers.
4. If payment fails or isn't completed within a timeout (**[proposed] 30 minutes**), the award is reverted and the load reopens with all other bids intact.

> **Escrow abstraction [decided in review]:** all fund-holding logic (collect, hold, release, refund, payout) sits behind an `IEscrowProvider` interface on top of the internal ledger, so it can be swapped for a licensed escrow partner or Chapa split-at-release if circumstances change (the owner has decided the platform holds the escrow licence — §3 — so this is a cheap safeguard, not a launch blocker). **Before going live**, confirm with Chapa in writing: (a) the merchant balance is not auto-settled to the platform's bank on a schedule (or can be configured not to be), and (b) their terms allow holding funds for days and paying carriers via Transfers.

> **Note on Chapa split payments:** Chapa's split/subaccount feature splits money *at the moment of payment*, which would send the carrier's share before delivery. That conflicts with holding funds until delivery. So v1 collects the full amount to the platform balance and, on release, pays the carrier with the **Chapa Transfers API** (amount minus commission). This means the platform holds funds, which the owner has confirmed it is licensed to do (§3).

### 7.5 Pickup, transit, delivery (driver)
- Driver marks **Picked up** (records GPS + time) → `InTransit`.
- At drop-off, driver marks **Delivered** with **at least one proof-of-delivery photo**; GPS + time recorded automatically. Photos taken offline upload when back online. → `Delivered (awaiting confirmation)`.

### 7.6 Release and payout
- Shipper confirms delivery → release.
- If the shipper neither confirms nor disputes within **48 hours** (configurable), **auto-release**.
- **Fee policy (owner-decided):** Chapa's collection and transfer fees are **deducted from the carrier's payout**, along with the commission. The shipper pays exactly the bid amount. Payout = bid − commission − collection fee − transfer fee; each is a separate ledger entry.
- **Refunds [proposed]:** a full refund returns the **full amount** to the shipper; the platform absorbs any non-refundable Chapa fee (recorded as a platform cost in the ledger). Partial dispute splits deduct fees only from the carrier's portion.
- On release: commission (percentage set by staff; the commission and fee rates in force **at award time** are locked onto the load) and fees are kept; a Chapa transfer of the remainder is made to the **carrier owner's** payout account (telebirr number or bank account, entered and verified at carrier onboarding). Load → `Completed`. Both sides are prompted to rate.
- Failed transfers retry with backoff and surface in the admin panel. Transfers use an idempotent reference (the load/payout ID) so retries never double-pay.

### 7.7 Disputes and cancellations
- Either party may open a dispute any time after payment and before release; this **freezes** the funds and stops the auto-release timer. Dispute has a reason, description, and photo attachments.
- Staff resolve in the admin panel: full release to carrier, full refund to shipper, or partial split. Every outcome is logged with staff user and reason.
- Cancellation before payment: free for the shipper. After payment, before pickup: shipper or carrier may request cancellation; handled as a dispute in v1 **[proposed]**, refund via Chapa refund API or manual process **[builder's call depending on Chapa refund support]**.

### 7.8 Notifications
- **Push** (Firebase Cloud Messaging via Capacitor): new load near a carrier's trucks/drivers matching their truck type; new bid (shipper); bid awarded / load closed; payment received; picked up; delivered; delivery confirmed / auto-release; payout sent; document expiring/expired; dispute updates.
- **SMS fallback** for critical events: award, payment received, payout sent, dispute opened/resolved.
- Users can mute non-critical pushes **[builder's call on granularity]**.

## 8. Admin web panel

Separate Angular web app, staff login only (with 2FA **[proposed]**):
- Verification queue: view documents, approve/reject with reason.
- Users, carriers, trucks: search, view, suspend/unsuspend.
- Loads and bids: search and view full history (staff can see all bids).
- Payments: collections, held funds, releases, payouts, failed transfers with retry.
- Disputes: queue, evidence, resolution actions.
- Settings: commission %, search radius default/limits, auto-release hours, payment timeout, truck types, cargo types.
- Audit log of every staff action and every money movement.

## 9. Architecture

- **Mobile app:** Ionic + Angular (current stable) + Capacitor; Android first, iOS second. Plugins: Geolocation, Camera, Push Notifications, Preferences/SQLite for offline cache and an outbound action queue. i18n with Tigrinya (default), Amharic, English; fonts must render Ge'ez script on low-end Android. Small bundle, lazy-loaded routes, image compression before upload.
- **Admin app:** Angular (standalone components) web app.
- **API:** ASP.NET Core **.NET 9** Web API, modular monolith. Modules: Identity/Accounts, Carriers (members, trucks, documents), Loads, Bids, Payments (collections, escrow ledger, payouts, refunds), Disputes, Ratings, Notifications (push + SMS), Admin/Settings, Audit. Each module owns its tables and exposes services; no cross-module table access **[builder's call on exact project layout]**.
- **Data:** SQL Server (Azure SQL in cloud), EF Core with migrations; `geography` type with spatial index for location search. Money stored as `decimal(18,2)` ETB. All money movements recorded in an append-only **ledger** table (collection, hold, commission, payout, refund) that must always reconcile with Chapa.
- **Background jobs:** Hangfire (SQL Server storage) for auto-release, payment timeouts, bid deadline expiry, document expiry, payout retries, notification retries.
- **Files:** document and delivery photos in blob storage (Azure Blob; S3-compatible/local alternative for on-prem), private, served by short-lived signed URLs. Government IDs are sensitive — access logged.
- **Integrations behind interfaces:** `IPaymentGateway` (Chapa), `ISmsSender` (AfroMessage or equivalent), `IPushSender` (FCM), `IFileStore`. Webhooks are signature-verified and idempotent.
- **Portability:** no Azure-only services in the core path; containerised (Docker) so it can run in a local Ethiopian data centre.
- **Security:** HTTPS only; JWT with short-lived access tokens; role/ownership checks on every endpoint (bid privacy, carrier membership); rate limiting on OTP and auth endpoints; secrets in Key Vault (or equivalent).
- **Environments:** Dev, Staging (Chapa test mode), Production.
- **First deployment target [decided in review]:** Azure (owner's choice), using Azure SQL, Blob Storage and Key Vault behind the interfaces above, deployed as containers (Azure Container Apps or App Service for containers **[builder's call]**). If legal advice requires in-country data, the same containers move to a local data centre with self-hosted SQL Server and S3-compatible storage.

## 10. Team and phasing

**Team (owner-decided):** the owner plus Claude (AI coding agent). No fixed deadline given. To get to a real pilot fastest, build in phases; the data model and API are designed for the full v1 from the start so later phases add screens, not rework.

- **Phase 1 — Pilot:** Android only; Tigrinya only (i18n wired up from day one); phone + SMS OTP sign-in only; carrier onboarding and verification; post load, nearby search, bid, award, Chapa payment, pickup/delivery with proof photo, confirm / 48-hour auto-release, payout; disputes with full release or full refund; push notifications + SMS for critical events; admin panel (verification, loads, payments, disputes, settings, audit). Runs on staging with Chapa test mode, then a small real pilot once the Chapa operational checks (§7.4) are confirmed.
- **Phase 2:** Amharic and English; Google and email/password sign-in; driver and shipper ratings (shown to shippers; carriers rating shippers); partial dispute splits; document-expiry reminders; offline bid queue.
- **Phase 3:** iOS release; multiple shipper staff logins; notification preferences.

*Note:* the four trust signals in §6 are needed for shippers to choose well. In Phase 1, completed-load count, verified badge and truck type/capacity ship; star ratings arrive in Phase 2 once there are completed loads to rate **[proposed]**.

## 11. Testing expectations

- Unit tests for bid privacy rules, state transitions, commission/payout math, auto-release timing.
- Integration tests against SQL Server (spatial query, ledger reconciliation) and a fake payment gateway; Chapa test-mode end-to-end on staging.
- Mobile app tested on a low-end Android device/emulator with throttled network.

## 12. Left to the builder

- Exact project/solution layout, naming, and library choices beyond those named.
- UI visual design (should be simple, large touch targets, readable Ge'ez text).
- Pagination, caching strategy, API versioning approach.
- Exact retry/backoff parameters.
- Items marked **[builder's call]** above.

## 13. Open items for the owner (not blocking the build plan)

- Legal: data-residency requirements (2024 data protection law); terms of service and privacy policy. (Escrow licence: resolved — owner confirms the platform holds it.)
- Commercial: commission percentage at launch; opening the Chapa merchant account and confirming its fee rates and balance-holding terms (§7.4).
- Product name and branding.
