# JodVyapar database scripts

The schema is managed with plain SQL scripts. EF Core is used only for data access and **never**
creates or changes tables (no migrations, no `EnsureCreated`).

| Script | What it does | Re-runnable |
|---|---|---|
| `01_CreateTables.sql` | All tables, keys, foreign keys, unique constraints, defaults and indexes | Yes (`IF NOT EXISTS`) |
| `02_SeedData.sql` | Roles (Buyer, Seller, Admin), all states/UTs, major cities, starter category tree | Yes (`MERGE` on fixed GUIDs) |
| `03_ProfileAboutAndActivityEvents.sql` | Adds `CompanyProfiles.About` (nvarchar(500), nullable) and the `ActivityEvents` log table with its indexes | Yes (`COL_LENGTH` / `IF NOT EXISTS`) |
| `04_Products.sql` | `Units` (with 14 seeded rows), `Products`, `ProductImages` and their indexes | Yes (`IF NOT EXISTS` / `MERGE` on fixed GUIDs) |
| `05_SearchAndMatching.sql` | Adds `ActivityEvents.Metadata` (nvarchar(500), nullable, short JSON) and the `(Status, CreatedAt)` index on `Products` used by buyer search | Yes (`COL_LENGTH` / `IF NOT EXISTS`) |
| `06_RemoveRequirements.sql` | New business model: drops the old `Requirements` table (if present) and deletes activity events of removed features (requirements, public profile views, seller-side search and matches) | Yes (`DROP TABLE IF EXISTS`; the cleanup finds nothing the second time) |
| `07_Deals.sql` | Deals: the `DealNumberSequence` (deal numbers `JV-000001`, ...), `Deals` (with the product snapshot, agreed terms, one-open-deal-per-buyer-and-product filtered unique index), `DealOffers` and `Reports` | Yes (`IF OBJECT_ID(...) IS NULL` / `IF NOT EXISTS`) |
| `99_DropAll.sql` | **Dev only.** Drops every JodVyapar table for a clean reset | Yes |

The admin user is not in these scripts. The API creates it at startup from `AdminSeed:Email` /
`AdminSeed:Password` (user-secrets), once the tables exist.

## Run order

New database: `01` → `02` → `03` → `04` → `05` → `06` → `07`. Then start the API.

Existing database: run only the scripts you haven't run yet, in order (for example just `07`).

Reset a local database: `99` → `01` → `02` → `03` → `04` → `05` → `06` → `07`. On a database that still has
`Requirements` (created by the old `04`), run `06` before `99`, because `99` no longer drops it.

## How to run

The examples use the local database from the API's connection string (`localhost`, `JodvyaparDB`).
Create the database once if it doesn't exist: `CREATE DATABASE JodvyaparDB;`

**SSMS / Azure Data Studio:** connect, select the `JodvyaparDB` database, open each script in order
and execute (F5).

**sqlcmd** (from the repo root):

```powershell
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/01_CreateTables.sql
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/02_SeedData.sql
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/03_ProfileAboutAndActivityEvents.sql
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/04_Products.sql
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/05_SearchAndMatching.sql
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/06_RemoveRequirements.sql
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/07_Deals.sql

# Clean reset (dev only): drop everything, then run 01 to 07 again
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/99_DropAll.sql
```

`-E` uses Windows authentication (use `-U <user> -P <password>` for SQL logins), `-C` trusts the
server certificate, and `-b` stops on the first error.

## Rule for schema changes

**Every future schema change gets a new numbered script**: `08_<Description>.sql`,
`09_<Description>.sql`, and so on. Never edit a script that has already been run on a shared
database. (The one exception so far: when Requirements was removed, `04` and `05` were edited so a
fresh database never has it, and `06` removes it from databases built with the old scripts.)

- Make new scripts idempotent too (`IF COL_LENGTH(...) IS NULL`, `IF NOT EXISTS (...)`).
- Update the EF Core mapping (`Features/*/*EntityConfigurations.cs`) in the same change so the
  two match exactly: table, column, type, length, nullability.
- Add any new tables to `99_DropAll.sql` (children before parents).
- The API tests build their database from every numbered script in this folder, in order, so a
  script that doesn't match the mapping fails the test run.

## Demo data (`demo/`)

For trying buyer search locally, or for a client demo on a real server. **Remove it before
the site goes public.** These scripts are not numbered: the normal run order and the API tests never
run them.

| File | What it does |
|---|---|
| `demo/DEMO_SeedData.sql` | 7 demo users (`@example.com`) and 22 products across several categories, states and price ranges, for strong, near and no matches in buyer search |
| `demo/DEMO_SeedDeals.sql` | **Dev/demo only.** 8 deals between the demo users in every state: open on each side (one expiring in about 5 hours, one below the minimum order, one with an open price, one at the counter cap), finalized, declined, cancelled and expired. Run after `DEMO_SeedData.sql` |
| `demo/DEMO_RemoveData.sql` | Removes the demo users and **everything they did**: their products (including ones added live during the demo), deals and offers (theirs, and any deal on a demo product), reports, images, sign-in codes, and activity events by them or about them |
| `demo/New-DemoPasswordHash.ps1` | Turns the password you choose for the demo users into the hash the seed script needs. No password is stored in any file |

Both SQL scripts take `ConfirmDatabase`: the name of the database you mean to change. If you are
connected to a different database, they stop without changing anything. Both run in one transaction,
so they change everything or nothing, and both are safe to run again.

### Add the demo data

Run scripts `01` to `07` first. Then, from the repo root:

```powershell
# 1. Choose the demo password (typed twice, never shown or saved). Prints a hash.
#    If Windows says the script "is not digitally signed", allow scripts for this window only first:
#    Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\Database\demo\New-DemoPasswordHash.ps1

# 2. Seed. Replace <server>, <database> and <hash>. Use -U <login> instead of -E for a SQL login (sqlcmd asks for the password).
sqlcmd -S <server> -E -C -d <database> -b -v ConfirmDatabase="<database>" DemoPasswordHash="<hash>" -i Database\demo\DEMO_SeedData.sql
```

For demo deals as well (optional, after step 2):

```powershell
sqlcmd -S <server> -E -C -d <database> -b -v ConfirmDatabase="<database>" -i Database\demo\DEMO_SeedDeals.sql
```

The deal timers are relative to when the script runs, so re-seed on a fresh database before a demo.

Every demo user then signs in with that password: `dev.buyer1@example.com`, `dev.buyer2@example.com`,
`dev.seller1@example.com`, `dev.seller2@example.com`, `dev.seller3@example.com` and
`dev.both@example.com` (Buyer + Seller). The `@example.com` inboxes don't exist, so use password sign-in,
not email codes. The header of the seed script lists what to look for during the demo.

**SSMS / Azure Data Studio:** turn on SQLCMD mode (SSMS: Query > SQLCMD Mode), add these two lines at the top
of the opened script, and run it (`DEMO_SeedDeals.sql` and `DEMO_RemoveData.sql` need only the first line):

```sql
:setvar ConfirmDatabase "<database>"
:setvar DemoPasswordHash "<hash>"
```

To get the hash onto the clipboard and check it in one go (PowerShell, repo root):

```powershell
$h = .\Database\demo\New-DemoPasswordHash.ps1; $h | Set-Clipboard; "$($h.Length) characters, starts with $($h.Substring(0,12))"
```

It must say `82 characters, starts with AQAAAAIAAYag`. Paste it between the quotes, on one line.

If a demo script stops, nothing was changed. The message says what to fix:

| Message starts with | Fix |
|---|---|
| "Stopped: SQLCMD mode is off" | Turn on Query > SQLCMD Mode and add the `:setvar` lines |
| "Stopped: connected to database ..." | Select the right database, or correct `ConfirmDatabase` |
| "Stopped: DemoPasswordHash is not a hash ..." | Paste the full 82-character hash from the helper, nothing else |
| "Stopped: run DEMO_SeedData.sql first" | Seed the users and products before the demo deals |

For a client demo, use a password that isn't used anywhere else, and share it only with the people presenting.

### Remove the demo data (before going public)

```powershell
sqlcmd -S <server> -E -C -d <database> -b -v ConfirmDatabase="<database>" -i Database\demo\DEMO_RemoveData.sql
```

It prints `ImageFileToDelete` paths first. If any images were uploaded to demo products during the demo, delete those
files from the API's file storage folder (`FileStorage:RootPath`). The rows are already gone. The last line
gives the counts removed. Running it again prints zeros.

Real accounts are never touched: a demo user must have an Id starting `de500000-0000-4000-8000-` **and** an
`@example.com` email. An account someone registered by hand during the demo, with a real email, is a
real account. Remove it separately if needed.

**When a later feature adds a table that points at users or products (Deals, for example), add it to
`DEMO_RemoveData.sql` in the same change.**
