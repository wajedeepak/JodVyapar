/*
    JodVyapar - DEMO_SeedBrowse.sql
    DEV / DEMO ONLY. 40 more products (5 in each of the 8 industries, in 20 cities, each with a placeholder image)
    and a few category searches by the demo buyers, so the landing page, Home sections and /browse can be reviewed
    with realistic content.

    !! DEMO DATA. DEMO_RemoveData.sql removes all of it together with the demo users. !!
    Not a numbered script: the normal run order and the API tests never run it.

    - Run after DEMO_SeedData.sql (the products belong to dev.seller1, dev.seller2, dev.seller3 and dev.both), in
      SQLCMD mode, with one variable (see Database/README.md, "Demo data"):
        ConfirmDatabase   the name of the database you mean to seed (the script stops if it differs)
    - Then create the placeholder images: .\Database\demo\Copy-DemoProductImages.ps1
      (without it the cards show the "no image" placeholder instead).
    - Idempotent: products use fixed Ids starting 'de500000-0000-4000-8009-', images '...-800a-', search events
      '...-800b-'; rows are only inserted when missing. Times are relative to now.
    - What to look for (signed out, at /):
        Explore by industry      all 8 industries with product counts.
        Popular categories       Spices, Fabrics and Solar & Power first (searched by the demo buyers in the last
                                 days), then the rest by product count. With DEMO_SeedDeals.sql or
                                 DEMO_SeedActivity.sql, quote requests count too.
        Trending products        products with quote requests (from DEMO_SeedDeals / DEMO_SeedActivity) first,
                                 then the newest. Without those scripts it equals "Recently added".
        Recently added           the newest 12 (several from the last 2 days).
        dev.both signed in       Home shows the same sections without dev.both's own products.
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

IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Id = 'de500000-0000-4000-8000-000000000003')
BEGIN
    RAISERROR(N'Stopped: run DEMO_SeedData.sql first (the demo users are missing). Nothing was changed.', 16, 1);
    RETURN;
END;

DECLARE @Now datetime2 = SYSUTCDATETIME();

BEGIN TRANSACTION;

/* ===================== Products ===================== */

-- Seller numbers (from DEMO_SeedData.sql): 3 = dev.seller1, 4 = dev.seller2, 5 = dev.seller3, 6 = dev.both.
-- The product's own city is what the card shows; the seller line shows the seller's city.
DECLARE @Products TABLE (
    N int, Seller int, Title nvarchar(120), Description nvarchar(2000), Slug varchar(120),
    PriceMin decimal(12,2), PriceMax decimal(12,2), UnitName nvarchar(50), Moq decimal(12,2),
    StateCode varchar(2), CityName nvarchar(100), Keywords nvarchar(500), AgeHours int);

INSERT @Products VALUES
    -- Textiles
    ( 1, 4, N'Cotton fleece fabric 280 GSM', N'Brushed cotton fleece for sweatshirts and hoodies, 72 inch width.', 'fabrics', 210, 260, N'Kilogram', 200, 'PB', N'Ludhiana', N'fleece,cotton,fabric,hoodie', 20),
    ( 2, 5, N'Organic cotton baby rompers', N'GOTS organic cotton rompers, sizes 0-24 months, assorted prints.', 'garments-apparel', 140, 190, N'Piece', 300, 'TN', N'Tiruppur', N'baby,romper,organic,cotton', 150),
    ( 3, 3, N'Rayon printed dress material', N'Digital printed rayon, 44 inch width, 40 designs in stock.', 'fabrics', 85, 120, N'Metre', 1000, 'GJ', N'Surat', N'rayon,printed,dress material', 260),
    ( 4, 6, N'Cotton bed sheet sets', N'Double bed sheet with 2 pillow covers, 144 thread count, 100% cotton.', 'home-textiles', 650, 900, N'Set', 50, 'TN', N'Coimbatore', N'bedsheet,cotton,home textiles', 340),
    ( 5, 4, N'Nonwoven PP fabric', N'Spunbond polypropylene nonwoven, 40-120 GSM, for bags and agriculture.', 'technical-textiles', 120, 160, N'Kilogram', 500, 'GJ', N'Ahmedabad', N'nonwoven,polypropylene,spunbond', 420),
    -- Agriculture
    ( 6, 5, N'Sona Masoori rice', N'Raw Sona Masoori rice, new crop, 25 kg bags.', 'grains-pulses', 48, 58, N'Kilogram', 2000, 'TG', N'Hyderabad', N'rice,sona masoori', 30),
    ( 7, 3, N'Red onions (Nashik)', N'Medium size red onions, 50 kg mesh bags, loading from Lasalgaon.', 'fruits-vegetables', 1800, 2400, N'Quintal', 50, 'MH', N'Nashik', N'onion,red onion,vegetables', 75),
    ( 8, 6, N'Kabuli chana 12 mm', N'Bold kabuli chana, machine cleaned, 12 mm sorted.', 'grains-pulses', 95, 115, N'Kilogram', 1000, 'MP', N'Indore', N'chana,chickpeas,kabuli', 190),
    ( 9, 5, N'Cumin seeds (Europe grade)', N'Singapore and Europe grade jeera, 99% purity.', 'spices', 270, 320, N'Kilogram', 500, 'GJ', N'Rajkot', N'cumin,jeera,spice', 300),
    (10, 4, N'Organic vermicompost', N'Screened vermicompost for nurseries and farms, 40 kg bags.', 'fertilizers-pesticides', 8, 12, N'Kilogram', 5000, 'MH', N'Pune', N'vermicompost,organic,fertilizer', 480),
    -- Electronics
    (11, 6, N'Microcontroller development boards', N'ATmega328 boards with USB, compatible with common IDEs.', 'electronic-components', 280, 350, N'Piece', 100, 'KA', N'Bengaluru', N'microcontroller,board,electronics', 10),
    (12, 3, N'LED panel lights 18W', N'Slim round panel lights, 6500K, BIS certified, 2 year warranty.', 'lighting', 320, 420, N'Piece', 200, 'DL', N'New Delhi', N'led,panel light,lighting', 120),
    (13, 4, N'Copper armoured cable, 4 core', N'4 core 16 sq mm copper armoured cable, ISI marked.', 'electrical-equipment', 180, 240, N'Metre', 500, 'TG', N'Hyderabad', N'cable,copper,armoured', 230),
    (14, 5, N'Lithium-ion battery packs 48V', N'48V 100Ah LiFePO4 packs for solar storage and e-rickshaws.', 'solar-power', 18000, 24000, N'Piece', 10, 'TN', N'Chennai', N'lithium,battery,solar', 60),
    (15, 6, N'Bluetooth neckband earphones', N'20 hour playback, IPX4, bulk packed with private labelling.', 'consumer-electronics', 350, 480, N'Piece', 500, 'DL', N'Delhi', N'earphones,bluetooth,neckband', 400),
    -- Machinery
    (16, 3, N'Submersible pumps 1.5 HP', N'Single phase borewell submersible pumps, stainless steel body.', 'pumps-motors', 9500, 12500, N'Piece', 10, 'GJ', N'Rajkot', N'pump,submersible,borewell', 40),
    (17, 4, N'Power tiller 9 HP', N'Diesel power tiller with rotavator, for small farms.', 'agricultural-machinery', 120000, 145000, N'Piece', 2, 'PB', N'Ludhiana', N'power tiller,tractor,farm', 210),
    (18, 5, N'Wet grinder motors 0.5 HP', N'Copper wound motors for table-top wet grinders.', 'pumps-motors', 2800, 3400, N'Piece', 50, 'TN', N'Coimbatore', N'motor,wet grinder', 320),
    (19, 3, N'CNC lathe machine', N'2-axis CNC turning centre, 300 mm chuck, with installation.', 'machine-tools', 1250000, 1600000, N'Piece', 1, 'MH', N'Pune', N'cnc,lathe,machine', 500),
    (20, 6, N'Concrete mixer with hopper', N'10/7 concrete mixer with hydraulic hopper and diesel engine.', 'construction-machinery', 175000, 210000, N'Piece', 1, 'GJ', N'Ahmedabad', N'concrete mixer,construction', 560),
    -- Chemicals
    (21, 5, N'Caustic soda flakes 98%', N'Sodium hydroxide flakes, 50 kg HDPE bags.', 'industrial-chemicals', 48, 56, N'Kilogram', 1000, 'GJ', N'Vadodara', N'caustic soda,sodium hydroxide', 15),
    (22, 3, N'Reactive dyes for cotton', N'Hot and cold brand reactive dyes, full shade card.', 'dyes-pigments', 380, 520, N'Kilogram', 100, 'MH', N'Mumbai', N'dyes,reactive,textile dyes', 170),
    (23, 4, N'HDPE granules (film grade)', N'Film grade HDPE granules, virgin, 25 kg bags.', 'plastics-polymers', 98000, 112000, N'Tonne', 5, 'GJ', N'Ahmedabad', N'hdpe,granules,polymer', 280),
    (24, 6, N'Exterior emulsion paint', N'Weatherproof acrylic exterior emulsion, 20 L buckets, white base.', 'paints-coatings', 210, 280, N'Litre', 200, 'WB', N'Kolkata', N'paint,emulsion,exterior', 360),
    (25, 5, N'Paracetamol API (IP grade)', N'Paracetamol IP, with COA, from a WHO-GMP plant.', 'pharmaceutical-chemicals', 420, 480, N'Kilogram', 100, 'TG', N'Hyderabad', N'paracetamol,api,pharma', 450),
    -- Packaging
    (26, 3, N'Printed laminated pouches', N'Stand-up zipper pouches, up to 8 colour printing.', 'flexible-packaging', 2, 4, N'Piece', 10000, 'MH', N'Pune', N'pouch,laminated,flexible packaging', 5),
    (27, 4, N'PET jars 500 ml with caps', N'Food grade clear PET jars with aluminium caps.', 'plastic-containers', 6, 9, N'Piece', 5000, 'DL', N'Delhi', N'pet jar,container,food grade', 90),
    (28, 5, N'Kraft paper rolls 120 GSM', N'Natural kraft paper for corrugation, 18 BF.', 'corrugated-boxes', 42, 50, N'Kilogram', 1000, 'TN', N'Chennai', N'kraft paper,corrugation', 250),
    (29, 6, N'Thermal barcode labels', N'Direct thermal labels, 50x25 mm, 2000 labels per roll, 20 rolls per box.', 'labels-tapes', 300, 450, N'Box', 50, 'KA', N'Bengaluru', N'labels,barcode,thermal', 380),
    (30, 3, N'Pizza boxes 10 inch', N'3-ply printed pizza boxes, food grade inner.', 'corrugated-boxes', 9, 14, N'Piece', 2000, 'GJ', N'Surat', N'pizza box,corrugated,food packaging', 520),
    -- Food & Beverage
    (31, 5, N'Virgin coconut oil', N'Cold-pressed virgin coconut oil, 15 L tins.', 'edible-oils', 380, 450, N'Litre', 100, 'KL', N'Kochi', N'coconut oil,virgin,edible oil', 25),
    (32, 6, N'Roasted makhana (fox nuts)', N'Roasted and salted makhana, 4-suta grade, bulk packs.', 'processed-foods', 850, 1050, N'Kilogram', 50, 'RJ', N'Jaipur', N'makhana,fox nuts,snacks', 140),
    (33, 4, N'Desi ghee, 15 kg tins', N'Cow ghee from our own dairy, FSSAI licensed.', 'dairy-products', 520, 600, N'Kilogram', 150, 'PB', N'Ludhiana', N'ghee,dairy,cow ghee', 220),
    (34, 3, N'Orange juice concentrate', N'Nagpur orange concentrate, 65 brix, aseptic drums.', 'beverages', 140, 180, N'Litre', 500, 'MH', N'Nagpur', N'orange,juice,concentrate', 310),
    (35, 5, N'Assorted cookies, bulk pack', N'Butter and jeera cookies in 5 kg trays, for retail repacking.', 'bakery-confectionery', 110, 150, N'Kilogram', 200, 'UP', N'Lucknow', N'cookies,biscuits,bakery', 440),
    -- Construction Materials
    (36, 3, N'Fly ash bricks', N'IS 12894 fly ash bricks, 230x110x75 mm.', 'bricks-blocks', 5, 7, N'Piece', 10000, 'MH', N'Mumbai', N'bricks,fly ash', 50),
    (37, 4, N'AAC blocks 600x200x150', N'Autoclaved aerated concrete blocks, light weight.', 'bricks-blocks', 52, 62, N'Piece', 2000, 'RJ', N'Jaipur', N'aac blocks,construction', 160),
    (38, 5, N'PVC pipes 4 inch', N'Rigid PVC pipes, 6 kgf rating, 6 m length, ISI marked.', 'pipes-fittings', 420, 520, N'Piece', 100, 'TN', N'Chennai', N'pvc pipe,plumbing', 270),
    (39, 6, N'PPC cement (50 kg bag)', N'Portland pozzolana cement, sold per 50 kg bag.', 'cement-concrete', 330, 370, N'Piece', 300, 'UP', N'Kanpur', N'cement,ppc', 390),
    (40, 3, N'Ceramic wall tiles 300x450', N'Glossy ceramic wall tiles, 30 designs.', 'tiles-sanitaryware', 32, 45, N'Square foot', 2000, 'GJ', N'Rajkot', N'tiles,ceramic,wall tiles', 600);

DECLARE @Ids TABLE (N int PRIMARY KEY, ProductId uniqueidentifier, ImageId uniqueidentifier);
INSERT @Ids (N, ProductId, ImageId)
SELECT p.N,
       CAST('de500000-0000-4000-8009-0000000000' + RIGHT('0' + CAST(p.N AS varchar(2)), 2) AS uniqueidentifier),
       CAST('de500000-0000-4000-800a-0000000000' + RIGHT('0' + CAST(p.N AS varchar(2)), 2) AS uniqueidentifier)
FROM @Products p;

INSERT dbo.Products (Id, SellerUserId, Title, Description, CategoryId, PriceMin, PriceMax, UnitId, MinOrderQty,
                     StateId, CityId, Keywords, Status, CreatedAt, UpdatedAt)
SELECT i.ProductId, u.Id, p.Title, p.Description, c.Id, p.PriceMin, p.PriceMax, un.Id, p.Moq, s.Id, ci.Id, p.Keywords, 'Active',
       DATEADD(HOUR, -p.AgeHours, @Now), @Now
FROM @Products p
JOIN @Ids i ON i.N = p.N
JOIN dbo.Users u ON u.Id = CAST('de500000-0000-4000-8000-00000000000' + CAST(p.Seller AS varchar(1)) AS uniqueidentifier)
JOIN dbo.Categories c ON c.Slug = p.Slug
JOIN dbo.Units un ON un.Name = p.UnitName
JOIN dbo.States s ON s.Code = p.StateCode
JOIN dbo.Cities ci ON ci.StateId = s.Id AND ci.Name = p.CityName
WHERE NOT EXISTS (SELECT 1 FROM dbo.Products x WHERE x.Id = i.ProductId);

-- One placeholder image per industry (the files come from Copy-DemoProductImages.ps1), shared by its products.
INSERT dbo.ProductImages (Id, ProductId, StoragePath, ContentType, SortOrder, CreatedAt, UpdatedAt)
SELECT i.ImageId, i.ProductId, N'products/demo/' + parent.Slug + N'.png', 'image/png', 0, @Now, @Now
FROM @Products p
JOIN @Ids i ON i.N = p.N
JOIN dbo.Categories c ON c.Slug = p.Slug
JOIN dbo.Categories parent ON parent.Id = c.ParentId
WHERE EXISTS (SELECT 1 FROM dbo.Products x WHERE x.Id = i.ProductId)
  AND NOT EXISTS (SELECT 1 FROM dbo.ProductImages x WHERE x.Id = i.ImageId);

/* ===================== Searches (for "Popular categories") ===================== */

-- Category searches by the demo buyers (1 = dev.buyer1, 2 = dev.buyer2, 6 = dev.both), as the API logs them.
DECLARE @Searches TABLE (N int, Buyer int, Slug varchar(120), AgeHours int);
INSERT @Searches VALUES
    (1, 1, 'spices', 6), (2, 2, 'spices', 30), (3, 6, 'spices', 54), (4, 1, 'spices', 80), (5, 2, 'spices', 120),
    (6, 1, 'fabrics', 12), (7, 2, 'fabrics', 60), (8, 6, 'fabrics', 100), (9, 1, 'fabrics', 150),
    (10, 2, 'solar-power', 20), (11, 1, 'solar-power', 70), (12, 6, 'solar-power', 140),
    (13, 1, 'corrugated-boxes', 40), (14, 2, 'corrugated-boxes', 90),
    (15, 6, 'edible-oils', 48), (16, 1, 'steel-tmt-bars', 160);

INSERT dbo.ActivityEvents (Id, EventType, ActorUserId, TargetType, TargetId, Metadata, CreatedAt)
SELECT CAST('de500000-0000-4000-800b-0000000000' + RIGHT('0' + CAST(s.N AS varchar(2)), 2) AS uniqueidentifier),
       'SearchPerformed', u.Id, 'User', u.Id,
       N'{"text":false,"filters":true,"sort":"best","results":3,"categoryId":"' + LOWER(CAST(c.Id AS varchar(36))) + N'","q":null}',
       DATEADD(HOUR, -s.AgeHours, @Now)
FROM @Searches s
JOIN dbo.Users u ON u.Id = CAST('de500000-0000-4000-8000-00000000000' + CAST(s.Buyer AS varchar(1)) AS uniqueidentifier)
JOIN dbo.Categories c ON c.Slug = s.Slug
WHERE NOT EXISTS (SELECT 1 FROM dbo.ActivityEvents x WHERE x.Id = CAST('de500000-0000-4000-800b-0000000000' + RIGHT('0' + CAST(s.N AS varchar(2)), 2) AS uniqueidentifier));

/* ===================== Check ===================== */

-- A typo in a slug, unit or city would silently skip a row; fail loudly instead.
DECLARE @MissingProducts int = (SELECT COUNT(*) FROM @Ids i WHERE NOT EXISTS (SELECT 1 FROM dbo.Products x WHERE x.Id = i.ProductId));
DECLARE @MissingImages int = (SELECT COUNT(*) FROM @Ids i WHERE NOT EXISTS (SELECT 1 FROM dbo.ProductImages x WHERE x.Id = i.ImageId));
DECLARE @MissingSearches int = (SELECT COUNT(*) FROM @Searches s
    WHERE NOT EXISTS (SELECT 1 FROM dbo.ActivityEvents x WHERE x.Id = CAST('de500000-0000-4000-800b-0000000000' + RIGHT('0' + CAST(s.N AS varchar(2)), 2) AS uniqueidentifier)));

IF @MissingProducts + @MissingImages + @MissingSearches > 0
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR(N'Browse seed incomplete (%d products, %d images, %d searches missing). Nothing was saved.', 16, 1, @MissingProducts, @MissingImages, @MissingSearches);
    RETURN;
END;

COMMIT TRANSACTION;
PRINT N'Browse demo data ready: 40 products in 8 industries, 16 category searches. Now run Copy-DemoProductImages.ps1. Remove it all with DEMO_RemoveData.sql.';
