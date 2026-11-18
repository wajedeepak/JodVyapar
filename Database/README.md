# JodVyapar database scripts

The schema is managed with plain SQL scripts. EF Core is used only for data access and **never**
creates or changes tables (no migrations, no `EnsureCreated`).

| Script | What it does | Re-runnable |
|---|---|---|
| `01_CreateTables.sql` | All tables, keys, foreign keys, unique constraints, defaults and indexes | Yes (`IF NOT EXISTS`) |
| `02_SeedData.sql` | Roles (Buyer, Seller, Admin), all states/UTs, major cities, starter category tree | Yes (`MERGE` on fixed GUIDs) |
| `03_ProfileAboutAndActivityEvents.sql` | Adds `CompanyProfiles.About` (nvarchar(500), nullable) and the `ActivityEvents` log table with its indexes | Yes (`COL_LENGTH` / `IF NOT EXISTS`) |
| `04_ProductsAndRequirements.sql` | `Units` (with 14 seeded rows), `Products`, `ProductImages`, `Requirements` and their indexes | Yes (`IF NOT EXISTS` / `MERGE` on fixed GUIDs) |
| `05_SearchAndMatching.sql` | Adds `ActivityEvents.Metadata` (nvarchar(500), nullable, short JSON) and the `(Status, CreatedAt)` indexes on `Products` and `Requirements` used by search | Yes (`COL_LENGTH` / `IF NOT EXISTS`) |
| `99_DropAll.sql` | **Dev only.** Drops every JodVyapar table for a clean reset | Yes |

The admin user is not in these scripts. The API creates it at startup from `AdminSeed:Email` /
`AdminSeed:Password` (user-secrets), once the tables exist.

## Run order

New database: `01` → `02` → `03` → `04` → `05`. Then start the API.

Existing database: run only the scripts you haven't run yet, in order (for example just `05`).

Reset a local database: `99` → `01` → `02` → `03` → `04` → `05`.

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
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/04_ProductsAndRequirements.sql
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/05_SearchAndMatching.sql

# Clean reset (dev only): drop everything, then run 01 to 05 again
sqlcmd -S localhost -E -C -d JodvyaparDB -b -i Database/99_DropAll.sql
```

`-E` uses Windows authentication (use `-U <user> -P <password>` for SQL logins), `-C` trusts the
server certificate, and `-b` stops on the first error.

## Rule for schema changes

**Every future schema change gets a new numbered script**: `04_<Description>.sql`,
`05_<Description>.sql`, and so on. Never edit a script that has already been run on a shared
database.

- Make new scripts idempotent too (`IF COL_LENGTH(...) IS NULL`, `IF NOT EXISTS (...)`).
- Update the EF Core mapping (`Features/*/*EntityConfigurations.cs`) in the same change so the
  two match exactly: table, column, type, length, nullability.
- Add any new tables to `99_DropAll.sql` (children before parents).
- The API tests build their database from every numbered script in this folder, in order, so a
  script that doesn't match the mapping fails the test run.

## Demo data (`demo/`)

For trying search and matching locally, or for a client demo on a real server. **Remove it before
the site goes public.** These scripts are not numbered: the normal run order and the API tests never
run them.

| File | What it does |
|---|---|
| `demo/DEMO_SeedData.sql` | 7 demo users (`@example.com`), 22 products and 21 requirements across several categories, states and price ranges: exact matches, near matches and non-matches |
| `demo/DEMO_RemoveData.sql` | Removes the demo users and **everything they did**: their listings (including ones added live during the demo), images, sign-in codes, and activity events by them or about them |
| `demo/New-DemoPasswordHash.ps1` | Turns the password you choose for the demo users into the hash the seed script needs. No password is stored in any file |

Both SQL scripts take `ConfirmDatabase`: the name of the database you mean to change. If you are
connected to a different database, they stop without changing anything. Both run in one transaction,
so they change everything or nothing, and both are safe to run again.

### Add the demo data

Run scripts `01` to `05` first. Then, from the repo root:

```powershell
# 1. Choose the demo password (typed twice, never shown or saved). Prints a hash.
.\Database\demo\New-DemoPasswordHash.ps1

# 2. Seed. Replace <server>, <database> and <hash>. Use -U <login> instead of -E for a SQL login (sqlcmd asks for the password).
sqlcmd -S <server> -E -C -d <database> -b -v ConfirmDatabase="<database>" DemoPasswordHash="<hash>" -i Database\demo\DEMO_SeedData.sql
```

Every demo user then signs in with that password: `dev.buyer1@example.com`, `dev.buyer2@example.com`,
`dev.seller1@example.com`, `dev.seller2@example.com`, `dev.seller3@example.com` and
`dev.both@example.com` (Buyer + Seller). The `@example.com` inboxes don't exist, so use password sign-in,
not email codes. The header of the seed script lists what to look for during the demo.

**SSMS / Azure Data Studio:** turn on SQLCMD mode (SSMS: Query > SQLCMD Mode), add these two lines at the top
of the opened script, and run it:

```sql
:setvar ConfirmDatabase "<database>"
:setvar DemoPasswordHash "<hash>"
```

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

**When a later feature adds a table that points at users or listings (Messaging, for example), add it to
`DEMO_RemoveData.sql` in the same change.**
