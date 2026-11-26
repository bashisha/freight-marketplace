# Admin web app — design

Date: 2026-11-26 · Parent spec: `2026-11-25-freight-marketplace-design.md` (§8 Admin web panel, §2 roles, §7 money)

## 1. Intent

The marketplace can't run without staff: no carrier can bid until staff approve their documents and payout account, no
dispute gets decided, failed payouts never get retried. This app is the staff's daily workplace for the Phase 1 pilot in
Tigray. The owner plans **about 10 staff on a shift** working in it at the same time, all day, on desktop browsers.

Success: a shift can clear the verification queue and open disputes quickly, never acts twice on the same item, every
action is traceable to a named person, and Support staff can't touch money settings or staff accounts.

## 2. Goals, non-goals, anti-goals

**Goals (Phase 1, all of spec §8):**
- Verification queue: view documents and payout accounts, approve / reject with reason.
- Users, carriers and trucks: search, view, suspend / unsuspend (rules in §6.4).
- Loads and bids: search, view full history including every bid, payment, ledger entry, payout, refund, dispute and
  delivery checkpoint, with photos.
- Money: payouts (failed ones retried), refunds waiting for manual action (mark done), orphaned payments.
- Disputes: queue, evidence (dispute photos, delivery proof photos, GPS points, timeline), resolve with full release or
  full refund and a note.
- Settings: commission %, fee rates, search radius default/limits, auto-release hours, payment timeout; truck and
  cargo type lists.
- Audit log: every staff action and money movement, filterable.
- **Staff management (owner decision):** Admins add staff, choose Admin or Support, change role, disable, reset 2FA.

**Non-goals:** partial dispute splits (Phase 2), Amharic/Tigrinya UI for staff (staff UI is English), mobile layout
(desktop/laptop ≥ 1280 px; must still be usable at 1024 px), reports/analytics dashboards, chat with users, bulk actions.

**Anti-goals (failure even if it "works"):**
- Two staff acting on the same dispute/document and both succeeding — especially anything that moves money twice.
- A Support login able to change commission, retry payouts or create staff because the button was only hidden.
- Staff screens reachable from the public mobile app or its address.
- Document photos or payout account numbers left lying around (browser cache, local storage, shared links).

## 3. Who uses it and how work is shared

- **Admin:** everything.
- **Support:** verification (documents and payout accounts), disputes, read-only look-ups of users, carriers, trucks
  and loads. Load look-ups include the money detail (bids, payments, ledger, payouts, refunds, locked rates):
  deciding a dispute needs the amounts. *(Builder's call.)*
- **Admin only:** settings, truck/cargo types, staff management, payout retry, refund mark-done, orphaned payments,
  suspend/unsuspend, audit log.

  *(Builder's call, flagged for the owner: suspend is Admin-only because it locks a business out of earning; payout
  account approval stays with Support because the spec puts it in the verification queue.)*

**Shared queues, first to act wins (owner decision).** Everyone sees the same lists. When a second person acts on an
item someone else already handled, the API refuses and the app says "Already handled by <name> at <time>" and
removes it from the list. To keep collisions rare: lists refresh every 30 seconds while the tab is visible, and an
item the current user just acted on disappears immediately.

**Roles are enforced by the API** (authorization policies per endpoint); the app hides what a role can't do, but that
is convenience, not protection. Role and disabled status are checked against the database on every staff request,
so a role change or disable takes effect at once rather than when the 15-minute access token expires. *(Builder's call.)*

## 4. Approaches

1. **Separate Angular app + Angular Material, own static site — chosen (owner).** Dense tables, dialogs, keyboard
   use for all-day work; its own origin matches `Admin:Origin` and can be network-restricted later; no staff code in
   the public app. Cost: a second small deployment (Azure Static Web Apps).
2. Same app served by the API — one deployment, but staff panel shares the public API address and can't be
   restricted separately. Rejected.
3. Reuse the mobile app's Ionic components on web — shares code but touch-first UI is tiring for desk work. Rejected.

## 5. The app

**Stack:** Angular (same major as `mobile/`), standalone components and signals, Angular Material, Vitest unit tests
via `@angular/build:unit-test`, Playwright e2e against the real API with `Dev:Fakes`. Folder `admin/` at repo root.
English only (no i18n library); dates in the Gregorian calendar, shown in East Africa Time (UTC+3) with the
timezone stated; money as `ETB 18,140.00`.

**Sign-in:** email + password + 6-digit authenticator code (`POST /staff/auth/login`). First-time setup goes through
a one-time setup link (see §6.1): set password → scan QR code → confirm a code. Access token kept **in memory only**;
refresh token in `sessionStorage` (cleared when the tab closes) — so closing the browser signs the person out.
Auto sign-out after 30 minutes without activity. *(Builder's call: shared office PCs on a shift.)*

**Layout:** left navigation (Queue · Disputes · Loads · Users & carriers · Money · Audit · Settings · Staff), top bar with
the signed-in name and role, counts on Queue and Disputes. Item pages open by URL so staff can paste links to each
other.

**Screens:**
- **Verification queue** — two tabs, Documents and Payout accounts, oldest first, filter by document type. Opening an
  item shows the image/PDF large (zoom, rotate), the person's other documents and their status, the truck or carrier
  it belongs to, expiry date. Approve, or Reject with a reason chosen from a short list plus free text. Keyboard:
  A approve, R reject, J/K next/previous.
  Payout account: holder name next to the verified owner/business name to compare, bank and number.
- **Disputes** — open disputes oldest first. Detail: reason and description, who opened it, the load's timeline
  (posted → awarded → paid → picked up → delivered), pickup and delivery GPS points on a map with distance from the
  load's drop-off, dispute photos and delivery proof photos, amounts (held, would release, would refund), and both
  parties' phone numbers. Resolve: Release to carrier or Refund shipper, a required note (both parties see it), and a
  confirm dialog that repeats the amount and who receives it.
- **Loads** — search by place name, status, or load/bid/tx reference; detail shows everything `GET /admin/loads/{id}`
  returns, including all bids (staff only).
- **Users & carriers** — search by phone, name, email, carrier name, truck plate. User / carrier / truck detail with
  documents, trucks, members, recent loads and bids; suspend / unsuspend with reason (Admin).
- **Money** — tabs: Failed payouts (retry), Payouts (all, by status), Refunds waiting (mark done with note), Orphaned
  payments. An orphaned payment (money Chapa received that matches no awarded load, or the wrong amount) is
  handled outside the app in the Chapa dashboard (refund the payer); staff then **mark it resolved with a note**.
  No money moves from the app. *(Builder's call: needs a small record with a status so it leaves the list and is
  covered by the "already handled" rule.)*
- **Audit** — filter by person, item, date range; each row links to the item.
- **Settings** — edit form with current values; saving shows a summary of changes and asks to confirm. Truck and
  cargo type lists (add / rename / retire). Retire only hides a type from new loads and new trucks; existing
  trucks, loads and matching are untouched. *(Builder's call.)*
- **Staff** (Admin) — list with role, last sign-in, status; add, change role, disable, reset 2FA. An Admin can't
  disable or demote themself, and the last active Admin can't be removed.

## 6. API changes

### 6.1 Staff management (new, Admin only)
- `GET /admin/staff`, `POST /admin/staff {email, name, role}` → returns a **one-time setup link** valid 24 h. The
  system has no email sender, so the Admin who creates the account sees the link once and hands it over.
  *(Builder's call.)*
- `POST /staff/auth/setup {token, password}` then the existing TOTP setup/confirm.
- `PATCH /admin/staff/{id} {role}`, `POST /admin/staff/{id}/disable` (revokes refresh tokens), `/enable`,
  `/reset-2fa` (returns a new setup link). Rules from §5 Staff enforced server-side. All audited.
- `GET /staff/me` → name, role (for the top bar and hiding controls).

### 6.2 Role enforcement
Add an `AdminOnly` policy; apply it to the endpoints listed as Admin only in §3. Today the split doesn't fully match;
align it and cover with tests (Support → 403 on each Admin-only endpoint).

### 6.3 One action per item
Add optimistic concurrency (row version) to documents, payout accounts, disputes, refunds (mark done — today two
staff could both book it), payouts (retry) and orphaned payments; approve/reject/resolve also check
the current status. A second action returns `409` with code `already_handled`, plus `handledBy` (staff name) and
`handledAt`. The dispute money movement happens inside the same transaction, so a refused second resolve moves no
money. Test: two parallel resolves → one succeeds, one 409, one ledger movement.

### 6.4 Evidence and look-ups
- `GET /admin/disputes/{id}` — full detail for the screen above.
- Staff photo access for dispute photos and delivery checkpoint photos (short-lived links, like
  `/admin/documents/{id}/file`).
- Carrier and truck look-up: `GET /admin/carriers?query=` (name, owner phone, truck plate), `GET /admin/carriers/{id}`.
- **Suspending (owner decisions):**
  - *Person — suspend (default):* can't bid, accept carrier invitations, or be chosen as a driver on a new bid/award,
    and can't post new loads. They **keep access to work already awarded** (pickup, delivery, confirm, disputes) so
    those loads finish. Before confirming, staff see the person's active jobs. Replaces today's full lock-out as the
    default.
  - *Person — lock out completely (Admin only, for fraud):* today's behaviour: sign-in refused, sessions revoked.
    Confirm dialog lists their active jobs and warns those loads will need staff action (dispute or refund).
  - *Carrier or truck:* can't bid or be awarded; a suspended truck can't be used in bids. Their **open bids are
    withdrawn automatically**, and each shipper is notified that a bid was withdrawn (no reason given). Awarded jobs
    continue. Unsuspending doesn't restore withdrawn bids.
  - All suspensions take a reason, are audited, and the affected owner gets an SMS that their account is suspended
    and whom to contact. *(Builder's call on the SMS.)*
- Loads search also matches load id, tx reference and bid id.
- Lists the queue screens use return a total count and support paging (lists are capped at 50–200 today).

## 7. Security

- Separate origin; `Admin:Origin` set to it. Strict Content-Security-Policy, no third-party scripts except map tiles.
- Document and evidence images fetched with the token and shown from blob URLs revoked when leaving the page; API
  sends `Cache-Control: no-store` on file endpoints.
- No tokens or personal data in URLs, local storage or logs.
- Rate limits on staff sign-in already exist; add lock-out after 5 wrong codes for 15 minutes.
- Staff can change their own password (the seed-admin account starts with a generated one).

## 8. Testing

- Unit tests for every screen's behaviour (role-based controls, "already handled" message, confirm dialogs, auto
  sign-out).
- API integration tests for each new endpoint, the Support-vs-Admin matrix, and the concurrency cases.
- Playwright e2e against the real API: an Admin creates a Support user via setup link; the Support user signs in with
  TOTP, approves a carrier's documents, resolves a dispute; a second session trying the same item gets "already
  handled"; Support can't see Settings or Staff.

## 9. Hosting and setup

Azure Static Web Apps (or any static host) serving `admin/dist`. Configuration: API base URL, map tile URL. README
section: first Admin via `seed-admin`, then everyone else via the Staff page.

## 10. Left to the builder

Exact component structure, table columns beyond those named, reject-reason list wording, map library (Leaflet, as the
mobile app), paging style, Material theme colours.
