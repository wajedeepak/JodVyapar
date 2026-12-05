# JodVyapar

## Context
JodVyapar is a two-sided B2B marketplace for India. Sellers list products; buyers search them and see the
best-matching products from a rule-based engine, then request quotes. Deals (quote, then negotiation) replace free
chat, and buyer and seller identities stay hidden until a deal is finalized.
Core journey: Search -> Match -> Request quote -> Deal. It is an MVP for market validation, so keep everything
simple and avoid over-engineering. Anything that doesn't serve the core journey waits.

## Repo layout
- `JodVyapar.api`: .NET 8 Web API (C#), EF Core, SQL Server
- `JodVyapar.web`: Angular 21 app (Angular Material)
- `Database/`: numbered SQL scripts and README
- `JodVyapar.web/STYLEGUIDE.md`: design tokens and shared components

## Commands
- API: `dotnet run --project JodVyapar.api`
- API tests: `dotnet test`
- Angular: `cd JodVyapar.web && ng serve`, build with `ng build`, test with `npm test -- --watch=false`
  (on Node 26 set `NODE_OPTIONS=--no-experimental-webstorage` first, or jsdom's localStorage is shadowed)
- Database: run scripts in `Database/` in numeric order (see Database/README.md)

## Rules (apply to all work)
- Modular monolith: one API project organised by FEATURE folders (Identity, Reference, Profiles,
  Catalog, Matching, and later Deals, Admin) plus a shared Common/Infrastructure area. No microservices, CQRS/MediatR or generic repository. Plain services + DbContext.
- Controllers return DTOs, never EF entities. Routes are under `/api/v1`. Errors use ProblemDetails.
- Async everywhere, nullable reference types on, validation on all input.
- Entities use Guid keys, CreatedAt/UpdatedAt, and soft delete where relevant (not reference data).
- Database schema is managed by numbered SQL scripts in `/Database`, NOT by EF migrations. EF Core
  is for data access only: no migrations, no EnsureCreated/Migrate. Every schema change is a new
  idempotent script (next number after the latest) plus the matching EF mapping change. Seed data
  goes in the seed script. Table names are plural PascalCase (Users, Roles, ...).
- Demo data lives in `Database/demo/` and must be removable: when a new table references Users or listings,
  extend `DEMO_RemoveData.sql` in the same change.
- Secrets (JWT key, SMTP password, admin seed password, connection strings with passwords) come from
  user-secrets locally and environment variables on servers, never committed. Remember user-secrets
  override appsettings in Development. SMTP host, username and sender are no longer in appsettings.json: set them in
  user-secrets to send real mail locally. Server settings: app pool environment variables or a git-ignored
  `appsettings.Production.json` (template: `appsettings.Production.example.json`). Outside Development the API
  refuses to start while a required setting is missing (`ProductionConfigurationCheck`); add a new required setting
  there.
- Deny by default: a global `AuthorizeFilter` means every action needs a signed-in user unless it has
  `[AllowAnonymous]` (auth, reference, public, media, health). New anonymous endpoints must say so explicitly.
- Every response carries `X-Request-Id`, every ProblemDetails a `requestId`, and every log line `(RequestId)`.
  Production errors never include exception messages or stacks.
- Auth codes (email verification, login OTP, password reset): 6 digits, hashed at rest, 10-minute
  expiry, single use, 5 attempts, resend cooldown and hourly caps. Anonymous endpoints never reveal
  whether an email exists. Never log codes.
- Angular: standalone components, lazy-loaded feature routes, signals for state, no NgRx.
  Mobile-first and responsive. Keep forms short and make every button work.
- Do not add dependencies beyond those already used without asking first.
- Do not build beyond the scope of the current task.

## UI conventions
- All pages use the shared design tokens and components in STYLEGUIDE.md.
- No hard-coded colours or sizes; use tokens.
- Every page needs loading, empty and error states, and must work from 360px wide.
- Reuse shared components (AuthLayout, PageHeader, PrimaryButton, FormField, AlertBanner, Avatar,
  Badge, EmptyState, ModeSwitcher, SellerLine/SellerCard, DealStatusChip, TimeLeft, ProductTile, CategoryTile,
  DiscoverySection) before creating new ones.

## Product decisions (settled)
- Buyers search products and request quotes. Sellers list products. Buyers do not post requirements; sellers have
  no buyer search (only the read-only public browse) and no view of buyers.
- Public catalogue: visitors (signed out) see a landing page at "/" and can browse and search products at `/browse`
  and `/products/:id`; signing in is needed only to request a quote. They see exactly what a signed-in buyer sees,
  without match scores. Signed-in users who open "/" get their Home (admin-only users get /admin).
- Deals replace messaging: a buyer requests a quote on a product, then both sides negotiate on quantity, price and
  quality only (quality is free text) until the deal is finalized. There is no free chat anywhere.
- Identities are revealed only after a deal is finalized. Until then buyers see a seller only as
  "Seller in {City}, {State}" with verification badges and member-since; no user id, name, company, email, mobile
  or GSTIN appears in any response or page. There are no public profiles.
- Admin sees everything. Admin accounts are assigned only through the database. Never self-assignable.
- Success metric = finalized deals. Quote requests and counter-offers are the funnel steps before it.
- Login: email + password or email code. Email must be verified before a token is issued. Mobile is
  stored but not verified in V1.
- Categories are admin-managed, two levels. Listings must use a subcategory.
- A user must never see their own products in search, or deal with themselves.
- Matching: rule-based over products, for buyer search only, behind `IMatchingEngine`. Each rule is its own class
  returning a score and a reason. Weights (in configuration): Category 45, Keywords 25, Location 15, Budget 15
  (Quantity was removed: buyer search has no quantity input). Labels: 85%+ "Best Match", 60-84% "Good Match".
  Score on demand; log searches, shown matches and opened matches as ActivityEvents.
- Product images: up to 3, behind `IFileStorage` (local disk now, Azure Blob later).
- Units: deals always stay in the SELLER'S product unit; buyers never choose a deal unit. Units only affect the buyer
  search price filter (optional `priceUnitId`, "price per {unit}"): `Units.UnitGroup` (Mass, Volume, Length, Area,
  Count; NULL = no conversion, matches only itself: box, carton, set) and `ToBaseFactor` (base gram, ml, metre, m²,
  piece; dozen = 12, pair = 2). Prices compare per base unit in SQL (cross-multiplied; the filter factor is inlined
  with `EF.Constant`, never a parameter typed like the price column); other groups are hidden and counted
  (`hiddenByUnitCount`). The matching price rule converts the budget into the product's unit the same way.
- GSTIN is optional for everyone (format-checked when given). Business type: Farmer, Individual, Company, Other
  (nullable for older users). Document verification is the alternative: up to 3 active documents (PDF/JPG/PNG, 5 MB,
  extension + content type + signature checked, random names) of the listed types only (never Aadhaar or PAN), in
  PRIVATE storage behind `IPrivateFileStorage`, downloadable only by the owner or an Admin. Status None -> Pending
  (any upload, also after Rejected) -> Approved / Rejected (admin, all pending documents at once, reason required to
  reject). Approved users can't upload more; approved documents can't be deleted. Trust signalling only: nothing is
  blocked for unverified users. Badges: Email verified, "Documents verified", "GST provided"; never the document or
  its type.
- Deal outcome: either party of a Finalized deal sets Completed or FellThrough (reason required, ContactInfoFilter);
  last write wins; Status never changes. One "Did this deal go through?" reminder to both parties 7 days after
  finalization (`Deals:OutcomeReminderDays`, hourly `DealOutcomeReminderJob`, `OutcomeReminderSentAt`).
- PDF deal summary (`GET deals/{id}/summary.pdf`): both members of a Finalized deal and Admins; 404 for everyone
  else and for other deals. Built from `DealSummaryModel` (also the admin summary JSON) by QuestPDF (Community
  licence, set in Program.cs; needs a paid licence above USD 1M annual revenue) with the bundled Noto Sans and Noto
  Sans Devanagari fonts (OFL, `Assets/Fonts`). Generated on request, never stored.
- Products stay active until paused. Pausing or deleting a product doesn't touch its open deals; they continue on
  the snapshot until they close. Only new quote requests are blocked.

## Deal rules (Features/Deals)
- A deal starts when a buyer (held Buyer role, never on their own product) requests a quote; that request is offer 1.
  An offer holds ONLY quantity, price per unit (INR), quality (free text, 200) and a note (200). The unit comes from
  the product. Offer 1 may leave the price open (null); the seller must then counter with a price or decline.
- One Open deal per buyer and product (filtered unique index). Requesting again returns the open deal
  (`existing: true`); closed deals don't block a new request. Max 20 new requests per buyer per rolling 24 hours
  (`Deals:MaxQuoteRequestsPerDay`), plus a per-IP limit on deal writes (`RateLimiting:DealWrites`).
- Below-MOQ quantities are allowed and flagged (`IsBelowMoq`).
- State machine (`DealRules`, pure; the API returns `availableActions`):
  Open -> the party on turn may Counter (while `CounterCount < Deals:MaxCounters`, default 5, both sides together),
  Accept (when the latest offer has a price; this FINALIZES and locks AgreedQuantity/Price/Quality) or Decline
  (Declined). The party who made the latest offer may only wait or Cancel (Cancelled; that offer becomes Withdrawn).
  A pending offer expires `Deals:OfferLifetimeHours` (72) after it is made (Expired): the hourly `DealExpiryJob`
  does it, and any read or action on that deal expires it on the spot. Every status but Open is final.
  Refusals are 409 with a `code` (DEAL_NOT_YOUR_TURN, DEAL_CLOSED, COUNTER_LIMIT, PRICE_REQUIRED, OFFER_EXPIRED,
  DEAL_CHANGED via the `Version` concurrency token).
- Members only: non-members get 404 on every deal endpoint. A user holding both roles can be buyer in one deal and
  seller in another; check membership and held roles, never the UI mode.
- Identities: `DealMapper` is the only place that decides. Before Finalized the counterparty is role, city, state,
  verification badges and member-since; on a Finalized deal (only) also name, company, mobile, email and GSTIN.
  Admin endpoints (`admin/deals`, RequireAdmin) always include full identities.
- Each deal stores a product snapshot (title, category, unit, price range, MOQ, first image) at request time, so
  product edits never change a deal.
- `ContactInfoFilter` (Common/Text) rejects phone numbers (10+ digits, spaces/dashes, +91), emails, web addresses
  and the author's own company name in product title/description/keywords and offer quality/notes.
- Emails (through the outbox; never fail the request): new request -> seller; counter -> whoever moves next;
  finalized, declined, cancelled, expired, outcome reminder -> both. Only the deal number, product title and a link
  (`App:WebBaseUrl`); never names or contact details.
- Activity events: QuoteRequested, OfferMade, OfferAccepted, DealFinalized, DealDeclined, DealCancelled, DealExpired
  (metadata `{ dealId, round }` only), and OutcomeSet (metadata `{ dealId, previous, outcome }`, shown in the admin
  deal timeline). Reports (`POST reports`): deal members, or any Buyer who can see a product;
  one open report per user and target.

## Public catalogue rules (Features/Matching `PublicCatalog*`)
- `public/categories` (industries with product counts, zero included), `public/categories/popular` (max 8
  subcategories: quote requests plus category-filtered searches in the last `PublicCatalog:ActivityDays` (30), filled
  up by product count), `public/products/trending` (max 12: most quote requests in that window, filled up with the
  newest), `public/products/recent` (12 newest), `public/products/{id}`, `public/search/products` (the buyer search's
  filters, sort `relevance` (= best) or `newest`, no score/label/reasons, max 50 per page; an empty search lists the
  newest). Only `CandidateQueries.PublicProducts()`. The fallback ordering is `PublicRanking.WithFallback` (pure).
- All `[AllowAnonymous]` and read-only. A token is optional: when signed in, the caller's own products are left out,
  nothing is cached and the IP limit doesn't apply. Visitors' responses are cached in `IMemoryCache` for
  `PublicCatalog:CacheSeconds` (300; 0 = off, as in the tests), keyed by endpoint and normalised query, and limited
  per IP by `RateLimiting:Public` (60 per minute). `UseRateLimiter` runs after `UseAuthentication` for that reason.
- A public search (not an empty browse) logs `SearchPerformed` on page 1, also when served from the cache. A visitor's
  has no actor (`ActorUserId` null, TargetType `Search`, TargetId empty); it counts in the admin "Searches" metric and
  in Popular categories, but not in the funnel or the city/state top lists (those need a user).
- The signed-in Home uses the same endpoints with the token.

## Admin rules (Features/Admin, Angular `/admin`)
- Every admin endpoint is under `/api/v1/admin` with `RequireAdmin`; the Angular area is lazy and `roleGuard('Admin')`.
  Admin is granted only by SQL (Database/README.md, "Make a user an Admin").
- Every admin write (and the deal CSV export) adds an `AdminAuditLog` row in the same transaction (`AdminAuditWriter`);
  the log is append-only and read-only in the UI.
- Moderation is reversible and needs a reason: suspend/reactivate users (never yourself or another admin:
  409 `CANNOT_SUSPEND_ADMIN`), hide/restore products. Suspension blocks sign-in (403 `ACCOUNT_SUSPENDED`) and existing
  tokens (cached 30 s, cleared on change), removes the user's products from search, and cancels their open deals with
  CloseReason "Closed by JodVyapar." (the other party is emailed). Hidden products leave search and block new quote
  requests; open deals continue. Reports are resolved as Dismissed or ActionTaken with an optional note.
- Categories: add, rename, reorder, activate/deactivate (no delete); names are unique per parent; a product edit may
  keep a category that was deactivated.
- Metric definitions (whole days in India time, UTC+5:30; period default 30 days, max 366; weeks start Monday):
  - Registrations: new users with a Buyer or Seller role (admin-only accounts excluded). Verified: email verified.
  - Searches = `SearchPerformed` events. Quote requests = deals created. Counter-offers = offers with Sequence > 1.
  - Finalized/declined/cancelled/expired = deals closed with that status in the period.
  - Finalization rate = finalized / (finalized + declined + cancelled + expired) of deals closed in the period.
  - Funnel: the period's registration cohort, distinct users, each step requiring the previous one: Registered ->
    Verified -> Activated (listed a product or searched) -> In a quote request -> In a countered deal -> In a
    finalized deal (activity counted up to now).
  - Deal metrics: average rounds and average/median hours to finalize over deals finalized in the period.
  - Outcomes, over deals finalized in the period (outcomes reported up to now): Completed, Fell through, Outcome not
    reported, completion rate = completed / (completed + fell through).
- The deal CSV export is capped at 5,000 rows and neutralises formula cells. It and the deal list include the
  outcome (filter `outcome=None|Completed|FellThrough`, which implies Finalized).
- Verifications (`admin/verifications`): queue by status (Pending oldest first), detail with documents, inline file,
  approve / reject { reason }; each decision is audit-logged (ApproveVerification, RejectVerification) and emails the
  user without document content or the reason. Overview totals include `pendingVerifications`.

## Role and mode rules
- A user holds Buyer, Seller or both (rows in Identity `UserRoles`; no other roles table). Admin is
  separate. Removing roles is out of scope.
- Buyer = find products and request quotes. Seller = list products.
- The JWT carries one `role` claim per held role. Adding a role returns a fresh token.
- API authorization uses held roles only: `[Authorize(Policy = AuthPolicies.RequireBuyer |
  RequireSeller | RequireAdmin)]`. Never read a "mode" from the client. The buyer search
  (`search/products`, scored and personalised) needs the Buyer role; the public catalogue (`public/...`) needs no role.
- "Active mode" (Buyer or Seller) is a browser-stored UI preference only. Users with both roles
  default to Buyer; an invalid stored mode falls back safely; single-role users have no switcher.
- Visitors (signed out) get `PublicShell` on "/", `/browse` and `/products/:id` (`visitorMatch`): a top bar with
  Browse, Sign in and Get started, and the footer. Every other page needs sign-in. Signed in, the same URLs open the
  app shell: "/" is Home (admin-only: /admin), `/browse` is the read-only browse (Buyer or Seller role).
- Navigation comes from HELD roles: Buying mode shows Home, Search, Deals, Profile; Selling mode (and seller-only users)
  shows Home, Deals, Profile; Admin is added for Admin holders. Admin-only users (no Buyer/Seller role) see only Admin
  and Profile, land on `/admin` after login and from `/`, are redirected to `/admin` from Search/Deals, and get no
  mode switcher, add-role prompts or deal polling.
- Angular: use `AuthService.roles() / hasRole() / activeMode() / canSwitchMode() / setMode()` and
  `RoleActions`; guard routes with `roleGuard(...)` (held roles, redirects to /forbidden, or /admin for Admin-only), never
  with the mode. `/search` is guarded by `roleGuard('Buyer')`. Details in STYLEGUIDE.md, "Roles and active mode".
- Adding a role requires a company profile.

## Current progress
Done:
- Auth: register (Buyer/Seller/both), email verification, password and OTP login, forgot/reset password.
- Reference data (states, cities, categories, units), admin seeding.
- Dual roles, My Profile (view, edit, add a role), ActivityEvents + IActivityLogger.
- Products (up to 3 images), shared `KeywordNormalizer`, images served at `/api/v1/media/product-images/{imageId}`,
  `ContactInfoFilter` on title, description and keywords.
- App shell (top bar, bottom tabs below 768px; Search only in Buying mode; Deals badge with the attention count),
  Home (Buying: search bar; Selling: Add a product, My products with live count; both: "Deals needing your action"),
  My products (with Preview), product add/edit form, 404 and 403 pages.
- Buyer search: `Features/Matching` (`IMatchingEngine` / `RuleBasedMatchingEngine`, one class per rule, weights and
  thresholds under `"Matching"` in appsettings, `CandidateQueries` for SQL hard filters). Endpoints
  `search/products` (Buyer role; an empty search returns nothing), `products/{id}/public` (anonymous seller
  summary plus `isOwn`) and `POST activity/match-opened`. Angular `/search` (URL-synced filters, bottom-sheet
  filters on phones, Load more) and `/products/:id` (anonymous seller, Request quote, Report).
- Deals (`Features/Deals`, `Features/Reports`, `Database/07_Deals.sql`): request quote, list by bucket, detail,
  counter/accept/decline/cancel, attention count, hourly expiry job, emails, reports, admin deal API (list, detail,
  finalized summary; no admin screens yet). Angular: Request quote form (dialog / bottom sheet), `/deals` (segments,
  polling), `/deals/:id` (current offer and actions, counter form, history, finalized panel with contact details,
  Report), Home section. Polling every 30 seconds while visible (`pollWhileVisible`), no SignalR.
- Reworked for the new business model (Nov 2026): Requirements, public profiles, seller-side matching, matches/top
  and the Messages placeholder were removed (`Database/06_RemoveRequirements.sql`).
- Demo data for local use or a client demo: `Database/demo/` (seed users and products, seed deals, remove,
  password-hash helper; see Database/README.md).
- Admin panel and metrics (`Features/Admin`, `Database/08_Admin.sql`): AdminAuditLog, suspension, hidden products,
  report resolution, category management, metrics (overview, funnel, deal metrics, top lists, time series), deal CSV
  export. Angular `/admin`: Overview (date range, stat cards, funnel, charts, top lists), Users, Products, Deals (CSV
  export, printable A4 summary of finalized deals), Reports, Categories, Audit log; shared StatCard, DataTable,
  DateRangePicker, FunnelChart, LineChart, ReasonDialog. Admin-only accounts get an Admin-only shell.
  Dev-only activity seed: `Database/demo/DEMO_SeedActivity.sql`.
- Production login fixes (Nov 2026): Angular calls the API with a relative `/api/v1` (same origin, no CORS preflight,
  so `www.` and `http://` no longer break login); failed password logins log their reason (user id only); requests the
  browser dropped are logged as 499, not 500 (request logging runs before the exception handler).
- Slice A, API side (Dec 2026, `Database/09_UnitsVerificationOutcome.sql`): unit groups and factors with the search
  price unit filter and unit-aware price rule; business type and optional GSTIN at registration; document
  verification (`Features/Profiles/VerificationDocuments.cs`, `Features/Admin/AdminVerifications.cs`,
  `IPrivateFileStorage`, `PrivateFileStorage:RootPath`); deal outcome, reminder job and outcome metrics
  (`Features/Deals/DealOutcome.cs`); PDF deal summary for both parties (`Features/Deals/DealSummary.cs`, QuestPDF).
  Dev seed: `Database/demo/DEMO_SeedSliceA.sql` + `Copy-DemoDocuments.ps1`.
- Slice A, Angular side (Dec 2026): search "Price per" unit select (grouped by unit type) in the filter panel and sheet,
  unit in the price chip, "N results hidden: different unit type" with "Show all units"; `TrustBadges` (Email /
  Documents verified / GST provided) on seller line and card, deal counterparty and My Profile; business type and
  "GSTIN (optional)" on Register and Edit profile; My Profile Verification card (upload, status, reason, remove);
  Deals tab segment "Declined and expired", outcome chip on finalized deals, `DealOutcomePanel` (mark completed / fell
  through, either party), "Download summary (PDF)"; Admin Verifications (queue, detail with inline viewer, approve /
  reject), Overview "Verifications to review" and outcome metrics, outcome filter and history on admin deals, PDF on
  the admin deal detail and summary page.
- Slice B, API side (Dec 2026): public catalogue (`Features/Matching/PublicCatalogController.cs`,
  `PublicCatalogService.cs`, `PublicCatalogDtos.cs`; `SearchService.RunAsync` is the core shared with the buyer
  search), `RateLimiting:Public`, `PublicCatalog` settings. No schema change. Dev seed: `Database/demo/DEMO_SeedBrowse.sql`
  + `Copy-DemoProductImages.ps1`.
- Slice B, Angular side (Dec 2026): public landing page (`features/public/landing-page.*`: hero with search and
  Start buying / Start selling, discovery sections, How it works, Why JodVyapar incl. "No commission in the pilot",
  final call to action), `PublicShell` (top bar, footer with Privacy, Terms and the placeholder contact
  `support@jodvyapar.example`), `/browse` (`SearchPage` with `data.browse`), the product page for visitors with
  "Sign in to request a quote" and the `?quote=1` return that opens the form, Register `?role=` and `returnUrl`,
  `DiscoverySections` on Home (both modes), `SeoService` (meta descriptions), `robots.txt` and `sitemap.xml`
  (placeholder host).
- Pilot hardening (Dec 2026), no new features:
  - Security headers: nosniff, `X-Frame-Options: DENY`, `Referrer-Policy`; HSTS in production. No CSP yet.
  - Request id on responses, errors and logs; deny-by-default `AuthorizeFilter`.
  - Forwarded headers only from `ReverseProxy:KnownProxies`/`KnownNetworks`; every rate limit is in configuration.
  - `ProductionConfigurationCheck` at startup. Storage may be a subfolder of the API folder (`App_Data/uploads`,
    `App_Data/private`) for shared hosting; it logs a warning to keep `App_Data` on updates.
  - `GET health` (liveness) and `GET health/ready` (database plus both storage folders, `Ok`/`Failed` only).
  - Serilog files in `Logs:Folder` (daily, `Logs:RetainedFileCount`).
  - `UseFullRequestPath` lets the API run as an IIS application at `/api`.
  - The media endpoint returns 404 for any stored path outside its folder.
  - `App:SupportEmail` is shown in the suspension message.
  - `Database/server/CreateAppLogin.sql` (least-privilege login, checked with `EXECUTE AS` on a copy of the schema)
    and `Database/Backup-and-restore.md`.
  - Angular: `deploy/web.config` (NOT in the build output, so it can't overwrite a site's own web.config; HTTPS
    redirect, client routes to index.html except /api, index.html no-cache,
    hashed assets 1 year, the same headers), production build without source maps.
  - Live hosting is layout C in DEPLOYMENT.md §11 (shared hosting: API in `api\`, published with
    `-p:UseAppHost=false`, the site's own root web.config, settings in `appsettings.Production.json`).
  - `logs\startup-error-*.txt` (`StartupFailureLog`) records why the API couldn't start.
  - `DEPLOYMENT.md` (runbook, layout: one site with the API as the `/api` application, launch checklist, Azure later).
  - Tests: `HardeningTests`, `HealthTests`, `Deals/DealIdentityTests` (identity hidden in every response and email
    until Finalized).
- Schema is at `Database/09_...sql`.

Placeholders ("Coming soon"): none.

Next, in order: deployment of the pilot (DEPLOYMENT.md), then Dashboard with real data. Deferred hardening: Content
Security Policy, job locking for more than one instance, an index and performance review, log retention tuning. Angular unit tests
need `NODE_OPTIONS=--no-experimental-webstorage` on Node 26 (see Commands); `vitest-base.config.ts` (loaded through
`runnerConfig` in angular.json) raises the test timeout to 20 s because cold-start tests passed 5 s on a busy machine.

## Working agreement
1. Inspect the code, then reply with a SHORT plan and wait for approval before writing code.
2. Build the API and SQL script first (build and tests passing), pause for review, then the Angular side.
3. Run `dotnet build`, `dotnet test` and `ng build` before finishing a step.
4. When done: update "Current progress", Database/README.md and STYLEGUIDE.md where relevant, and tell
   me which scripts to run and what to click to verify.

## Notes
- .NET 8 reaches end of support in November 2026. Plan the move to .NET 10 (LTS) before launch.