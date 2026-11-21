/*
    JodVyapar - DEMO_SeedDeals.sql
    DEV / DEMO ONLY. A few deals in every state, between the demo users of DEMO_SeedData.sql.

    !! DEMO DATA. DEMO_RemoveData.sql removes these deals together with the demo users. !!
    Not a numbered script: the normal run order and the API tests never run it.

    - Run after DEMO_SeedData.sql, in SQLCMD mode, with one variable (see Database/README.md, "Demo data"):
        ConfirmDatabase   the name of the database you mean to seed (the script stops if it differs)
    - Idempotent: deals use fixed Ids starting 'de500000-0000-4000-8004-' (offers '...-8005-') and are
      only inserted when missing. Times are relative to now, so re-seed a fresh database for fresh timers.
    - What to look for (sign in as these users):
        dev.seller1  Needs my action: a 2,000 kg yarn request (expires in about 5 hours) and a
                     below-minimum-order box request from dev.both. Waiting on them: a poplin quote.
        dev.buyer2   Needs my action: the poplin request they sent with an open price, now quoted at ₹78/m.
                     Closed: a declined basmati deal and an expired polyester deal.
        dev.buyer1   Finalized: turmeric at 500 kg x ₹158 (open it to see the seller's contact details).
                     Closed: a tape deal they cancelled. Needs my action: shirts at the counter cap
                     (only Accept or Decline).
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

IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Id = 'de500000-0000-4000-8000-000000000001')
BEGIN
    RAISERROR(N'Stopped: run DEMO_SeedData.sql first (the demo users and products are missing). Nothing was changed.', 16, 1);
    RETURN;
END;

DECLARE @Now datetime2 = SYSUTCDATETIME();
DECLARE @Lifetime int = 72; -- Deals:OfferLifetimeHours

BEGIN TRANSACTION;

/* ===================== Deals ===================== */

-- Buyer numbers: 1 = buyer1 (Pune), 2 = buyer2 (Surat), 6 = both (Bengaluru). Product numbers as in DEMO_SeedData.
DECLARE @Deals TABLE (Id uniqueidentifier, Product int, Buyer int, Status varchar(20), Counters int, StateCode varchar(2), CityName nvarchar(100));
INSERT @Deals VALUES
    ('de500000-0000-4000-8004-000000000001', 1,  1, 'Open',      0, 'MH', N'Pune'),       -- seller1's turn, expires soon
    ('de500000-0000-4000-8004-000000000002', 3,  2, 'Open',      1, 'GJ', N'Surat'),      -- open price, seller quoted; buyer2's turn
    ('de500000-0000-4000-8004-000000000003', 7,  1, 'Finalized', 2, 'MH', N'Pune'),       -- finalized
    ('de500000-0000-4000-8004-000000000004', 11, 6, 'Open',      0, 'KA', N'Bengaluru'),  -- below minimum order; seller1's turn
    ('de500000-0000-4000-8004-000000000005', 9,  2, 'Declined',  0, 'GJ', N'Surat'),      -- declined by seller3
    ('de500000-0000-4000-8004-000000000006', 13, 1, 'Cancelled', 0, 'MH', N'Pune'),       -- cancelled by buyer1
    ('de500000-0000-4000-8004-000000000007', 2,  2, 'Expired',   1, 'GJ', N'Surat'),      -- expired
    ('de500000-0000-4000-8004-000000000008', 5,  1, 'Open',      5, 'MH', N'Pune');       -- counter cap reached; buyer1's turn

-- Party: B = buyer, S = seller. AgeHours = how long ago the offer was made. Price NULL = "price open".
DECLARE @Offers TABLE (Deal int, Seq int, Party char(1), Quantity decimal(12,2), Price decimal(12,2), Quality nvarchar(200), Note nvarchar(200), Status varchar(20), AgeHours int);
INSERT @Offers VALUES
    (1, 1, 'B', 2000, 170,  N'40s combed, on cones, moisture under 8%', N'Monthly order if quality is consistent.', 'Pending', 67),

    (2, 1, 'B', 5000, NULL, N'60x60 poplin, 58 inch, white', N'Please quote your best price.', 'Superseded', 30),
    (2, 2, 'S', 5000, 78,   N'60x60 poplin, 58 inch, white', N'Price includes packing.', 'Pending', 6),

    (3, 1, 'B', 500, 150, N'Salem turmeric powder, 3% curcumin', NULL, 'Superseded', 90),
    (3, 2, 'S', 500, 165, N'Salem turmeric powder, 3% curcumin', N'25 kg bags.', 'Superseded', 70),
    (3, 3, 'B', 500, 158, N'Salem turmeric powder, 3% curcumin', N'Can pay on delivery.', 'Accepted', 50),

    (4, 1, 'B', 300, 15, N'3-ply brown, 30 kg capacity', N'Trial order before a bigger one.', 'Pending', 10),

    (5, 1, 'B', 20000, 70, N'1121 steam, 20 kg bags', NULL, 'Declined', 100),

    (6, 1, 'B', 500, 28, N'48 mm transparent', NULL, 'Withdrawn', 120),

    (7, 1, 'B', 3000, 115, N'30s polyester spun yarn', NULL, 'Superseded', 160),
    (7, 2, 'S', 3000, 135, N'30s polyester spun yarn', NULL, 'Expired', 80),

    (8, 1, 'B', 200, 330, N'Formal cotton shirts, sizes 38-46, logo', NULL, 'Superseded', 60),
    (8, 2, 'S', 200, 480, N'Formal cotton shirts, sizes 38-46, logo', NULL, 'Superseded', 50),
    (8, 3, 'B', 200, 360, N'Formal cotton shirts, sizes 38-46, logo', NULL, 'Superseded', 40),
    (8, 4, 'S', 200, 450, N'Formal cotton shirts, sizes 38-46, logo', NULL, 'Superseded', 30),
    (8, 5, 'B', 200, 390, N'Formal cotton shirts, sizes 38-46, logo', NULL, 'Superseded', 20),
    (8, 6, 'S', 200, 420, N'Formal cotton shirts, sizes 38-46, logo', N'Final offer.', 'Pending', 4);

DECLARE @Rows TABLE (
    Id uniqueidentifier, DealNo int, ProductId uniqueidentifier, BuyerId uniqueidentifier, SellerId uniqueidentifier,
    Status varchar(20), Counters int, StateId uniqueidentifier, CityId uniqueidentifier);
INSERT @Rows
SELECT d.Id, CAST(RIGHT(CAST(d.Id AS varchar(36)), 2) AS int), p.Id,
       CAST('de500000-0000-4000-8000-00000000000' + CAST(d.Buyer AS varchar(1)) AS uniqueidentifier), p.SellerUserId,
       d.Status, d.Counters, s.Id, c.Id
FROM @Deals d
JOIN dbo.Products p ON p.Id = CAST('de500000-0000-4000-8001-0000000000' + RIGHT('0' + CAST(d.Product AS varchar(2)), 2) AS uniqueidentifier)
JOIN dbo.States s ON s.Code = d.StateCode
JOIN dbo.Cities c ON c.StateId = s.Id AND c.Name = d.CityName;

INSERT dbo.Deals (Id, ProductId, BuyerUserId, SellerUserId, Status, TurnUserId, CounterCount, DeliveryStateId, DeliveryCityId,
                  ProductTitle, ProductCategoryId, ProductCategoryName, UnitId, UnitSymbol, ProductPriceMin, ProductPriceMax,
                  ProductMinOrderQty, ProductImageId, AgreedQuantity, AgreedPrice, AgreedQuality,
                  CreatedAt, UpdatedAt, LastActivityAt, FinalizedAt, ClosedAt)
SELECT r.Id, r.ProductId, r.BuyerId, r.SellerId, r.Status,
       CASE WHEN r.Status <> 'Open' THEN NULL WHEN latest.Party = 'B' THEN r.SellerId ELSE r.BuyerId END,
       r.Counters, r.StateId, r.CityId,
       p.Title, p.CategoryId, parent.Name + N' › ' + cat.Name, p.UnitId, u.Symbol, p.PriceMin, p.PriceMax,
       p.MinOrderQty, (SELECT TOP (1) i.Id FROM dbo.ProductImages i WHERE i.ProductId = p.Id ORDER BY i.SortOrder),
       CASE WHEN r.Status = 'Finalized' THEN latest.Quantity END,
       CASE WHEN r.Status = 'Finalized' THEN latest.Price END,
       CASE WHEN r.Status = 'Finalized' THEN latest.Quality END,
       DATEADD(HOUR, -first.AgeHours, @Now), @Now,
       CASE WHEN r.Status = 'Expired' THEN DATEADD(HOUR, -latest.AgeHours + @Lifetime, @Now) ELSE DATEADD(HOUR, -latest.AgeHours, @Now) END,
       CASE WHEN r.Status = 'Finalized' THEN DATEADD(HOUR, -latest.AgeHours, @Now) END,
       CASE WHEN r.Status = 'Expired' THEN DATEADD(HOUR, -latest.AgeHours + @Lifetime, @Now)
            WHEN r.Status IN ('Declined', 'Cancelled') THEN DATEADD(HOUR, -latest.AgeHours + 2, @Now) END
FROM @Rows r
JOIN dbo.Products p ON p.Id = r.ProductId
JOIN dbo.Categories cat ON cat.Id = p.CategoryId
JOIN dbo.Categories parent ON parent.Id = cat.ParentId
JOIN dbo.Units u ON u.Id = p.UnitId
CROSS APPLY (SELECT TOP (1) o.* FROM @Offers o WHERE o.Deal = r.DealNo ORDER BY o.Seq DESC) latest
CROSS APPLY (SELECT TOP (1) o.* FROM @Offers o WHERE o.Deal = r.DealNo ORDER BY o.Seq) first
WHERE NOT EXISTS (SELECT 1 FROM dbo.Deals x WHERE x.Id = r.Id);

/* ===================== Offers ===================== */

INSERT dbo.DealOffers (Id, DealId, OfferedByUserId, Sequence, Quantity, PricePerUnit, Quality, Note, IsBelowMoq, Status, ExpiresAt, CreatedAt)
SELECT CAST('de500000-0000-4000-8005-0000000' + RIGHT('00' + CAST(o.Deal AS varchar(3)), 3) + RIGHT('00' + CAST(o.Seq AS varchar(2)), 2) AS uniqueidentifier),
       r.Id, CASE o.Party WHEN 'B' THEN r.BuyerId ELSE r.SellerId END, o.Seq, o.Quantity, o.Price, o.Quality, o.Note,
       CASE WHEN o.Quantity < d.ProductMinOrderQty THEN 1 ELSE 0 END, o.Status,
       DATEADD(HOUR, @Lifetime - o.AgeHours, @Now), DATEADD(HOUR, -o.AgeHours, @Now)
FROM @Offers o
JOIN @Rows r ON r.DealNo = o.Deal
JOIN dbo.Deals d ON d.Id = r.Id
WHERE NOT EXISTS (SELECT 1 FROM dbo.DealOffers x WHERE x.DealId = r.Id AND x.Sequence = o.Seq);

/* ===================== Check ===================== */

DECLARE @MissingDeals int = (SELECT COUNT(*) FROM @Deals d WHERE NOT EXISTS (SELECT 1 FROM dbo.Deals x WHERE x.Id = d.Id));
DECLARE @MissingOffers int = (SELECT COUNT(*) FROM @Offers o JOIN @Rows r ON r.DealNo = o.Deal
                              WHERE NOT EXISTS (SELECT 1 FROM dbo.DealOffers x WHERE x.DealId = r.Id AND x.Sequence = o.Seq));

IF @MissingDeals + @MissingOffers > 0
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR(N'Demo deals incomplete (%d deals, %d offers missing). Is DEMO_SeedData.sql loaded? Nothing was saved.', 16, 1, @MissingDeals, @MissingOffers);
    RETURN;
END;

COMMIT TRANSACTION;
PRINT N'Demo deals ready: 8 deals (4 open, 1 finalized, 1 declined, 1 cancelled, 1 expired). Removed by DEMO_RemoveData.sql.';
