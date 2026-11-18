/*
    JodVyapar - DEMO_SeedData.sql
    Demo users, products and requirements for trying search and matching, locally or for a client demo.

    !! DEMO DATA. Remove it with DEMO_RemoveData.sql before the site goes public. !!
    Not a numbered script: the normal run order and the API tests never run it.

    - Run after 01 to 05, in SQLCMD mode, with two variables (see Database/README.md, "Demo data"):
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
    - What to look for:
        * Exact matches (e.g. "Need combed cotton yarn 40s" <-> "Combed cotton yarn 40s").
        * Near matches: related subcategory, other city/state, partial price overlap, below MOQ.
        * Price/quantity "not applicable": a budget-less requirement, a turmeric product priced per tonne.
        * Never shown: a paused product, an expired requirement, the unverified seller's product, and
          dev.both's own listings in dev.both's results.
        * No match at all: "Industrial pumps 5HP" (no seller lists pumps).
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;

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
    -- Priced per tonne: against a requirement in kg, price and quantity are "not applicable".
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

/* ===================== Requirements ===================== */

-- Buyer numbers: 1 = buyer1 (Pune), 2 = buyer2 (Surat), 6 = both (Bengaluru).
DECLARE @Requirements TABLE (
    Id uniqueidentifier, Buyer int, Title nvarchar(120), Description nvarchar(2000), Slug varchar(120),
    BudgetMin decimal(12,2), BudgetMax decimal(12,2), Quantity decimal(12,2), UnitName nvarchar(50),
    StateCode varchar(2), CityName nvarchar(100), Keywords nvarchar(500), NeededInDays int, ExpiresInDays int, AgeHours int);

INSERT @Requirements VALUES
    ('de500000-0000-4000-8002-000000000001', 1, N'Need combed cotton yarn 40s', N'Monthly requirement for our knitting unit.', 'yarn-fibre', 170, 210, 2000, N'Kilogram', 'MH', N'Pune', N'cotton,yarn,combed', 30, 60, 1),
    ('de500000-0000-4000-8002-000000000002', 2, N'Polyester yarn for weaving', N'Looking for a regular supplier of polyester yarn.', 'yarn-fibre', 110, 140, 3000, N'Kilogram', 'GJ', N'Surat', N'polyester,yarn', 45, 60, 4),
    ('de500000-0000-4000-8002-000000000003', 1, N'Cotton poplin for shirting', N'White and light blue poplin, 58 inch.', 'fabrics', 55, 80, 5000, N'Metre', 'MH', N'Pune', N'cotton,poplin', 20, 60, 7),
    ('de500000-0000-4000-8002-000000000004', 2, N'Cotton shirts for corporate uniforms', N'300 formal shirts with embroidered logo.', 'garments-apparel', 300, 450, 300, N'Piece', 'GJ', N'Surat', N'shirt,cotton,uniform', 25, 60, 10),
    ('de500000-0000-4000-8002-000000000005', 2, N'Plain T-shirts for printing', N'Round neck, 180 GSM, assorted sizes.', 'garments-apparel', 100, 150, 1000, N'Piece', 'GJ', N'Surat', N'tshirt,cotton', 15, 60, 14),
    ('de500000-0000-4000-8002-000000000006', 1, N'Turmeric powder bulk', N'For our masala blending unit.', 'spices', 130, 170, 500, N'Kilogram', 'MH', N'Pune', N'turmeric,haldi', NULL, 60, 18),
    ('de500000-0000-4000-8002-000000000007', 2, N'Red chilli powder', N'Medium hot, good colour.', 'spices', 150, 200, 200, N'Kilogram', 'GJ', N'Ahmedabad', N'chilli,red chilli', NULL, 60, 22),
    ('de500000-0000-4000-8002-000000000008', 6, N'Basmati rice for export order', N'1121 steam, packed in 20 kg bags.', 'grains-pulses', 80, 100, 20000, N'Kilogram', 'KA', N'Bengaluru', N'rice,basmati', 40, 60, 26),
    -- Below the seller's MOQ (300 kg against 500 kg).
    ('de500000-0000-4000-8002-000000000009', 1, N'Toor dal monthly', N'Monthly supply for our canteen.', 'grains-pulses', 100, 120, 300, N'Kilogram', 'MH', N'Pune', N'toor,dal', NULL, 60, 30),
    ('de500000-0000-4000-8002-000000000010', 6, N'Corrugated boxes for dal packing', N'Brown boxes, 30 kg capacity.', 'corrugated-boxes', 10, 20, 5000, N'Piece', 'KA', N'Bengaluru', N'box,carton', 10, 60, 34),
    ('de500000-0000-4000-8002-000000000011', 2, N'Export cartons 5-ply', N'For textile export shipments.', 'corrugated-boxes', 40, 55, 1000, N'Piece', 'GJ', N'Surat', N'carton,export', 20, 60, 38),
    ('de500000-0000-4000-8002-000000000012', 1, N'TMT bars for building project', N'Fe 500D, mixed sizes, delivery to site.', 'steel-tmt-bars', 50000, 55000, 20, N'Tonne', 'MH', N'Pune', N'tmt,steel', 30, 60, 42),
    ('de500000-0000-4000-8002-000000000013', 2, N'Cement 53 grade', N'OPC 53, 50 kg bags.', 'cement-concrete', 330, 360, 1000, N'Piece', 'GJ', N'Ahmedabad', N'cement,opc', 15, 60, 46),
    -- dev.both sells vitrified tiles, but must never see their own product as a match.
    ('de500000-0000-4000-8002-000000000014', 6, N'Floor tiles for showroom', N'Large format glossy tiles.', 'tiles-sanitaryware', 50, 80, 3000, N'Square foot', 'KA', N'Bengaluru', N'tiles,flooring', 30, 60, 50),
    ('de500000-0000-4000-8002-000000000015', 1, N'LED bulbs for retail store', N'9W cool white, B22.', 'lighting', 40, 55, 2000, N'Piece', 'MH', N'Pune', N'led,bulb', NULL, 60, 56),
    ('de500000-0000-4000-8002-000000000016', 2, N'Solar panels for rooftop', N'50 kW rooftop project.', 'solar-power', 12000, 14000, 50, N'Piece', 'GJ', N'Surat', N'solar,panel', 60, 60, 62),
    -- No budget: price is "not specified".
    ('de500000-0000-4000-8002-000000000017', 1, N'Groundnut oil', N'For our restaurant chain.', 'edible-oils', NULL, NULL, 500, N'Litre', 'MH', N'Pune', N'groundnut,oil', NULL, 60, 68),
    -- No seller lists pumps: no matches.
    ('de500000-0000-4000-8002-000000000018', 2, N'Industrial pumps 5HP', N'Monoblock pumps for a dyeing unit.', 'pumps-motors', 15000, 25000, 10, N'Piece', 'GJ', N'Surat', N'pump,motor', 30, 60, 74),
    ('de500000-0000-4000-8002-000000000019', 1, N'Woollen fabric for winter wear', N'Wool or wool blend.', 'fabrics', 300, 500, 1000, N'Metre', 'MH', N'Pune', N'wool,fabric', 45, 60, 80),
    -- Budget "up to 40": overlaps the 30-45 tape only partly.
    ('de500000-0000-4000-8002-000000000020', 2, N'Packing tape', N'Transparent, 48 mm.', 'labels-tapes', NULL, 40, 500, N'Piece', 'GJ', N'Surat', N'tape', NULL, 60, 86),
    -- Never shown: expired yesterday (the hourly job may not have marked it yet).
    ('de500000-0000-4000-8002-000000000021', 1, N'Silk sarees for wedding season', N'Expired requirement, should never appear.', 'garments-apparel', 2000, 5000, 100, N'Piece', 'MH', N'Pune', N'silk,saree', NULL, -1, 1500);

INSERT dbo.Requirements (Id, BuyerUserId, Title, Description, CategoryId, BudgetMin, BudgetMax, Quantity, UnitId,
                         StateId, CityId, Keywords, NeededBy, Status, ExpiresAt, CreatedAt, UpdatedAt)
SELECT r.Id, u.Id, r.Title, r.Description, c.Id, r.BudgetMin, r.BudgetMax, r.Quantity, un.Id, s.Id, ci.Id, r.Keywords,
       CASE WHEN r.NeededInDays IS NULL THEN NULL ELSE CAST(DATEADD(DAY, r.NeededInDays, @Now) AS date) END,
       'Active', DATEADD(DAY, r.ExpiresInDays, @Now), DATEADD(HOUR, -r.AgeHours, @Now), @Now
FROM @Requirements r
JOIN @Users u ON u.Id = CAST('de500000-0000-4000-8000-00000000000' + CAST(r.Buyer AS varchar(1)) AS uniqueidentifier)
JOIN dbo.Categories c ON c.Slug = r.Slug
JOIN dbo.Units un ON un.Name = r.UnitName
JOIN dbo.States s ON s.Code = r.StateCode
JOIN dbo.Cities ci ON ci.StateId = s.Id AND ci.Name = r.CityName
WHERE EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id)
  AND NOT EXISTS (SELECT 1 FROM dbo.Requirements x WHERE x.Id = r.Id);

/* ===================== Check ===================== */

-- A typo in a slug, unit or city would silently skip a row; fail loudly instead.
DECLARE @MissingProducts int = (SELECT COUNT(*) FROM @Products p WHERE NOT EXISTS (SELECT 1 FROM dbo.Products x WHERE x.Id = p.Id));
DECLARE @MissingRequirements int = (SELECT COUNT(*) FROM @Requirements r WHERE NOT EXISTS (SELECT 1 FROM dbo.Requirements x WHERE x.Id = r.Id));
DECLARE @MissingProfiles int = (SELECT COUNT(*) FROM @Users u WHERE NOT EXISTS (SELECT 1 FROM dbo.CompanyProfiles x WHERE x.UserId = u.Id));

IF @MissingProducts + @MissingRequirements + @MissingProfiles > 0
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR(N'Demo seed incomplete (%d products, %d requirements, %d profiles missing). Is an email already used by another account? Nothing was saved.', 16, 1, @MissingProducts, @MissingRequirements, @MissingProfiles);
    RETURN;
END;

COMMIT TRANSACTION;
PRINT N'Demo data ready: 7 users (sign in with the password you hashed), 22 products, 21 requirements. Remove it with DEMO_RemoveData.sql.';
