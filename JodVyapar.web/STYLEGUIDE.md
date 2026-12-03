# JodVyapar style guide

Every page uses one shared design system. **Do not add colours, pixel sizes or one-off
styles in components.** Use the tokens and shared components below. If something is
missing, add it to the design system first.

| Where | What |
|---|---|
| `src/styles/_tokens.scss` | All design tokens (CSS custom properties) |
| `src/styles/_material.scss` | Angular Material theme mapped onto the tokens |
| `src/styles/_base.scss` | Reset, type scale, focus ring, reduced motion, `jv-` utilities |
| `src/styles/_breakpoints.scss` | Sass breakpoints and the `bp.up()` mixin (no CSS output) |
| `src/app/shared/ui/` | Shared standalone components (barrel: `shared/ui/index.ts`) |
| `src/app/layout/` | Page layouts: `AppShell` (signed in), `PublicLayout` (legal pages) |

Font: **Inter** (400/500/600/700). Icons: **Material Icons** (`<mat-icon>name</mat-icon>`).

## Tokens

Components use only the **semantic** tokens (`--jv-color-*` and the scales). The raw scales
(`--jv-blue-600`, `--jv-grey-200`, …) exist so the semantic layer can point at them. Dark
mode will re-point the semantic tokens under `[data-theme='dark']` (see the end of
`_tokens.scss`). Components won't change.

| Group | Tokens |
|---|---|
| Brand | `--jv-color-primary` (#1556c0), `-primary-hover`, `-primary-pressed`, `-primary-soft` (tinted bg), `-primary-border`, `-on-primary` |
| Surfaces | `--jv-color-bg` (page), `-surface` (cards/inputs), `-surface-muted` |
| Text | `--jv-color-text`, `-text-muted` (secondary, 6.6:1), `-text-subtle` (meta only, 4.7:1), `-text-inverse` |
| Borders | `--jv-color-border` (dividers, cards), `-border-strong`, `-border-input` (3:1, form controls) |
| Status | `--jv-color-{success,warning,error,info}` plus `-soft` (bg) and `-border` variants |
| Brand panel | `--jv-gradient-brand`, `--jv-color-on-brand-{tint,border,muted}` |
| Type | `--jv-font-sans`, `--jv-font-size-{xs,sm,md,lg,xl,2xl,3xl,4xl}` (12 to 36px), `--jv-font-weight-{regular,medium,semibold,bold}`, `--jv-line-height-{tight,snug,normal}`, `--jv-letter-spacing-{tight,wide}` |
| Spacing | `--jv-space-{0,1,2,3,4,5,6,8,10,12,16}` (4px base: `space-4` = 16px) |
| Shape | `--jv-radius-{sm,md,lg,xl,pill}` (inputs/buttons `md`, cards `lg`/`xl`), `--jv-border-width`, `--jv-border-width-strong` |
| Elevation | `--jv-shadow-{xs,sm,md,lg}` |
| Focus | `--jv-focus-outline`, `--jv-focus-outline-offset`: applied globally on `:focus-visible` |
| Loading | `--jv-color-skeleton`, `--jv-color-skeleton-shine` (used by `<app-skeleton>`) |
| Motion | `--jv-duration-{fast,base,slow}`, `--jv-ease`, `--jv-transition-colors`. These are 0 under `prefers-reduced-motion` |
| Sizes | `--jv-icon-size-{sm,md,lg}`, `--jv-control-height`, `--jv-control-height-sm`, `--jv-content-width`, `--jv-landing-width`, `--jv-tile-width(-sm)`, `--jv-prose-width`, `--jv-card-width(-wide)`, `--jv-brand-panel-width`, `--jv-top-bar-height`, `--jv-tab-bar-height`, `--jv-avatar-size-{sm,md,lg}` |

Headings `h1` to `h4` are styled globally. A page has one `h1`, which normally comes from `<app-page-header>`.

### Breakpoints (mobile-first)

```scss
@use 'breakpoints' as bp;   // resolved via stylePreprocessorOptions.includePaths

.thing {
  padding: var(--jv-space-4);
  @include bp.up(sm) { padding: var(--jv-space-6); }   // sm 600, nav 768, md 960, lg 1280
}
```

`nav` (768px) is where the app shell swaps the bottom tab bar for top-bar navigation.
Write the phone layout first, then widen it. Check every page at **360, 768 and 1280**.

### Utilities (`_base.scss`)

`jv-stack` (column, gap 16), `jv-stack-lg` (gap 32), `jv-grid-2` (1 column, 2 from `sm`),
`jv-field-error`, `jv-form-footer`, `jv-text-muted`, `jv-text-small`, `jv-sr-only`.

## Layouts

The root `App` is only a `<router-outlet>`. Each route group brings its own layout (see `app.routes.ts`):

| Routes | Layout |
|---|---|
| `/`, `/browse`, `/products/:id` for signed-out visitors | `PublicShell` (`layout/public-shell/`): sticky top bar (logo, Browse, Sign in, "Get started") and the blue footer (Browse, Privacy Policy, Terms, contact). Pages get the same width and margins as in `AppShell`; a route with `data: { fullWidth: true }` (the landing page) gets the whole width and sets its own. Matched by `visitorMatch`; signed in, the same URLs reach `AppShell` |
| `/auth/*` | Each page wraps itself in `<app-auth-layout>` |
| `/legal/*` | `PublicLayout`: logo bar plus "Sign in" or "Back to JodVyapar" |
| Everything else | `AppShell` (behind `authGuard`) |

### `AppShell` (`layout/app-shell/`)
Wraps every signed-in page. Add a new signed-in page as a child of the shell route in
`app.routes.ts` (lazy `loadComponent`/`loadChildren`, plus a `title`). Never add a second toolbar.
- **Phones (below `nav`):** a slim top bar (logo, user menu) and a fixed bottom tab bar with
  icon + label, an active bar and `aria-current="page"`. It also adds safe-area padding
  (`viewport-fit=cover` is set in `index.html`). Page content gets bottom padding so nothing hides behind the tabs.
- **From `nav`:** the top bar holds the logo, the same nav items, `<app-mode-switcher>` and the user menu.
- **Nav items** come from HELD roles: Home, Search (Buying mode only; sellers have no search), Deals and Profile,
  plus Admin for users who hold the Admin role. Seller-only users see Home, Deals and Profile. Admin-only users
  (no Buyer or Seller role) see just Admin and Profile, with no mode switcher, no add-role prompts and no deal polling.
- **Deals badge:** for Buyer/Seller holders only, the shell starts `DealAttention` (`core/deals/deal-attention.service.ts`), which polls
  `GET deals/attention-count` every 30 seconds while the tab is visible. The Deals item shows the count (red pill,
  with "(3 need your action)" for screen readers). Pages call `attention.refresh()` after a deal action.
- **User menu** (`UserMenu`): name, company, role badges, mode switcher (Buyer + Seller users),
  Profile, Admin and Sign out.
- A "Skip to main content" link appears on keyboard focus.

## Components

Import from `src/app/shared/ui` in lazy-loaded feature pages. In eagerly loaded code (the
`App` root) import the component's own file instead. The barrel would pull every shared
component into the initial bundle.

### `<app-auth-layout>`
Full-screen split layout: a brand panel and a form card. From `md` they sit side by side;
below that you get a compact brand header with the form underneath. Put the page content
(page header, form, footer line) in the slot. Inputs: `wide` (for longer forms). Only for the
`/auth/*` pages, which sit outside the app shell.

### `<app-page-header title subtitle>`
The page's `h1` and an optional subtitle. Project actions with `<div pageHeaderActions>…</div>`.

### `<app-primary-button>`
`label` (required), `loadingLabel`, `type` (`button` | `submit`), `loading`, `disabled`,
`fullWidth`. While `loading` the button is disabled, shows a spinner and sets `aria-busy`.
For `type="button"`, handle `(click)` on the element.

### Button sizes
Every Material button (`mat-flat-button`, `mat-stroked-button`, `mat-button`, and `<app-primary-button>`) is
`--jv-control-height` (48px) tall, set once in `styles/_material.scss`, so a row such as Call + Email or
Accept + Counter + Decline always lines up. Filled and outlined buttons share the same side padding. Never set a
button's height in a component. The only smaller ones (`--jv-control-height-sm`, 40px) are text actions inside
other content:
- `class="jv-banner-action"` for a text button inside `<app-alert-banner>` (Retry, Dismiss, Edit product).
- `class="jv-compact-action"` for a text button inside a list or a line of text (Retry under results, Resend code).
- A Retry inside a field hint (`mat-hint`) is smaller still (`--mat-button-text-container-height: auto`), as in
  `<app-state-city-fields>`.

### `<app-text-field>`
The standard text input, bound to a reactive control:
`[control]` (required `FormControl<string>`), `label`, `type`, `autocomplete`, `inputmode`,
`maxlength`, `placeholder`, `prefix` (e.g. `+91`), `hint`, `[errorMessages]` (validator key
to message), `autofocus` (first field of a page only). Errors appear after blur or submit. They
are announced politely, and server errors set by `applyServerErrors` take priority.
For selects, use `<mat-form-field>` and `<mat-select>` directly. The theme styles them the same way.

### `<app-password-input>`
`[control]`, `label`, `autocomplete` (`current-password` | `new-password`), `[errorMessages]`,
`showRequirements` (live checklist and strength meter, for new passwords), `autofocus`. Includes
an accessible show/hide toggle.

### `<app-code-input>`
Entry for the 6-digit codes the API emails. `[control]`, `label` (default "6-digit code"), `hint`,
`[errorMessages]`, `autofocus`. A single numeric input with `autocomplete="one-time-code"`, so
paste and autofill work; non-digits are dropped. Give the control `Validators.required` and
`Validators.pattern(/^\d{6}$/)` (`CODE_LENGTH` is exported). Put `<app-resend-code>` under it.

### `<app-resend-code [secondsLeft] [sending] (resend)>`
The "Didn't get it? … Resend code" line under a code field. The button counts down while
`secondsLeft` > 0. Drive it with `resendCooldown()` from `core/auth/email-code.ts` (call
`.start()` each time a code is sent), and use `emailCodeErrorMessage(err)` from the same file
for the shared wrong-code and rate-limit messages. Used by Verify Email, Login (email code) and
Reset Password.

### `<app-alert-banner type title dismissible (dismissed)>`
Messages for a form or page: `error` | `warning` | `success` | `info`. Put the text in the slot.
Errors and warnings use `role="alert"`; success and info use `role="status"`.

### `<app-form-section title description>`
A `<fieldset>` with a legend, used to split a form into short groups ("About you", "Account").

### `<app-choice-cards formControlName [options] [multiple] aria-label>`
Large selectable cards. Each option is `{ value, title, description?, icon? }`.
- **Default (radio group):** the value is one option value. Tab moves into the group, arrow keys move and select, and Space/Enter select.
- **`[multiple]="true"` (checkbox group):** the value is an array in option order, such as
  `['Buyer', 'Seller']`. Every card is a tab stop and Space/Enter toggle. Use `Validators.required`
  to require at least one. Show the error in a `jv-field-error` paragraph and link it with `[aria-describedby]`.
  The Register page uses this for "I want to buy" / "I want to sell".

### `<app-state-city-fields [stateControl] [cityControl]>`
The dependent State and City selects (two columns from `sm`). They load states, and picking a
state clears the city and loads that state's cities. Each list shows loading, empty and
error-with-Retry hints. If the controls already have values (an edit form), the saved city is
kept. Server errors on `stateId` / `cityId` show under the fields. Used by Register and Edit profile.

### `<app-avatar [name] size>`
Round initials ("Asha Patel" gives AP). `size` is `sm` (top bar), `md` (default, menus) or `lg` (profile header).
Decorative (`aria-hidden`), so always show the name as text nearby.

### `<app-badge variant icon>`
A small pill. `variant` is `neutral` | `primary` | `success` | `warning` | `info`. Text goes in the slot.
Use `success` with `icon="verified"` for verified states, and `info` with `icon="schedule"` for "Coming soon".

### `<app-role-badges [roles]>`
One badge per role: Buyer (info, shopping bag), Seller (primary, storefront), Admin (warning).
Pass `auth.roles()` or a profile's `roles`, which are already in display order.

### `<app-empty-state icon title message headingLevel compact>`
The standard "nothing here" block, also used for not-found, 403 and "Coming soon" pages. Use
`[headingLevel]="1"` when it is the whole page, and `[compact]="true"` inside a card. Put buttons in
`<div emptyStateActions>` and an optional badge in `[emptyStateBadge]`. Always give the user a way
forward (for example "Back to home").

### `<app-skeleton shape width>`
Grey shimmer placeholder. `shape` is `text` | `title` | `circle` (avatar) | `block` (a card).
`width` is a max-width such as `'60%'`. Skeletons are `aria-hidden`, so put `aria-busy="true"` and a
`jv-sr-only` "Loading …" status on the container. The shimmer stops under reduced motion.

### `<app-mode-switcher [fullWidth]>`
The Buying / Selling segmented control. It renders **nothing** unless the user holds both Buyer and
Seller, so you can place it anywhere without a condition. It calls `auth.setMode()`. Used in the
desktop top bar, the user menu (`fullWidth`) and the Roles section of My Profile.

### `ConfirmDialog` and `confirm(dialog, data)`
A short yes/no question in a `MatDialog`: `confirm(this.dialog, { title, message, confirmLabel, cancelLabel? })`
returns `Observable<boolean>`. Cancel, Esc and the backdrop all mean no. Use it for "Add the Seller role?"
and "Discard your changes?".

### `<app-category-fields [parentControl] [categoryControl]>`
The dependent Category and Subcategory selects, laid out like `<app-state-city-fields>`. Changing the
category clears the subcategory; saved values are kept on an edit form. Server errors on `categoryId` show under it.

### `<app-unit-field [control]>`
The unit of measure select, with loading, empty and error-with-Retry hints.

### `<app-business-type-field [control]>`
"Type of business" select (Farmer or FPO, Individual or sole trader, Company or firm, Other) bound to a
`FormControl<string>`; farmers get a hint about verifying with a land record or FPO certificate. Use it with a
"GSTIN (optional)" `<app-text-field>` and `gstinValidator` / `normalizeGstin` from `core/profile/profile.models.ts`
(Register and Edit profile).

### `<app-keyword-chips-field [control]>`
Keywords as chips, bound to a `FormControl<string[]>`. Enter, a comma or leaving the field adds one. Values are
normalized the same way as the API's `KeywordNormalizer`, up to 10.

### `<app-image-picker [(images)] [max]>`
Choose images by tap or drag and drop, with previews and remove. Checks type and size in the browser. It only
tracks the selection: items with `file` are new, items with `id` are already saved. The page uploads and deletes on save.

### `<app-listing-card title category facts description showImage imageUrl headingLevel link (opened)>`
One product in a list. `facts` is a `ListingFact[]` (`productFacts()` in `core/listings/listing-format.ts`; it
accepts any object with the fields it needs, including search cards).
Slots: `[listingBadge]` (a status or match badge), `[listingExtra]` (seller line, match reasons) and
`[listingActions]` (buttons). Use `[headingLevel]="3"` when the list sits under an `h2`.
With `link` (a router link), the title link stretches over the whole card, the card gets a hover state and
the focus ring, and `opened` fires on click. Links and buttons in the slots stay separately clickable.

### `<app-match-badge [score] [label]>`
How well a result matches: `Best` gives a success pill "92% Best Match", `Good` a primary pill "78% Good Match",
and `None` a subtle "45% match" with no label. The label always comes from the API (its thresholds are in
configuration); never work it out in the UI. `matchBadgeText()` gives the same text.

### `<app-match-reasons [reasons]>`
The API's short match reasons (at most 4, positive first) as small chips: tinted with a tick when positive,
plain otherwise. Renders nothing for an empty list.

### `<app-trust-badges [flags] [email]>` and `trustBadges(flags)`
`shared/ui/trust-badges/`. The verification badges anyone may see for a seller or deal party, in order: "Email
verified", "Documents verified", then "GSTIN verified" or "GST provided" (GST is optional, so a missing GSTIN shows
nothing). Never the document, its type or the GSTIN itself. `[email]="false"` leaves out "Email verified". Projected
content (such as a "Member since" badge) follows the badges. Used by `SellerCard`, `SellerLine` (as ticks), the deal
page's counterparty and My Profile's header.

### `<app-verification-status-chip [status]>`
Document verification of a user or one document: Not verified (neutral), Under review (info), Verified (success),
Not approved (warning).

### `<app-outcome-chip [outcome]>`
The outcome of a finalized deal: Awaiting outcome (warning), Completed (success), Fell through (neutral). Shown next
to `<app-deal-status-chip>` on finalized deals (deal cards, admin lists and detail).

### `<app-seller-line [seller]>` and `<app-seller-card [seller]>`
`shared/ui/seller-summary/`. The seller of a product as buyers see it (`SellerSummary`: city, state, verification
flags and member-since only). Identities are hidden until a deal is finalized, so there is never a name, company,
contact detail or profile link. `SellerLine` is the result-card version ("Seller in Pune, Maharashtra", a "GSTIN
verified" / "Documents verified" / "GST provided" ticks, "Member since"). `SellerCard` is the "About the seller" panel on the product page; put the
`<app-request-quote-button>` inside it (the slot) unless it's the viewer's own product.

### `<app-deal-status-chip [status] [isMyTurn]>`
A deal's status as a badge: Open (info), Finalized (success), Declined and Cancelled (neutral), Expired (warning).
On an open deal with `isMyTurn`, it says "Your move" (primary) instead.

### `<app-time-left [expiresAt] prefix>`
"Expires in 2d 4h" with a clock icon, in warning colours under 12 hours, "Expired" once passed. Updates itself every
30 seconds. Use it for any open offer; `timeLeft()` in `core/deals/deal-format.ts` gives the same text.

### `<app-results-list [status] [count] [totalCount] [error] [loadingMore] [loadMoreError] [columns] (retry) (loadMore)>`
A grid of result cards with the standard states: skeletons (`status` `loading`), an error banner with Retry
(`error`), the `<div resultsEmpty>` slot when `count` is 0, and a "Load more" button while `count < totalCount`
(with its own inline error and Retry). Project the cards as `<li>` elements. `columns` is 2 (beside a filter panel)
or 3 (full width) from `md`. Optional `errorTitle` and `loadingLabel` change the wording.

### `<app-status-badge [status]>`
A product's status: Active (success), Paused (warning).

### `<app-pager [page] [pageSize] [totalCount] (pageChange)>`
Previous, "Page 1 of 3" and Next under a list. Renders nothing when there is only one page.

### `<app-stat-card label value [current] [previous] previousLabel hint [highlight]>`
A metric tile. `value` is the formatted text; give `current` and `previous` numbers to show the change
("+50% vs previous period", green up / red down; "New (was 0)" when the previous value is 0). `highlight` marks the
headline metric (finalized deals).

### `<app-data-table caption [columns] [rows] [status] [error] [page] [pageSize] [totalCount] (retry) (pageChange)>`
Admin lists. A real `<table>` from `md`, a list of cards below it (`hideOnCard` drops a column from cards). Loading,
error (with Retry) and empty states (`emptyIcon`, `emptyTitle`, `emptyMessage`) are built in, plus the pager.
Columns with `sortValue` sort the current page on click (`aria-sort` set). Custom cells:
`<ng-template appCell="key" let-row>...</ng-template>`; otherwise `row[key]` is shown.

### `<app-date-range-picker [range] (rangeChange)>`
Last 7 days, Last 30 days or Custom (two dates and Apply, validated: start before end, at most 366 days). Dates are
`yyyy-MM-dd` whole days in India time; helpers `todayInIndia()`, `lastDays(n)` and `rangeDays(range)`.

### `<app-funnel-chart [steps]>` and `<app-line-chart title [points]>` (`shared/ui/charts/`)
Plain CSS/SVG, no chart library. The funnel shows each step's count, a bar relative to the first step and the
conversion from the step before. The line chart draws SVG shapes only (labels are HTML, so they never stretch) and
has a screen-reader summary (total, range, peak). Colours come from tokens.

### `askReason(dialog, data)` (`ReasonDialog`)
A confirmation that needs a reason (suspend, hide): emits the trimmed reason, or nothing when cancelled. Use
`destructive: true` for the red confirm button.

### `<app-product-tile [product] headingLevel>`
`shared/ui/product-tile/`. A compact, read-only `PublicProductCard`: 4:3 photo (`loading="lazy"`, fixed ratio so nothing
jumps; an icon when there is none), subcategory, title (2 lines), "₹140 – ₹180 / kg", "Min. order 50 kg", location and
the seller's trust badges (without "Email verified", which every visible seller has). The whole card links to
`/products/:id`. No score and no buttons: use it in landing / Home rows, never in the buyer search.

### `<app-category-tile name icon countLabel overline link [queryParams]>`
`shared/ui/category-tile/`. A link tile with an icon square, an optional overline (the industry of a subcategory), the
name and "12 products". Icons come from `categoryIcon(slug)` (`core/public/public-catalog.models.ts`), which falls back
to a generic icon for categories added later.

### `<app-discovery-section heading headingId subtitle [status] [empty] [error] layout seeAllLink (retry)>`
`shared/ui/discovery-section/`. A titled section around `<li>` tiles: skeleton tiles while loading, a compact error
with Retry, and **nothing at all when loaded with no items** (sections hide themselves). `layout="rail"` (default)
scrolls sideways on phones (tiles `--jv-tile-width` wide) and becomes a grid from `md`; `layout="grid"` is always a grid
(2 columns at 360px). Pair it with `loadable()` (see Patterns).

### `<app-logo-mark size variant showWordmark>`
`size` is `sm` | `md` | `lg`. Use `variant="inverse"` on blue backgrounds.

## Search and matching

Buyer product search. Feature code lives in `features/search/`; models, the API client and URL helpers in `core/search/`.

- **Buyers only.** `/search` is guarded by `roleGuard('Buyer')` and calls `GET search/products` (the API checks the
  held Buyer role too). Sellers have no search and no view of buyers (they have the read-only `/browse`, see Public
  pages); the Search nav item shows only in Buying mode.
- **The URL is the state.** Text, filters and sort are query params (`q`, `categoryId`, `stateId`, `cityId`,
  `priceMin`, `priceMax`, `priceUnitId`, `sort`), read with `filtersFromParams()` and written with `filtersToParams()`
  (`core/search/search-filters.ts`). Bad values fall back to "not set", so a pasted link always works. Typing
  searches after 400 ms (`replaceUrl`, so typing doesn't fill the history); Enter searches straight away.
- **Nothing to search for:** with no text and no filters the page shows "Search for what you need" and does not
  call the API. Home's search bar (Buying mode) opens `/search?q=...`.
- **Filters:** `SearchFiltersForm` (category then subcategory, state then city, price range with a "Price per" unit
  select) sits in a sticky side panel from `md`. Below `md` a "Filters" button with the active count opens the same form in a bottom sheet
  (`openFilterSheet()`). Nothing changes until Apply. Active filters show as removable chips, plus a sort select.
- **Price unit:** "Price per" offers the units grouped by type (`unitOptionGroups()`: Weight, Volume, Length, Area,
  Count, then "Other (no conversion)" for box, carton and set), one choice at a time; default "Any unit" (each
  product's own unit, as before). With a unit the API compares prices per base unit and hides products of other unit
  types; the chip reads "Price ₹18 – ₹25 per kg" and the results show "2 results hidden: different unit type" with a
  "Show all units" button. Deals always stay in the seller's unit; the quote dialog never asks for one.
- **Result cards:** `ProductResultCard` (`features/search/result-cards.ts`): match badge and reasons, `SellerLine` and
  `RequestQuoteButton` (see Deals). Opening one goes to `/products/:id` and calls `SearchService.matchOpened()` (fire and forget).
- **Paging:** "Load more" appends the next page (`<app-results-list>`); a new search starts again at page 1.
- **Product page** (`/products/:id`, `GET products/{id}/public`) is read-only and extends `ListingDetailBase` (loading,
  not-found, error with Retry). The seller is anonymous (`SellerCard`, with "Request quote" inside, and a Report
  button below). On your own product (`isOwn` from the API) it shows an info banner with Edit instead, and no
  Request quote or Report; sellers reach it from "Preview" on My products.

## Public pages and discovery

Visitors (signed out) can browse without an account; signing in is needed only to request a quote. Feature code lives
in `features/public/`; the API client and models in `core/public/`.

- **Routes.** `app.routes.ts` starts with a `PublicShell` group behind `visitorMatch` (a `CanMatchFn`): `/` (landing),
  `/browse` and `/products/:id`. For a signed-in user it doesn't match, so the router falls through to `AppShell`:
  `/` is Home (admin-only users go to `/admin`), `/browse` is the same page inside the shell, `/products/:id` the
  signed-in product page. Everything else stays behind `authGuard` (a visitor on `/deals` goes to sign-in).
- **Landing page** (`LandingPage`): hero on `--jv-gradient-brand` (headline, search that opens `/browse?q=` or, when
  the text is exactly a category name, `/browse?categoryId=`; "Start buying" / "Start selling" open Register with
  `?role=`), then `<app-discovery-sections order="landing">`, How it works (3 steps and the contact-details note),
  Why JodVyapar (identity protected, verified businesses, no commission in the pilot) and a final call to action.
- **Discovery sections** (`DiscoverySections`): Explore by industry (industries with products only), Popular categories
  (subcategories), Trending products and Recently added ("See all" opens `/browse?sort=newest`), each a
  `<app-discovery-section>`. `order="home"` puts industries last. Category tiles open `/search?categoryId=` for Buyer
  holders and `/browse?categoryId=` for visitors and seller-only users. Signed in, the API leaves out your own products.
- **Home** shows the same sections under the actions and "Deals needing your action", in both modes.
- **Browse** (`/browse`) is `SearchPage` with route data `browse: true`: the public catalogue, `PublicResultCard`
  (no match badge, no button), sort "Relevance" or "Newest", and with no text and no filters it lists the newest.
- **Request quote for visitors.** `RequestQuoteButton` shows "Sign in to request a quote" (to
  `/auth/login?returnUrl=/products/{id}?quote=1`) and "New here? Create a free account" (Register with `role=Buyer`
  and the same `returnUrl`, which Register passes on to Verify email). Back on the product, `?quote=1` (bound to the
  page's `quote` input) sets `autoOpen`: the form opens once for a Buyer and the parameter is removed. A seller-only
  user sees "add the Buyer role on your profile" instead. Visitors get no Report button.
- **SEO.** Each public route has a `title` and `data.description`; `SeoService` (started by the root `App`) writes the
  meta description after each navigation, and the product page sets its own ("Turmeric powder, ₹140 – ₹180 per kg …
  from a seller in Chennai"). `index.html` has a default title and description; `public/robots.txt` and
  `public/sitemap.xml` list the public pages (replace the placeholder host before launch). There is no server-side
  rendering: Google runs the JavaScript (late), other crawlers and link previews see only `index.html`, and product
  pages are not in the sitemap.

## Deals

Feature code lives in `features/deals/`; models, the API client, formatting and the attention count in `core/deals/`.
The API decides everything (membership, whose turn it is, `availableActions`, whether contact details are sent); the
UI only shows it. Never work out the rules in the UI.

- **Request quote:** `<app-request-quote-button [product]>` (`request-quote.ts`) on result cards and the product page.
  It shows only for users holding the Buyer role and opens `RequestQuoteSheet` (dialog or bottom sheet): quantity in
  the product's unit, optional target price (blank = "price open"), quality, note, delivery state and city (prefilled
  from the profile; the location fields render only after the prefill), and an optional needed-by date. It shows the
  live total, a "Below minimum order" notice and the no-contact-details hint, then opens `/deals/:id` with a router
  `state.notice` ("Quote request sent…", or "You already have an open deal…" when `existing`).
- **Deals tab** (`/deals`, `DealsPage`): a segmented control (Needs my action, Waiting on them, Finalized, Declined and
  expired; the API bucket is still `closed`)
  kept in `?bucket=`, the attention count on the first segment, `<app-deal-card>` items in `<app-results-list>`, an
  empty state per segment, and a silent refresh every 30 seconds.
- **`<app-deal-card [deal]>`:** deal number, product image and title, "You are the buyer/seller", the other party as
  "Seller in {City}, {State}" (company once finalized), quantity, price (or "Price open"), total, quality, the status
  chip and the time left. The whole card links to the deal; "Your move" cards get a primary border.
- **Deal page** (`/deals/:id`, `DealPage`): header with the product snapshot, status and the anonymous counterparty;
  the current offer with the actions in `availableActions` (Accept, Counter, Decline; or "Waiting for the seller to
  reply" with the time left and Cancel); `<app-counter-form>` inline (quantity, price, quality and note only,
  prefilled, live total, counters left); `<app-offer-timeline>` (every offer, changed terms highlighted and announced
  as "changed"); and a Report button. Accept, Decline and Cancel always confirm first; Accept explains that it
  finalizes the deal and reveals contact details. A 409 (the other party moved, the offer expired) reloads the deal
  and shows the API's reason in an info banner.
- **Finalized:** a green "Deal finalized" panel with the agreed terms and `<app-summary-pdf-button>` ("Download summary
  (PDF)", fetched with the token and saved as `JodVyapar-Deal-JV-000123.pdf`; also on the admin deal detail and summary
  page), `<app-contact-details-card [contact] [role]>` (name, company, mobile and email as `tel:` / `mailto:` links with
  Call and Email buttons, GSTIN and location), and `<app-deal-outcome [deal] (updated)>`: "Did this deal go through?"
  with the outcome chip, who reported it and the reason, "Mark as completed" (confirms only when changing an answer) and
  "Mark as fell through" (`askReason`, 200 characters, no contact details). Either party can change it; the last
  answer wins. Deal cards show the outcome chip on finalized deals.
- **Report:** `<app-report-button targetType targetId>` (`report.ts`) opens `ReportSheet` (reason radio group,
  optional details) and thanks the user with a snackbar. A duplicate report counts as success.
- **Home:** `<app-home-deals-section>` ("Deals needing your action", up to 3 cards, "View all deals") in both modes. It
  reloads whenever the attention count changes, so it needs no timer of its own.
- **Copy:** say "buyer" and "seller", never a name, until a deal is finalized. Prices are "₹135 / kg"; an open price
  is "Price open"; totals appear only when there is a price.

## Profile verification

- **Register and Edit profile:** `<app-business-type-field>` (required on Register) and "GSTIN (optional)".
- **My Profile:** "Type of business" and "GSTIN (optional)" rows, the header's `<app-trust-badges>`, and
  `<app-verification-card [businessType]>` (`features/profile/verification-card.ts`) for users with company details:
  status chip, guidance (farmers: land record or FPO certificate), the rejection reason, the user's documents
  (Download, and Remove while pending or rejected) and, until approved, the upload form: document type (the API's list,
  with "Don't upload Aadhaar…"), one file by tap or drag and drop (name and size, removable), checked in the browser
  with `documentFileProblem()` (PDF/JPG/PNG, size) before the API checks the content. At most `maxDocuments` pending or
  approved at once.
- Files are private: always fetched with the token (`HttpClient`, `responseType: 'blob'`) and saved with `saveBlob()` /
  `fileNameFrom()` from `core/files/download.ts`; never an `<a href>` or `<img src>` to the API.

## Roles and active mode

A user holds **Buyer, Seller or both** (Admin is separate and is never self-assignable). The
*active mode* only decides which tools the UI shows. **Permissions never depend on the mode.** The
API checks the roles in the JWT, and route guards check held roles.

Use the helpers on `AuthService` (`core/auth/auth.service.ts`). Never read localStorage or the token yourself:

| Helper | Use it for |
|---|---|
| `roles()` | Every role held, in display order (`['Buyer', 'Seller']`) |
| `hasRole(...roles)` | Show or hide things that need a role (the Admin nav item); true if any one is held |
| `activeMode()` | `'Buyer'`, `'Seller'` or `null` (Admin-only). Drives Home cards and other mode-specific UI |
| `canSwitchMode()` | True only for Buyer + Seller users (`<app-mode-switcher>` already checks it) |
| `setMode(mode)` | Switch mode. Ignored unless the role is held, and stored per user on this device (`jv.mode.<userId>`) |
| `addRole(role)` | POST `/profile/me/roles`. It replaces the session with the fresh token and switches to the new mode |

How the mode is chosen:
1. If the stored mode is a role the user holds, use it.
2. Otherwise use Buyer if they hold it. This is the default for Buyer + Seller users.
3. Otherwise use Seller. Admin-only accounts get `null`.

The function is `resolveActiveMode()` in `core/auth/active-mode.ts`.

- **Protecting a route:** use `canActivate: [roleGuard('Seller')]`. Without the role, the user lands
  on `/forbidden` (Admin-only users land on `/admin` instead). Never guard on `activeMode()`.
- `hasMarketplaceRole()` / `isAdminOnly()` on `AuthService` decide the Admin-only experience;
  `marketplaceHomeGuard` sends Admin-only users from Home (and the landing after login) to `/admin`.
- **"Add Buyer/Seller role" buttons:** use `RoleActions` (`core/profile/role-actions.service.ts`).
  `missingRole()` returns the role to offer, `addRole(role)` handles the confirmation, the call and
  the snackbar, and `adding()` drives `[loading]`.

## Admin area (`features/admin/`)

- Lazy `/admin` (`ADMIN_ROUTES`, guarded by `roleGuard('Admin')`) inside `AdminLayout`: a side nav from `md`,
  scrollable pills on phones. Pages: Overview, Users, Products, Deals, Verifications, Reports, Categories, Audit log. The printable
  deal summary (`/admin/deals/:id/summary`) sits outside the shell so only the A4 document prints.
- All calls go through `AdminService` (`core/admin/`). Shared page classes are in `admin-pages.scss`
  (`.page`, `.toolbar`, `.filters`, `.panel`, `.details`, `.actions`, `.danger`, `.muted`, `.small`, `.block`...).
- **Lists:** extend `AdminListBase<T>`: name `filterKeys`, implement `fetch(values)`. Filters and page live in the
  URL (`filter(key)`, `setFilters({...})` resets to page 1, `clearFilters()`, `setPage(n)`, `reload()`), and
  `status`/`rows`/`totalCount` feed `<app-data-table>`. 20 per page.
- **Detail pages:** extend `ListingDetailBase<T>` (loading, not found, error).
- **Actions:** every destructive or visibility-changing action asks first (`confirm` or `askReason`), then runs
  through `AdminActionRunner.run(request, doneText, onSuccess, onSettled)`, which shows the snackbar and maps API
  `code`s to messages (`adminErrorMessage`).
- **Verifications:** `/admin/verifications` (queue by status in the URL, Pending oldest first) and
  `/admin/verifications/:userId`: details, documents, an inline viewer (image or PDF from an object URL of the fetched
  blob, released on change), Approve (`confirm`) and Reject (`askReason`, destructive). Overview shows "Verifications
  to review" with a link, and "After finalization": completed deals, completion rate, fell through and outcome not
  reported. The deals list filters and shows the outcome; the deal detail shows it with its change history.
- Admin pages may show full identities; nothing else in the app may (see "Deals").

## Patterns

- **`loadable(request, empty)`** (`core/public/loadable.ts`): a request as a signal (`state().status` loading, ready or
  error, `value`, `error`) with `reload()`. Call it in a field initializer. Used by the discovery sections.

**Forms**
- Use `novalidate` with `(ngSubmit)` on `[formGroup]` forms, so Enter submits the form. A plain `<form>` with a
  single `FormControl` (the search bars) has no NgForm, so use `(submit)` and call `event.preventDefault()`.
- If the form is invalid, call `markAllAsTouched()` and then `focusFirstInvalid(host)` (from `core/forms/focus-invalid.ts`).
- On a server error, set the message with `applyServerErrors(form, err)`. It puts field errors on the matching controls; show whatever it returns in an `<app-alert-banner type="error">`.
- Disable the submit button with `[loading]` while the request runs.
- Messages are short and friendly: say what to do ("Please enter your email address."), never what the user did wrong.

**Loading, empty and error.** Use the same three states everywhere:
- **Loading:** a small `mat-spinner` with text ("Loading cities…"). For a page whose layout is known
  (profiles, forms), use `<app-skeleton>` shapes in that layout. For a button, use `[loading]`.
- **Empty:** a plain sentence saying what's missing ("No cities listed for this state yet."), never a blank area.
- **Error:** say what failed and give a **Retry** action. Inside a field, use a `mat-hint` in the error colour with a text button. For a page or form, use `<app-alert-banner type="error">`. Get the
  text with `errorMessage(err)` (`core/forms/form-errors.ts`).
- **Not found:** a full-page `<app-empty-state [headingLevel]="1">` with a way back.

Lookup lists use a `ListStatus` signal (`'idle' | 'loading' | 'ready' | 'empty' | 'error'`) to
drive these states. See `<app-state-city-fields>`.

**Listings.** A paged list extends `ListingListBase` (`core/listings/`): implement `fetch(page)` and use `status()`,
`items()`, `busyId()`, `runAction()`, `confirmAction()` and `confirmDelete()`. A listing form extends `ListingFormBase`,
which handles add vs edit by route `id`, the "More details" panel (it opens when a field inside has an error) and the
unsaved-changes warning. Lists and forms share `features/catalog/listing-pages.scss`.

**Unsaved changes.** An edit page implements `HasUnsavedChanges.confirmLeave()`, and its route sets
`canDeactivate: [unsavedChangesGuard]`. If the form is dirty, `confirmLeave()` asks with `confirm()`
("Discard your changes?"). The page also listens to `window:beforeunload`. See `EditProfilePage`.

**Dialog or bottom sheet.** A short form opened from a page (Request quote, Report) is a dialog from `md` and a
bottom sheet below it: open it with `openResponsive(dialog, sheet, Component, data)` and, inside the component, use
`injectOverlay()` for the data and a `close(result)` that works either way (`core/layout/responsive-overlay.ts`).
Give the component `role="dialog"`, an `aria-labelledby` heading, a close button and
`width: min(var(--jv-card-width-wide), 100%)`.

**Polling.** Data that the other party can change (deals) refreshes with `pollWhileVisible()`
(`core/polling/poll-while-visible.ts`): every 30 seconds while the tab is visible, nothing while hidden, at once when
it becomes visible again. Refresh silently (keep what's on screen), and when something changed, say so in an info
banner ("The seller just responded.") rather than swapping content under the user. No SignalR.

**Success:** after an action that navigates away, show `MatSnackBar` with a short confirmation
(for example "Welcome to JodVyapar, Asha! Your account is ready.").

**Accessibility**
- Every input has a visible label.
- Don't remove the global `:focus-visible` ring.
- Icons next to text get `aria-hidden="true"`. Icon-only buttons need an `aria-label`.
- Links that open in a new tab say so to screen readers (`<span class="jv-sr-only"> (opens in a new tab)</span>`).
- Text must meet WCAG AA contrast: use `--jv-color-text-muted` or darker on white.

## Building a new page

```ts
@Component({
  imports: [ReactiveFormsModule, PageHeader, TextField, PrimaryButton, AlertBanner],
  template: `
    <app-page-header title="Add a product" subtitle="Buyers see this on your profile." />
    <form [formGroup]="form" (ngSubmit)="save()" novalidate class="jv-stack">
      @if (error(); as message) { <app-alert-banner type="error">{{ message }}</app-alert-banner> }
      <app-text-field [control]="form.controls.name" label="Product name" [autofocus]="true" />
      <app-primary-button type="submit" label="Save" [loading]="saving()" />
    </form>
  `,
})
```

Page styles should only arrange things, using flex or grid with token gaps. If you're about
to write a colour, shadow or radius in a component, use a token, or add one to `_tokens.scss`.
