/*
    JodVyapar - DEMO_SeedData.sql
    Demo users and products for trying buyer search and matching, locally or for a client demo.

    !! DEMO DATA. Remove it with DEMO_RemoveData.sql before the site goes public. !!
    Not a numbered script: the normal run order and the API tests never run it.

    - Run after 01 to 06, in SQLCMD mode, with two variables (see Database/README.md, "Demo data"):
        ConfirmDatabase   the name of the database you mean to seed (the script stops if it differs)
        DemoPasswordHash  the hash of the demo password, from:  .\Database\demo\New-DemoPasswordHash.ps1
      No password is stored in this file. Every demo user signs in with the password you hashed.
    - Idempotent: rows use fixed Ids starting 'de500000-' and are only inserted when missing.
    - Demo users (emails are @example.com, so no email ever reaches a real person):
        dev.buyer1@example.com   Buyer          Pune, Maharashtra
        dev.buyer2@example.com   Buyer          Surat, Gujarat
        dev.seller1@example.com  Seller         Mumbai, Maharashtra
        dev.seller2@example.com  Seller         Ludhiana, Punjab
        dev.seller3@example.com  Seller         Chennai, Tamil Nadu (GSTIN verified)
        dev.both@example.com     Buyer + Seller Bengaluru, Karnataka
        dev.unverified@example.com  Seller, email NOT verified (cannot sign in; its product never shows)
      Sign in with the password. Email-code sign-in and password reset can't work (the inboxes don't exist).
    - What to look for (sign in as a buyer and search):
        * Strong matches: "combed cotton yarn" with Category Yarn & Fibre and a 170-210 price range.
        * Near matches: a related subcategory, another city or state, a partly overlapping price range.
        * "turmeric": the powder (per kg) and the fingers (per tonne) both show; price ranges differ a lot.
        * Never shown: the paused product, the unverified seller's product, and dev.both's own
          vitrified tiles when dev.both searches "tiles".
        * No match at all: "pumps" (no seller lists pumps).
        * Sellers (dev.seller1-3) have no Search tab; they see Home, Deals and Profile.
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

-- Without SQLCMD mode, $(...) placeholders arrive unchanged. ('$' + '(' is split so sqlcmd doesn't read it as a variable.)
IF LEFT(N'$(ConfirmDatabase)', 2) = N'$' + N'('
BEGIN
    RAISERROR(N'Stopped: SQLCMD mode is off, so the script variables were not filled in. In SSMS turn on Query > SQLCMD Mode and add the :setvar lines (see Database/README.md, "Demo data"). Nothing was changed.', 16, 1);
    RETURN;
END;

IF DB_NAME() <> N'$(ConfirmDatabase)'
BEGIN
    DECLARE @Db sysname = DB_NAME();
    RAISERROR(N'Stopped: connected to database "%s" but ConfirmDatabase is "%s". Nothing was changed.', 16, 1, @Db, N'$(ConfirmDatabase)');
    RETURN;
END;

-- ASP.NET Core Identity V3 hash made by New-DemoPasswordHash.ps1 (PBKDF2-HMACSHA512, 100,000 iterations).
-- It arrives without its fixed '==' ending (sqlcmd -v can't take '='), so add that back.
DECLARE @PasswordHash nvarchar(max) = N'$(DemoPasswordHash)';
IF LEN(@PasswordHash) = 82 SET @PasswordHash = @PasswordHash + N'==';
IF @PasswordHash NOT LIKE N'AQAAAAIAAYag%' OR LEN(@PasswordHash) <> 84 OR RIGHT(@PasswordHash, 2) <> N'=='
BEGIN
    RAISERROR(N'Stopped: DemoPasswordHash is not a hash from New-DemoPasswordHash.ps1. Nothing was changed.', 16, 1);
    RETURN;
END;

DECLARE @Now datetime2 = SYSUTCDATETIME();

BEGIN TRANSACTION;

/* ===================== Users, roles, company profiles ===================== */

DECLARE @Users TABLE (
    Id uniqueidentifier, Email nvarchar(256), FullName nvarchar(100), Company nvarchar(150),
    StateCode varchar(2), CityName nvarchar(100), Roles nvarchar(50), Verified bit, GstinVerified bit);

INSERT @Users VALUES
    ('de500000-0000-4000-8000-000000000001', N'dev.buyer1@example.com', N'Asha Kulkarni', N'Kulkarni Garments', 'MH', N'Pune', N'Buyer', 1, 0),
    ('de500000-0000-4000-8000-000000000002', N'dev.buyer2@example.com', N'Rakesh Shah', N'Shah Textiles & Traders', 'GJ', N'Surat', N'Buyer', 1, 1),
    ('de500000-0000-4000-8000-000000000003', N'dev.seller1@example.com', N'Meera Iyer', N'Iyer Industrial Supplies', 'MH', N'Mumbai', N'Seller', 1, 1),
    ('de500000-0000-4000-8000-000000000004', N'dev.seller2@example.com', N'Gurpreet Singh', N'Punjab Knit & Spin', 'PB', N'Ludhiana', N'Seller', 1, 0),
    ('de500000-0000-4000-8000-000000000005', N'dev.seller3@example.com', N'Karthik Raman', N'Raman Agro Exports', 'TN', N'Chennai', N'Seller', 1, 1),
    ('de500000-0000-4000-8000-000000000006', N'dev.both@example.com', N'Priya Nair', N'Nair Trading Co', 'KA', N'Bengaluru', N'Buyer,Seller', 1, 0),
    ('de500000-0000-4000-8000-000000000007', N'dev.unverified@example.com', N'Unverified Seller', N'Not Yet Verified Pvt Ltd', 'MH', N'Pune', N'Seller', 0, 0);

INSERT dbo.Users (Id, FullName, ConsentAcceptedAt, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                  PasswordHash, SecurityStamp, ConcurrencyStamp, LockoutEnabled, CreatedAt, UpdatedAt)
SELECT u.Id, u.FullName, @Now, u.Email, UPPER(u.Email), u.Email, UPPER(u.Email), u.Verified,
       @PasswordHash, REPLACE(CAST(NEWID() AS varchar(36)), '-', ''), CAST(NEWID() AS varchar(36)), 1, @Now, @Now
FROM @Users u
WHERE NOT EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id OR x.NormalizedEmail = UPPER(u.Email));

INSERT dbo.UserRoles (UserId, RoleId)
SELECT u.Id, r.Id
FROM @Users u
JOIN dbo.Roles r ON CHARINDEX(r.Name, u.Roles) > 0 AND r.Name IN (N'Buyer', N'Seller')
WHERE EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id)
  AND NOT EXISTS (SELECT 1 FROM dbo.UserRoles x WHERE x.UserId = u.Id AND x.RoleId = r.Id);

INSERT dbo.CompanyProfiles (Id, UserId, CompanyName, StateId, CityId, Mobile, Gstin, IsGstinVerified, CreatedAt, UpdatedAt)
SELECT CAST(STUFF(CAST(u.Id AS varchar(36)), 20, 4, '8003') AS uniqueidentifier), u.Id, u.Company, s.Id, c.Id,
       '90000000' + RIGHT(CAST(u.Id AS varchar(36)), 2), NULL, u.GstinVerified, @Now, @Now
FROM @Users u
JOIN dbo.States s ON s.Code = u.StateCode
JOIN dbo.Cities c ON c.StateId = s.Id AND c.Name = u.CityName
WHERE EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id)
  AND NOT EXISTS (SELECT 1 FROM dbo.CompanyProfiles x WHERE x.UserId = u.Id);

/* ===================== Products ===================== */

-- Seller numbers: 3 = seller1 (Mumbai), 4 = seller2 (Ludhiana), 5 = seller3 (Chennai), 6 = both (Bengaluru), 7 = unverified.
DECLARE @Products TABLE (
    Id uniqueidentifier, Seller int, Title nvarchar(120), Description nvarchar(2000), Slug varchar(120),
    PriceMin decimal(12,2), PriceMax decimal(12,2), UnitName nvarchar(50), Moq decimal(12,2),
    StateCode varchar(2), CityName nvarchar(100), Keywords nvarchar(500), Status varchar(20), AgeHours int);

INSERT @Products VALUES
    ('de500000-0000-4000-8001-000000000001', 3, N'Combed cotton yarn 40s', N'Ring-spun combed cotton yarn, 40s count, on cones.', 'yarn-fibre', 180, 220, N'Kilogram', 100, 'MH', N'Mumbai', N'cotton,yarn,combed', 'Active', 2),
    ('de500000-0000-4000-8001-000000000002', 4, N'Polyester spun yarn', N'30s polyester spun yarn for weaving and knitting.', 'yarn-fibre', 120, 150, N'Kilogram', 500, 'PB', N'Ludhiana', N'polyester,yarn', 'Active', 5),
    ('de500000-0000-4000-8001-000000000003', 3, N'Cotton poplin fabric', N'60x60 cotton poplin, 58 inch width, for shirting.', 'fabrics', 60, 90, N'Metre', 500, 'MH', N'Mumbai', N'cotton,poplin,fabric', 'Active', 8),
    ('de500000-0000-4000-8001-000000000004', 4, N'Woollen shawl fabric', N'Pure wool fabric for shawls and winter wear.', 'fabrics', 250, 400, N'Metre', 200, 'PB', N'Ludhiana', N'wool,shawl', 'Active', 12),
    ('de500000-0000-4000-8001-000000000005', 6, N'Men''s cotton shirts', N'Formal cotton shirts, sizes 38-46, custom logo available.', 'garments-apparel', 350, 500, N'Piece', 100, 'KA', N'Bengaluru', N'shirt,cotton,menswear', 'Active', 20),
    ('de500000-0000-4000-8001-000000000006', 4, N'Hosiery plain T-shirts', N'180 GSM plain cotton T-shirts for printing.', 'garments-apparel', 120, 180, N'Piece', 500, 'PB', N'Ludhiana', N'tshirt,hosiery,cotton', 'Active', 26),
    ('de500000-0000-4000-8001-000000000007', 5, N'Turmeric powder', N'Salem turmeric powder, 3% curcumin, 25 kg bags.', 'spices', 140, 180, N'Kilogram', 50, 'TN', N'Chennai', N'turmeric,haldi,spice', 'Active', 30),
    ('de500000-0000-4000-8001-000000000008', 3, N'Red chilli whole (Guntur)', N'Teja variety, stemless, high pungency.', 'spices', 160, 210, N'Kilogram', 100, 'MH', N'Mumbai', N'chilli,red chilli', 'Active', 36),
    ('de500000-0000-4000-8001-000000000009', 5, N'Basmati rice 1121', N'Steam basmati 1121, aged 12 months, export quality.', 'grains-pulses', 85, 110, N'Kilogram', 1000, 'TN', N'Chennai', N'rice,basmati', 'Active', 40),
    ('de500000-0000-4000-8001-000000000010', 6, N'Toor dal', N'Unpolished toor dal in 30 kg bags.', 'grains-pulses', 110, 130, N'Kilogram', 500, 'KA', N'Bengaluru', N'toor,dal,pulses', 'Active', 48),
    ('de500000-0000-4000-8001-000000000011', 3, N'3-ply corrugated boxes', N'Brown 3-ply boxes, custom sizes and printing.', 'corrugated-boxes', 12, 25, N'Piece', 1000, 'MH', N'Pune', N'carton,box,corrugated', 'Active', 52),
    ('de500000-0000-4000-8001-000000000012', 5, N'5-ply export cartons', N'Heavy duty 5-ply cartons for export shipments.', 'corrugated-boxes', 35, 60, N'Piece', 500, 'TN', N'Chennai', N'carton,export,box', 'Active', 60),
    ('de500000-0000-4000-8001-000000000013', 4, N'BOPP packing tape', N'48 mm x 65 m transparent BOPP tape.', 'labels-tapes', 30, 45, N'Piece', 200, 'PB', N'Ludhiana', N'tape,bopp', 'Active', 64),
    ('de500000-0000-4000-8001-000000000014', 3, N'TMT bars Fe 500D', N'ISI marked Fe 500D TMT bars, 8-32 mm.', 'steel-tmt-bars', 52000, 58000, N'Tonne', 5, 'MH', N'Pune', N'tmt,steel,bars', 'Active', 70),
    ('de500000-0000-4000-8001-000000000015', 5, N'OPC cement 53 grade (50 kg bag)', N'OPC 53 grade cement, sold per 50 kg bag.', 'cement-concrete', 340, 380, N'Piece', 200, 'TN', N'Chennai', N'cement,opc', 'Active', 76),
    ('de500000-0000-4000-8001-000000000016', 6, N'Vitrified floor tiles 600x600', N'Double charge vitrified tiles, glossy finish.', 'tiles-sanitaryware', 45, 70, N'Square foot', 1000, 'KA', N'Bengaluru', N'tiles,vitrified,flooring', 'Active', 80),
    ('de500000-0000-4000-8001-000000000017', 4, N'LED bulbs 9W', N'B22 base, 2 year warranty, BIS certified.', 'lighting', 45, 60, N'Piece', 500, 'PB', N'Ludhiana', N'led,bulb', 'Active', 90),
    ('de500000-0000-4000-8001-000000000018', 6, N'Solar panels 540W mono', N'Mono PERC half-cut 540W panels, 25 year warranty.', 'solar-power', 13000, 15000, N'Piece', 10, 'KA', N'Bengaluru', N'solar,panel,mono', 'Active', 100),
    ('de500000-0000-4000-8001-000000000019', 5, N'Cold-pressed groundnut oil', N'Wood-pressed groundnut oil in 15 L tins.', 'edible-oils', 220, 260, N'Litre', 100, 'TN', N'Coimbatore', N'groundnut,oil,cold pressed', 'Active', 110),
    -- Priced per tonne, next to the per-kg turmeric powder.
    ('de500000-0000-4000-8001-000000000020', 3, N'Turmeric fingers (Sangli)', N'Polished turmeric fingers, sold by the tonne.', 'spices', 115000, 130000, N'Tonne', 2, 'MH', N'Mumbai', N'turmeric,haldi', 'Active', 120),
    -- Never shown: the seller has not verified their email.
    ('de500000-0000-4000-8001-000000000021', 7, N'Cotton yarn 30s', N'Carded cotton yarn 30s.', 'yarn-fibre', 170, 200, N'Kilogram', 100, 'MH', N'Pune', N'cotton,yarn', 'Active', 1),
    -- Never shown: paused.
    ('de500000-0000-4000-8001-000000000022', 4, N'Viscose filament yarn', N'Paused listing, should never appear in search.', 'yarn-fibre', 190, 230, N'Kilogram', 200, 'PB', N'Ludhiana', N'viscose,yarn,cotton', 'Paused', 3);

INSERT dbo.Products (Id, SellerUserId, Title, Description, CategoryId, PriceMin, PriceMax, UnitId, MinOrderQty,
                     StateId, CityId, Keywords, Status, CreatedAt, UpdatedAt)
SELECT p.Id, u.Id, p.Title, p.Description, c.Id, p.PriceMin, p.PriceMax, un.Id, p.Moq, s.Id, ci.Id, p.Keywords, p.Status,
       DATEADD(HOUR, -p.AgeHours, @Now), @Now
FROM @Products p
JOIN @Users u ON u.Id = CAST('de500000-0000-4000-8000-00000000000' + CAST(p.Seller AS varchar(1)) AS uniqueidentifier)
JOIN dbo.Categories c ON c.Slug = p.Slug
JOIN dbo.Units un ON un.Name = p.UnitName
JOIN dbo.States s ON s.Code = p.StateCode
JOIN dbo.Cities ci ON ci.StateId = s.Id AND ci.Name = p.CityName
WHERE EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id)
  AND NOT EXISTS (SELECT 1 FROM dbo.Products x WHERE x.Id = p.Id);

/* ===================== Check ===================== */

-- A typo in a slug, unit or city would silently skip a row; fail loudly instead.
DECLARE @MissingProducts int = (SELECT COUNT(*) FROM @Products p WHERE NOT EXISTS (SELECT 1 FROM dbo.Products x WHERE x.Id = p.Id));
DECLARE @MissingProfiles int = (SELECT COUNT(*) FROM @Users u WHERE NOT EXISTS (SELECT 1 FROM dbo.CompanyProfiles x WHERE x.UserId = u.Id));

IF @MissingProducts + @MissingProfiles > 0
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR(N'Demo seed incomplete (%d products, %d profiles missing). Is an email already used by another account? Nothing was saved.', 16, 1, @MissingProducts, @MissingProfiles);
    RETURN;
END;

COMMIT TRANSACTION;
PRINT N'Demo data ready: 7 users (sign in with the password you hashed), 22 products. Remove it with DEMO_RemoveData.sql.';
