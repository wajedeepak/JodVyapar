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
  override appsettings in Development.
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
  Badge, EmptyState, ModeSwitcher, SellerLine/SellerCard, DealStatusChip, TimeLeft) before creating new ones.

## Product decisions (settled)
- Buyers search products and request quotes. Sellers list products. Buyers do not post requirements; sellers have
  no search and no view of buyers.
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
  finalized, declined, cancelled, expired -> both. Only the deal number, product title and a link
  (`App:WebBaseUrl`); never names or contact details.
- Activity events: QuoteRequested, OfferMade, OfferAccepted, DealFinalized, DealDeclined, DealCancelled, DealExpired
  (metadata `{ dealId, round }` only). Reports (`POST reports`): deal members, or any Buyer who can see a product;
  one open report per user and target.

## Role and mode rules
- A user holds Buyer, Seller or both (rows in Identity `UserRoles`; no other roles table). Admin is
  separate. Removing roles is out of scope.
- Buyer = find products and request quotes. Seller = list products.
- The JWT carries one `role` claim per held role. Adding a role returns a fresh token.
- API authorization uses held roles only: `[Authorize(Policy = AuthPolicies.RequireBuyer |
  RequireSeller | RequireAdmin)]`. Never read a "mode" from the client. Search needs the Buyer role.
- "Active mode" (Buyer or Seller) is a browser-stored UI preference only. Users with both roles
  default to Buyer; an invalid stored mode falls back safely; single-role users have no switcher.
- Navigation: Buying mode shows Home, Search, Deals, Profile; Selling mode (and seller-only users) shows Home, Deals,
  Profile. Admin is added for Admin holders.
- Angular: use `AuthService.roles() / hasRole() / activeMode() / canSwitchMode() / setMode()` and
  `RoleActions`; guard routes with `roleGuard(...)` (held roles, redirects to /forbidden), never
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
- Schema is at `Database/07_...sql`.

Placeholders ("Coming soon"): Admin screens.

Next, in order: Dashboard with real data, Admin screens and metrics (finalized deals, quote requests, counter-offers;
deal views and report review), hardening and deployment. Angular unit tests need
`NODE_OPTIONS=--no-experimental-webstorage` on Node 26 (see Commands).

## Working agreement
1. Inspect the code, then reply with a SHORT plan and wait for approval before writing code.
2. Build the API and SQL script first (build and tests passing), pause for review, then the Angular side.
3. Run `dotnet build`, `dotnet test` and `ng build` before finishing a step.
4. When done: update "Current progress", Database/README.md and STYLEGUIDE.md where relevant, and tell
   me which scripts to run and what to click to verify.

## Notes
- .NET 8 reaches end of support in November 2026. Plan the move to .NET 10 (LTS) before launch.