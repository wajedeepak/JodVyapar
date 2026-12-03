/*
    JodVyapar - DEMO_SeedSliceA.sql
    DEV / DEMO ONLY. Business types, verification documents in every state, and finalized deals with and without
    an outcome, between the demo users of DEMO_SeedData.sql.

    !! DEMO DATA. DEMO_RemoveData.sql removes all of it together with the demo users. !!
    Not a numbered script: the normal run order and the API tests never run it.

    - Run after 09_UnitsVerificationOutcome.sql, DEMO_SeedData.sql and DEMO_SeedDeals.sql, in SQLCMD mode, with one
      variable (see Database/README.md, "Demo data"):
        ConfirmDatabase   the name of the database you mean to seed (the script stops if it differs)
    - Then copy the sample file to the seeded document paths: .\Database\demo\Copy-DemoDocuments.ps1
      (without it the admin document viewer says the file is missing).
    - Idempotent: documents use fixed Ids starting 'de500000-0000-4000-8008-', deals '...-8006-', offers '...-8007-';
      rows are only inserted when missing. Times are relative to now.
    - What to look for:
        Admin > Verifications   Pending: dev.seller2 (2 documents, Other) and dev.buyer2 (1 document).
                                Approved: dev.seller1. Rejected: dev.both (with a reason).
        dev.buyer1 search       "turmeric" with price 100-150 per kg: the Chennai powder (₹140-180/kg) and the
                                Sangli fingers sold per tonne (₹1,15,000-1,30,000/t = ₹115-130/kg). Choose
                                "per litre" instead: both are hidden ("2 results hidden: different unit type").
                                Products of dev.seller1 show "Documents verified".
        Deals > Finalized       dev.buyer1: TMT bars (awaiting outcome, finalized 10 days ago, so the hourly job
                                sends the "Did this deal go through?" reminder about 2 minutes after the API starts),
                                and the turmeric deal from DEMO_SeedDeals (awaiting outcome).
                                dev.buyer2: turmeric powder, Completed. dev.both: poplin, Fell through (with a reason).
        Admin > Overview        Completed deals, completion rate and "Outcome not reported".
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
   OR OBJECT_ID(N'dbo.VerificationDocuments', N'U') IS NULL
BEGIN
    RAISERROR(N'Stopped: run 09_UnitsVerificationOutcome.sql and DEMO_SeedData.sql first. Nothing was changed.', 16, 1);
    RETURN;
END;

DECLARE @Now datetime2 = SYSUTCDATETIME();
DECLARE @Lifetime int = 72; -- Deals:OfferLifetimeHours

-- An admin to record as the reviewer (the first one, by creation time). Reviews are left unattributed without one.
DECLARE @AdminId uniqueidentifier = (
    SELECT TOP (1) u.Id FROM dbo.Users u
    JOIN dbo.UserRoles ur ON ur.UserId = u.Id
    JOIN dbo.Roles r ON r.Id = ur.RoleId AND r.NormalizedName = 'ADMIN'
    ORDER BY u.CreatedAt);

BEGIN TRANSACTION;

/* ===================== Business types ===================== */

UPDATE p SET BusinessType = v.BusinessType, UpdatedAt = @Now
FROM dbo.CompanyProfiles p
JOIN (VALUES
    ('de500000-0000-4000-8000-000000000001', 'Individual'),
    ('de500000-0000-4000-8000-000000000002', 'Company'),
    ('de500000-0000-4000-8000-000000000003', 'Company'),
    ('de500000-0000-4000-8000-000000000004', 'Other'),
    ('de500000-0000-4000-8000-000000000005', 'Farmer'),
    ('de500000-0000-4000-8000-000000000006', 'Company')
) AS v (UserId, BusinessType) ON p.UserId = v.UserId
WHERE p.BusinessType IS NULL;

/* ===================== Verification documents ===================== */

-- User numbers as in DEMO_SeedData. Files: copy Database/demo/files/demo-document.pdf to each StoragePath
-- under PrivateFileStorage:RootPath (Copy-DemoDocuments.ps1 does it).
DECLARE @Docs TABLE (No int, UserNo int, DocumentType varchar(30), FileName nvarchar(255), Status varchar(10), Reason nvarchar(200), AgeHours int);
INSERT @Docs VALUES
    (1, 4, 'TraderLicence',     N'mandi-licence.pdf',      'Pending',  NULL, 30),
    (2, 4, 'BankPassbook',      N'passbook-first-page.pdf', 'Pending', NULL, 29),
    (3, 2, 'UdyamRegistration', N'udyam-certificate.pdf',  'Pending',  NULL, 5),
    (4, 3, 'UdyamRegistration', N'udyam-iyer.pdf',         'Approved', NULL, 200),
    (5, 6, 'OtherBusinessProof', N'shop-photo.pdf',        'Rejected', N'The document is not readable. Please upload a clearer scan or your Udyam certificate.', 100);

INSERT dbo.VerificationDocuments (Id, UserId, DocumentType, StoragePath, OriginalFileName, ContentType, SizeBytes, Status,
                                  ReviewedByAdminId, ReviewedAt, RejectionReason, CreatedAt)
SELECT CAST('de500000-0000-4000-8008-0000000000' + RIGHT('0' + CAST(d.No AS varchar(2)), 2) AS uniqueidentifier),
       CAST('de500000-0000-4000-8000-00000000000' + CAST(d.UserNo AS varchar(1)) AS uniqueidentifier),
       d.DocumentType,
       N'verification/demo/document-' + CAST(d.No AS nvarchar(2)) + N'.pdf',
       d.FileName, 'application/pdf', 663, d.Status,
       CASE WHEN d.Status = 'Pending' THEN NULL ELSE @AdminId END,
       CASE WHEN d.Status = 'Pending' THEN NULL ELSE DATEADD(HOUR, -d.AgeHours + 24, @Now) END,
       d.Reason,
       DATEADD(HOUR, -d.AgeHours, @Now)
FROM @Docs d
WHERE NOT EXISTS (SELECT 1 FROM dbo.VerificationDocuments x
                  WHERE x.Id = CAST('de500000-0000-4000-8008-0000000000' + RIGHT('0' + CAST(d.No AS varchar(2)), 2) AS uniqueidentifier));

UPDATE p SET DocumentVerificationStatus = v.Status, DocumentRejectionReason = v.Reason, UpdatedAt = @Now
FROM dbo.CompanyProfiles p
JOIN (VALUES
    ('de500000-0000-4000-8000-000000000002', 'Pending',  CAST(NULL AS nvarchar(200))),
    ('de500000-0000-4000-8000-000000000003', 'Approved', NULL),
    ('de500000-0000-4000-8000-000000000004', 'Pending',  NULL),
    ('de500000-0000-4000-8000-000000000006', 'Rejected', N'The document is not readable. Please upload a clearer scan or your Udyam certificate.')
) AS v (UserId, Status, Reason) ON p.UserId = v.UserId
WHERE p.DocumentVerificationStatus = 'None';

/* ===================== Finalized deals with and without an outcome ===================== */

-- Buyer numbers: 1 = buyer1, 2 = buyer2, 6 = both. Products as in DEMO_SeedData. AgeDays = finalized that many days ago.
DECLARE @Deals TABLE (No int, Product int, Buyer int, Quantity decimal(12,2), Price decimal(12,2), Quality nvarchar(200),
                      StateCode varchar(2), CityName nvarchar(100), AgeDays int, Outcome varchar(20), Reason nvarchar(200), SetBy char(1), Reminded bit);
INSERT @Deals VALUES
    (1, 14, 1, 10,   54000, N'Fe 500D, 12 mm and 16 mm, ISI marked', 'MH', N'Pune',      10, 'None',        NULL, NULL, 0),
    (2, 7,  2, 300,  150,   N'Salem turmeric powder, 3% curcumin',   'GJ', N'Surat',     5,  'Completed',   NULL, 'B',  0),
    (3, 3,  6, 2000, 72,    N'60x60 poplin, 58 inch, white',         'KA', N'Bengaluru', 12, 'FellThrough', N'Delivery date could not be met.', 'S', 1);

DECLARE @Rows TABLE (Id uniqueidentifier, No int, ProductId uniqueidentifier, BuyerId uniqueidentifier, SellerId uniqueidentifier,
                     StateId uniqueidentifier, CityId uniqueidentifier, FinalizedAt datetime2);
INSERT @Rows
SELECT CAST('de500000-0000-4000-8006-0000000000' + RIGHT('0' + CAST(d.No AS varchar(2)), 2) AS uniqueidentifier), d.No, p.Id,
       CAST('de500000-0000-4000-8000-00000000000' + CAST(d.Buyer AS varchar(1)) AS uniqueidentifier), p.SellerUserId,
       s.Id, c.Id, DATEADD(DAY, -d.AgeDays, @Now)
FROM @Deals d
JOIN dbo.Products p ON p.Id = CAST('de500000-0000-4000-8001-0000000000' + RIGHT('0' + CAST(d.Product AS varchar(2)), 2) AS uniqueidentifier)
JOIN dbo.States s ON s.Code = d.StateCode
JOIN dbo.Cities c ON c.StateId = s.Id AND c.Name = d.CityName;

INSERT dbo.Deals (Id, ProductId, BuyerUserId, SellerUserId, Status, TurnUserId, CounterCount, DeliveryStateId, DeliveryCityId,
                  ProductTitle, ProductCategoryId, ProductCategoryName, UnitId, UnitSymbol, ProductPriceMin, ProductPriceMax,
                  ProductMinOrderQty, ProductImageId, AgreedQuantity, AgreedPrice, AgreedQuality,
                  CreatedAt, UpdatedAt, LastActivityAt, FinalizedAt,
                  Outcome, OutcomeReason, OutcomeSetByUserId, OutcomeSetAt, OutcomeReminderSentAt)
SELECT r.Id, r.ProductId, r.BuyerId, r.SellerId, 'Finalized', NULL, 0, r.StateId, r.CityId,
       p.Title, p.CategoryId, parent.Name + N' › ' + cat.Name, p.UnitId, u.Symbol, p.PriceMin, p.PriceMax,
       p.MinOrderQty, (SELECT TOP (1) i.Id FROM dbo.ProductImages i WHERE i.ProductId = p.Id ORDER BY i.SortOrder),
       d.Quantity, d.Price, d.Quality,
       DATEADD(HOUR, -20, r.FinalizedAt), @Now, r.FinalizedAt, r.FinalizedAt,
       d.Outcome, d.Reason,
       CASE d.SetBy WHEN 'B' THEN r.BuyerId WHEN 'S' THEN r.SellerId END,
       CASE WHEN d.Outcome <> 'None' THEN DATEADD(DAY, 2, r.FinalizedAt) END,
       CASE WHEN d.Reminded = 1 THEN DATEADD(DAY, 7, r.FinalizedAt) END
FROM @Rows r
JOIN @Deals d ON d.No = r.No
JOIN dbo.Products p ON p.Id = r.ProductId
JOIN dbo.Categories cat ON cat.Id = p.CategoryId
JOIN dbo.Categories parent ON parent.Id = cat.ParentId
JOIN dbo.Units u ON u.Id = p.UnitId
WHERE NOT EXISTS (SELECT 1 FROM dbo.Deals x WHERE x.Id = r.Id);

-- One offer each: the buyer's request, accepted by the seller.
INSERT dbo.DealOffers (Id, DealId, OfferedByUserId, Sequence, Quantity, PricePerUnit, Quality, Note, IsBelowMoq, Status, ExpiresAt, CreatedAt)
SELECT CAST('de500000-0000-4000-8007-0000000' + RIGHT('00' + CAST(r.No AS varchar(3)), 3) + '01' AS uniqueidentifier),
       r.Id, r.BuyerId, 1, d.Quantity, d.Price, d.Quality, NULL,
       CASE WHEN d.Quantity < x.ProductMinOrderQty THEN 1 ELSE 0 END, 'Accepted',
       DATEADD(HOUR, @Lifetime - 20, r.FinalizedAt), DATEADD(HOUR, -20, r.FinalizedAt)
FROM @Rows r
JOIN @Deals d ON d.No = r.No
JOIN dbo.Deals x ON x.Id = r.Id
WHERE NOT EXISTS (SELECT 1 FROM dbo.DealOffers o WHERE o.DealId = r.Id);

-- The outcome changes, as the API logs them (shown in the admin deal timeline).
INSERT dbo.ActivityEvents (Id, EventType, ActorUserId, TargetType, TargetId, Metadata, CreatedAt)
SELECT NEWID(), 'OutcomeSet', x.OutcomeSetByUserId, 'Deal', x.Id,
       CONCAT(N'{"dealId":"', LOWER(CAST(x.Id AS nvarchar(36))), N'","previous":"None","outcome":"', x.Outcome, N'"}'),
       x.OutcomeSetAt
FROM dbo.Deals x
JOIN @Rows r ON r.Id = x.Id
WHERE x.Outcome <> 'None'
  AND NOT EXISTS (SELECT 1 FROM dbo.ActivityEvents e WHERE e.EventType = 'OutcomeSet' AND e.TargetId = x.Id);

/* ===================== Check ===================== */

DECLARE @Missing int =
      (SELECT COUNT(*) FROM @Deals d WHERE NOT EXISTS (SELECT 1 FROM @Rows r JOIN dbo.Deals x ON x.Id = r.Id WHERE r.No = d.No))
    + (SELECT COUNT(*) FROM @Docs d WHERE NOT EXISTS (SELECT 1 FROM dbo.VerificationDocuments x
                                                      WHERE x.Id = CAST('de500000-0000-4000-8008-0000000000' + RIGHT('0' + CAST(d.No AS varchar(2)), 2) AS uniqueidentifier)));

IF @Missing > 0
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR(N'Slice A demo data incomplete (%d rows missing). Is DEMO_SeedData.sql loaded? Nothing was saved.', 16, 1, @Missing);
    RETURN;
END;

COMMIT TRANSACTION;
PRINT N'Slice A demo data ready: business types, 5 verification documents (3 pending, 1 approved, 1 rejected), 3 finalized deals (1 awaiting outcome, 1 completed, 1 fell through). Removed by DEMO_RemoveData.sql.';
PRINT N'Next: run .\Database\demo\Copy-DemoDocuments.ps1 so the admin document viewer can show the files.';
