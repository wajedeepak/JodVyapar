/*
    JodVyapar - DEMO_SeedActivity.sql
    DEV / DEMO ONLY. About a month of marketplace activity, so the admin overview, charts and metrics have
    something to show: 50 users, 80 products, 200 searches, 60 deals in every state and 5 open reports, with
    timestamps spread over the last 30 days.

    !! DEMO DATA. Never part of the numbered scripts. DEMO_RemoveData.sql removes all of it. !!

    - Run after 01 to 08 and DEMO_SeedData.sql, in SQLCMD mode, with two variables (see Database/README.md):
        ConfirmDatabase   the name of the database you mean to seed (the script stops if it differs)
        DemoPasswordHash  the same hash as for DEMO_SeedData.sql (all demo users share the demo password)
    - Idempotent: rows use fixed Ids ('de500000-...-8000-0000000001NN' users, '-8001-000000001NNN' products,
      '-8004-000000001NNN' deals) and are only inserted when missing. Times are relative to now: re-seed a fresh
      database to move them.
    - Users: dev.activity01@example.com ... dev.activity50@example.com. Every 3rd holds both roles, the rest
      alternate Buyer / Seller; every 10th has not verified their email (they can't sign in).
    - Deals: about 26 open (both sides' turns, none expired yet), 19 finalized, 4 declined, 6 cancelled and 5
      expired, with 1 to 4 offers each; closed ones over the last 30 days, open ones in the last 3 days.
      Searches: 2 in 3 use a category filter.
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

DECLARE @PasswordHash nvarchar(max) = N'$(DemoPasswordHash)';
IF LEN(@PasswordHash) = 82 SET @PasswordHash = @PasswordHash + N'==';
IF @PasswordHash NOT LIKE N'AQAAAAIAAYag%' OR LEN(@PasswordHash) <> 84 OR RIGHT(@PasswordHash, 2) <> N'=='
BEGIN
    RAISERROR(N'Stopped: DemoPasswordHash is not a hash from New-DemoPasswordHash.ps1. Nothing was changed.', 16, 1);
    RETURN;
END;

IF OBJECT_ID(N'dbo.AdminAuditLog', N'U') IS NULL
BEGIN
    RAISERROR(N'Stopped: run 08_Admin.sql first. Nothing was changed.', 16, 1);
    RETURN;
END;

DECLARE @Now datetime2 = SYSUTCDATETIME();
DECLARE @Lifetime int = 72; -- Deals:OfferLifetimeHours

BEGIN TRANSACTION;

DECLARE @Numbers TABLE (n int PRIMARY KEY);
INSERT @Numbers (n) SELECT TOP (200) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) FROM sys.all_objects;

/* ===================== Users ===================== */

DECLARE @Places TABLE (Slot int PRIMARY KEY, StateCode varchar(2), CityName nvarchar(100));
INSERT @Places VALUES (0, 'MH', N'Pune'), (1, 'MH', N'Mumbai'), (2, 'GJ', N'Surat'), (3, 'GJ', N'Ahmedabad'),
                      (4, 'KA', N'Bengaluru'), (5, 'TN', N'Chennai'), (6, 'PB', N'Ludhiana'), (7, 'TN', N'Coimbatore');

DECLARE @Users TABLE (
    n int PRIMARY KEY, Id uniqueidentifier, Email nvarchar(256), FullName nvarchar(100), Company nvarchar(150),
    IsBuyer bit, IsSeller bit, Verified bit, StateId uniqueidentifier, CityId uniqueidentifier, CreatedAt datetime2);

INSERT @Users
SELECT x.n,
       CAST('de500000-0000-4000-8000-0000000001' + RIGHT('0' + CAST(x.n AS varchar(2)), 2) AS uniqueidentifier),
       N'dev.activity' + RIGHT('0' + CAST(x.n AS varchar(2)), 2) + N'@example.com',
       N'Activity User ' + RIGHT('0' + CAST(x.n AS varchar(2)), 2),
       N'Activity Traders ' + RIGHT('0' + CAST(x.n AS varchar(2)), 2),
       CASE WHEN x.n % 3 IN (0, 1) THEN 1 ELSE 0 END,
       CASE WHEN x.n % 3 IN (0, 2) THEN 1 ELSE 0 END,
       CASE WHEN x.n % 10 = 0 THEN 0 ELSE 1 END,
       s.Id, c.Id,
       DATEADD(hour, -(720 - x.n * 14), @Now)   -- one roughly every 14 hours, from 30 days ago
FROM @Numbers x
JOIN @Places p ON p.Slot = x.n % 8
JOIN dbo.States s ON s.Code = p.StateCode
JOIN dbo.Cities c ON c.StateId = s.Id AND c.Name = p.CityName
WHERE x.n <= 50;

INSERT dbo.Users (Id, FullName, ConsentAcceptedAt, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
                  PasswordHash, SecurityStamp, ConcurrencyStamp, LockoutEnabled, CreatedAt, UpdatedAt)
SELECT u.Id, u.FullName, u.CreatedAt, u.Email, UPPER(u.Email), u.Email, UPPER(u.Email), u.Verified,
       @PasswordHash, REPLACE(CAST(NEWID() AS varchar(36)), '-', ''), CAST(NEWID() AS varchar(36)), 1, u.CreatedAt, u.CreatedAt
FROM @Users u
WHERE NOT EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id OR x.NormalizedEmail = UPPER(u.Email));

INSERT dbo.UserRoles (UserId, RoleId)
SELECT u.Id, r.Id
FROM @Users u
JOIN dbo.Roles r ON (r.Name = N'Buyer' AND u.IsBuyer = 1) OR (r.Name = N'Seller' AND u.IsSeller = 1)
WHERE EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id)
  AND NOT EXISTS (SELECT 1 FROM dbo.UserRoles x WHERE x.UserId = u.Id AND x.RoleId = r.Id);

INSERT dbo.CompanyProfiles (Id, UserId, CompanyName, StateId, CityId, Mobile, Gstin, IsGstinVerified, CreatedAt, UpdatedAt)
SELECT CAST(STUFF(CAST(u.Id AS varchar(36)), 20, 4, '8003') AS uniqueidentifier), u.Id, u.Company, u.StateId, u.CityId,
       '91000001' + RIGHT('0' + CAST(u.n AS varchar(2)), 2), NULL, CASE WHEN u.n % 4 = 0 THEN 1 ELSE 0 END, u.CreatedAt, u.CreatedAt
FROM @Users u
WHERE EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id)
  AND NOT EXISTS (SELECT 1 FROM dbo.CompanyProfiles x WHERE x.UserId = u.Id);

/* ===================== Products ===================== */

DECLARE @Kinds TABLE (Kind int PRIMARY KEY, Slug varchar(120), Title nvarchar(100), UnitName nvarchar(50), BasePrice decimal(12,2));
INSERT @Kinds VALUES
    (0, 'yarn-fibre', N'Cotton yarn', N'Kilogram', 180), (1, 'fabrics', N'Poplin fabric', N'Metre', 70),
    (2, 'garments-apparel', N'Cotton T-shirts', N'Piece', 150), (3, 'spices', N'Turmeric powder', N'Kilogram', 160),
    (4, 'grains-pulses', N'Basmati rice', N'Kilogram', 95), (5, 'corrugated-boxes', N'3-ply cartons', N'Piece', 18),
    (6, 'labels-tapes', N'Packing tape', N'Piece', 35), (7, 'steel-tmt-bars', N'TMT bars', N'Tonne', 54000),
    (8, 'cement-concrete', N'OPC cement bags', N'Piece', 350), (9, 'lighting', N'LED bulbs', N'Piece', 50),
    (10, 'solar-power', N'Solar panels', N'Piece', 14000), (11, 'edible-oils', N'Groundnut oil', N'Litre', 240),
    (12, 'tiles-sanitaryware', N'Vitrified tiles', N'Square foot', 55);

DECLARE @Sellers TABLE (Rank int PRIMARY KEY, n int);
INSERT @Sellers SELECT ROW_NUMBER() OVER (ORDER BY n), n FROM @Users WHERE IsSeller = 1 AND Verified = 1;
DECLARE @SellerCount int = (SELECT COUNT(*) FROM @Sellers);

DECLARE @Products TABLE (
    k int PRIMARY KEY, Id uniqueidentifier, SellerId uniqueidentifier, Title nvarchar(120), CategoryId uniqueidentifier,
    PriceMin decimal(12,2), PriceMax decimal(12,2), UnitId uniqueidentifier, Moq decimal(12,2), StateId uniqueidentifier,
    CityId uniqueidentifier, Keywords nvarchar(500), Status varchar(20), CreatedAt datetime2);

INSERT @Products
SELECT x.n,
       CAST('de500000-0000-4000-8001-000000001' + RIGHT('00' + CAST(x.n AS varchar(3)), 3) AS uniqueidentifier),
       u.Id,
       k.Title + N' grade ' + CHAR(65 + x.n % 4),
       cat.Id,
       ROUND(k.BasePrice * (0.9 + (x.n % 5) * 0.05), 0),
       ROUND(k.BasePrice * (0.9 + (x.n % 5) * 0.05) * 1.2, 0),
       un.Id,
       10 * (x.n % 9 + 1),
       u.StateId, u.CityId,
       LOWER(REPLACE(k.Title, N' ', N',')),
       CASE WHEN x.n % 15 = 0 THEN 'Paused' ELSE 'Active' END,
       -- After the seller registered, and at least a day ago.
       CASE WHEN DATEADD(hour, 3 + x.n % 20, u.CreatedAt) > DATEADD(day, -1, @Now) THEN DATEADD(day, -1, @Now)
            ELSE DATEADD(hour, 3 + x.n % 20, u.CreatedAt) END
FROM @Numbers x
JOIN @Sellers sr ON sr.Rank = (x.n - 1) % @SellerCount + 1
JOIN @Users u ON u.n = sr.n
JOIN @Kinds k ON k.Kind = x.n % 13
JOIN dbo.Categories cat ON cat.Slug = k.Slug
JOIN dbo.Units un ON un.Name = k.UnitName
WHERE x.n <= 80;

INSERT dbo.Products (Id, SellerUserId, Title, Description, CategoryId, PriceMin, PriceMax, UnitId, MinOrderQty,
                     StateId, CityId, Keywords, Status, CreatedAt, UpdatedAt)
SELECT p.Id, p.SellerId, p.Title, N'Demo listing for the admin metrics.', p.CategoryId, p.PriceMin, p.PriceMax, p.UnitId, p.Moq,
       p.StateId, p.CityId, p.Keywords, p.Status, p.CreatedAt, p.CreatedAt
FROM @Products p
WHERE NOT EXISTS (SELECT 1 FROM dbo.Products x WHERE x.Id = p.Id);

/* ===================== Searches (ActivityEvents) ===================== */

DECLARE @Buyers TABLE (Rank int PRIMARY KEY, n int);
INSERT @Buyers SELECT ROW_NUMBER() OVER (ORDER BY n), n FROM @Users WHERE IsBuyer = 1 AND Verified = 1;
DECLARE @BuyerCount int = (SELECT COUNT(*) FROM @Buyers);

-- Only once: searches have no fixed Ids, so skip if this script already added them.
IF NOT EXISTS (SELECT 1 FROM dbo.ActivityEvents a JOIN @Users u ON u.Id = a.ActorUserId WHERE a.EventType = 'SearchPerformed')
BEGIN
    INSERT dbo.ActivityEvents (Id, EventType, ActorUserId, TargetType, TargetId, Metadata, CreatedAt)
    SELECT NEWID(), 'SearchPerformed', u.Id, 'User', u.Id,
           CASE WHEN x.n % 3 = 0
                THEN N'{"text":true,"filters":false,"sort":"best","results":' + CAST(x.n % 12 AS nvarchar(3)) + N'}'
                ELSE N'{"text":true,"filters":true,"sort":"best","results":' + CAST(x.n % 12 AS nvarchar(3)) + N',"categoryId":"' + LOWER(CAST(cat.Id AS nvarchar(36))) + N'"}'
           END,
           -- Spread over the last 29 days, but never before the buyer registered.
           CASE WHEN DATEADD(minute, -((x.n * 211) % (29 * 24 * 60)), @Now) < u.CreatedAt
                THEN DATEADD(minute, 30 + x.n % 600, u.CreatedAt)
                ELSE DATEADD(minute, -((x.n * 211) % (29 * 24 * 60)), @Now) END
    FROM @Numbers x
    JOIN @Buyers b ON b.Rank = (x.n - 1) % @BuyerCount + 1
    JOIN @Users u ON u.n = b.n
    JOIN @Kinds k ON k.Kind = (x.n * 5) % 13
    JOIN dbo.Categories cat ON cat.Slug = k.Slug
    WHERE x.n <= 200;
END;

/* ===================== Deals and offers ===================== */

-- Buyers who don't sell, so a deal is never with yourself.
DECLARE @PureBuyers TABLE (Rank int PRIMARY KEY, n int);
INSERT @PureBuyers SELECT ROW_NUMBER() OVER (ORDER BY n), n FROM @Users WHERE IsBuyer = 1 AND IsSeller = 0 AND Verified = 1;
DECLARE @PureBuyerCount int = (SELECT COUNT(*) FROM @PureBuyers);

DECLARE @Deals TABLE (
    j int PRIMARY KEY, Id uniqueidentifier, ProductK int, BuyerId uniqueidentifier, Status varchar(20), Rounds int,
    GapHours int, CreatedAt datetime2);

INSERT @Deals
SELECT x.n,
       CAST('de500000-0000-4000-8004-000000001' + RIGHT('00' + CAST(x.n AS varchar(3)), 3) AS uniqueidentifier),
       (x.n * 7) % 80 + 1,   -- 7 and 80 share no factor, so every deal is on a different product
       u.Id,
       CASE x.n % 10 WHEN 3 THEN 'Open' WHEN 4 THEN 'Open' WHEN 8 THEN 'Open'
                     WHEN 5 THEN 'Declined' WHEN 6 THEN 'Cancelled' WHEN 7 THEN 'Expired' ELSE 'Finalized' END,
       1 + x.n % 4,
       3 + x.n % 9,
       -- Open deals started in the last 2 days (offers still pending); the rest 5 to 30 days ago.
       CASE WHEN x.n % 10 IN (3, 4, 8) THEN DATEADD(hour, -(12 + x.n % 30), @Now)
            ELSE DATEADD(hour, -((x.n * 11) % 590 + 120), @Now) END
FROM @Numbers x
JOIN @PureBuyers b ON b.Rank = (x.n - 1) % @PureBuyerCount + 1
JOIN @Users u ON u.n = b.n
WHERE x.n <= 60;

-- Open deals need their last offer to be pending and unexpired: keep their rounds within the time since creation.
UPDATE @Deals SET Rounds = CASE WHEN Rounds > 2 THEN 2 ELSE Rounds END, GapHours = 3 WHERE Status = 'Open';

-- A deal starts after its product was listed and its buyer registered. A closed deal needs about 5 days to have
-- run its course; where the product or buyer is newer than that, the deal is an open one instead.
UPDATE d SET Status = 'Open', Rounds = CASE WHEN d.Rounds > 2 THEN 2 ELSE d.Rounds END, GapHours = 3
FROM @Deals d
JOIN @Products p ON p.k = d.ProductK
JOIN @Users u ON u.Id = d.BuyerId
WHERE d.Status <> 'Open'
  AND (p.CreatedAt > DATEADD(hour, -122, @Now) OR u.CreatedAt > DATEADD(hour, -122, @Now));

UPDATE d SET CreatedAt = e.Earliest
FROM @Deals d
JOIN @Products p ON p.k = d.ProductK
JOIN @Users u ON u.Id = d.BuyerId
CROSS APPLY (SELECT DATEADD(hour, 2, CASE WHEN p.CreatedAt > u.CreatedAt THEN p.CreatedAt ELSE u.CreatedAt END) AS Earliest) e
WHERE d.CreatedAt < e.Earliest;

DECLARE @Offers TABLE (
    j int, Seq int, ByBuyer bit, Quantity decimal(12,2), Price decimal(12,2), Status varchar(20), CreatedAt datetime2,
    PRIMARY KEY (j, Seq));

INSERT @Offers
SELECT d.j, s.n,
       CASE WHEN s.n % 2 = 1 THEN 1 ELSE 0 END,
       100 + 10 * d.j,
       ROUND(p.PriceMin * CASE WHEN s.n % 2 = 1 THEN 0.92 + s.n * 0.02 ELSE 1.08 - s.n * 0.02 END, 2),
       CASE WHEN s.n < d.Rounds THEN 'Superseded'
            ELSE CASE d.Status WHEN 'Open' THEN 'Pending' WHEN 'Finalized' THEN 'Accepted' WHEN 'Declined' THEN 'Declined'
                               WHEN 'Cancelled' THEN 'Withdrawn' ELSE 'Expired' END END,
       DATEADD(hour, (s.n - 1) * d.GapHours, d.CreatedAt)
FROM @Deals d
JOIN @Products p ON p.k = d.ProductK
JOIN @Numbers s ON s.n <= d.Rounds;

INSERT dbo.Deals (Id, ProductId, BuyerUserId, SellerUserId, Status, TurnUserId, CounterCount, DeliveryStateId, DeliveryCityId,
                  ProductTitle, ProductCategoryId, ProductCategoryName, UnitId, UnitSymbol, ProductPriceMin, ProductPriceMax,
                  ProductMinOrderQty, AgreedQuantity, AgreedPrice, AgreedQuality,
                  CreatedAt, UpdatedAt, LastActivityAt, FinalizedAt, ClosedAt)
SELECT d.Id, p.Id, d.BuyerId, p.SellerId, d.Status,
       CASE WHEN d.Status <> 'Open' THEN NULL WHEN last.ByBuyer = 1 THEN p.SellerId ELSE d.BuyerId END,
       d.Rounds - 1, bu.StateId, bu.CityId,
       p.Title, p.CategoryId, parent.Name + N' › ' + cat.Name, p.UnitId, un.Symbol, p.PriceMin, p.PriceMax, p.Moq,
       CASE WHEN d.Status = 'Finalized' THEN last.Quantity END,
       CASE WHEN d.Status = 'Finalized' THEN last.Price END,
       CASE WHEN d.Status = 'Finalized' THEN N'As per sample, grade ' + CHAR(65 + d.j % 4) END,
       d.CreatedAt, @Now,
       COALESCE(f.At, last.CreatedAt),
       CASE WHEN d.Status = 'Finalized' THEN f.At END,
       CASE WHEN d.Status IN ('Declined', 'Cancelled', 'Expired') THEN f.At END
FROM @Deals d
JOIN @Products p ON p.k = d.ProductK
JOIN @Users bu ON bu.Id = d.BuyerId
JOIN dbo.Categories cat ON cat.Id = p.CategoryId
JOIN dbo.Categories parent ON parent.Id = cat.ParentId
JOIN dbo.Units un ON un.Id = p.UnitId
CROSS APPLY (SELECT TOP (1) o.* FROM @Offers o WHERE o.j = d.j ORDER BY o.Seq DESC) last
CROSS APPLY (SELECT CASE d.Status
                        WHEN 'Finalized' THEN DATEADD(hour, 2 + d.j % 20, last.CreatedAt)
                        WHEN 'Declined' THEN DATEADD(hour, 1 + d.j % 9, last.CreatedAt)
                        WHEN 'Cancelled' THEN DATEADD(hour, 3, last.CreatedAt)
                        WHEN 'Expired' THEN DATEADD(hour, @Lifetime, last.CreatedAt)
                    END AS At) f
WHERE NOT EXISTS (SELECT 1 FROM dbo.Deals x WHERE x.Id = d.Id);

INSERT dbo.DealOffers (Id, DealId, OfferedByUserId, Sequence, Quantity, PricePerUnit, Quality, Note, IsBelowMoq, Status, ExpiresAt, CreatedAt)
SELECT CAST('de500000-0000-4000-8005-00000002' + RIGHT('00' + CAST(o.j AS varchar(3)), 3) + CAST(o.Seq AS varchar(1)) AS uniqueidentifier),
       d.Id, CASE WHEN o.ByBuyer = 1 THEN d.BuyerId ELSE p.SellerId END, o.Seq, o.Quantity, o.Price,
       N'As per sample, grade ' + CHAR(65 + o.j % 4), NULL,
       CASE WHEN o.Quantity < p.Moq THEN 1 ELSE 0 END, o.Status, DATEADD(hour, @Lifetime, o.CreatedAt), o.CreatedAt
FROM @Offers o
JOIN @Deals d ON d.j = o.j
JOIN @Products p ON p.k = d.ProductK
WHERE EXISTS (SELECT 1 FROM dbo.Deals x WHERE x.Id = d.Id)
  AND NOT EXISTS (SELECT 1 FROM dbo.DealOffers x WHERE x.DealId = d.Id AND x.Sequence = o.Seq);

/* ===================== Reports ===================== */

IF NOT EXISTS (SELECT 1 FROM dbo.Reports r JOIN @Users u ON u.Id = r.ReporterUserId)
BEGIN
    INSERT dbo.Reports (Id, ReporterUserId, TargetType, TargetId, Reason, Details, Status, CreatedAt)
    SELECT NEWID(), u.Id, 'Product', p.Id,
           CASE x.n WHEN 1 THEN 'ContactDetails' WHEN 2 THEN 'Misleading' WHEN 3 THEN 'Spam' WHEN 4 THEN 'Inappropriate' ELSE 'Other' END,
           CASE x.n WHEN 1 THEN N'The photo shows a phone number.' WHEN 2 THEN N'Price is far below the market rate.' ELSE NULL END,
           'Open', DATEADD(hour, -(x.n * 20), @Now)
    FROM @Numbers x
    JOIN @PureBuyers b ON b.Rank = x.n
    JOIN @Users u ON u.n = b.n
    JOIN @Products p ON p.k = x.n * 9
    WHERE x.n <= 5;
END;

/* ===================== Check ===================== */

DECLARE @MissingUsers int = (SELECT COUNT(*) FROM @Users u WHERE NOT EXISTS (SELECT 1 FROM dbo.Users x WHERE x.Id = u.Id));
DECLARE @MissingProducts int = (SELECT COUNT(*) FROM @Products p WHERE NOT EXISTS (SELECT 1 FROM dbo.Products x WHERE x.Id = p.Id));
DECLARE @MissingDeals int = (SELECT COUNT(*) FROM @Deals d WHERE NOT EXISTS (SELECT 1 FROM dbo.Deals x WHERE x.Id = d.Id));

IF @MissingUsers + @MissingProducts + @MissingDeals > 0
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR(N'Demo activity incomplete (%d users, %d products, %d deals missing). Is an email already used by another account? Nothing was saved.', 16, 1, @MissingUsers, @MissingProducts, @MissingDeals);
    RETURN;
END;

COMMIT TRANSACTION;
PRINT N'Demo activity ready: 50 users, 80 products, 200 searches, 60 deals, 5 open reports over the last 30 days. Removed by DEMO_RemoveData.sql.';
