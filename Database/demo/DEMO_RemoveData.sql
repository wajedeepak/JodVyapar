/*
    JodVyapar - DEMO_RemoveData.sql
    Removes ALL demo data added by DEMO_SeedData.sql, plus everything the demo accounts did. Run it
    before the site goes public. Real users and their data are never touched.

    - Run in SQLCMD mode with one variable (see Database/README.md, "Demo data"):
        ConfirmDatabase   the name of the database you mean to clean (the script stops if it differs)
    - A demo user is a user whose Id starts with 'de500000-0000-4000-8000-' AND whose email ends with
      '@example.com'. Both must hold, so a real account can never match.
    - Removed (hard delete, not soft delete):
        * the demo users, with their roles, company profiles, sign-in codes, claims, logins and tokens
        * every product they own, including ones created live during the demo
        * every deal (with its offers) they are part of, or that is about a demo product (a real
          buyer's quote request on a demo product goes too, because the product does)
        * reports made by a demo user, or about a demo product or demo deal
        * admin audit-log entries about demo users, products or deals
        * images of those products (the rows; the files are listed so they can be deleted, see below)
        * activity events done BY a demo user, or ABOUT a demo user or demo product (e.g. a real
          buyer opening a demo product), so analytics start clean
    - The image FILES live in the API's file storage (FileStorage:RootPath), not in the database. The
      first result set lists their StoragePath values; delete those files after the script succeeds.
    - All in one transaction: it either removes everything or nothing, and checks nothing is left.
    - Idempotent: running it again when the data is gone does nothing.
    - Accounts registered by hand during a demo (with a real email) are NOT demo users; remove those
      separately if needed.
    - When a later feature adds a table that points at users, products or deals, add it here.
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

BEGIN TRANSACTION;

DECLARE @DemoUsers TABLE (Id uniqueidentifier PRIMARY KEY);
INSERT @DemoUsers (Id)
SELECT u.Id
FROM dbo.Users u
WHERE CAST(u.Id AS varchar(36)) LIKE 'de500000-0000-4000-8000-%'
  AND u.NormalizedEmail LIKE N'%@EXAMPLE.COM';

DECLARE @DemoProducts TABLE (Id uniqueidentifier PRIMARY KEY);
INSERT @DemoProducts (Id)
SELECT p.Id FROM dbo.Products p WHERE p.SellerUserId IN (SELECT Id FROM @DemoUsers);

DECLARE @DemoDeals TABLE (Id uniqueidentifier PRIMARY KEY);
INSERT @DemoDeals (Id)
SELECT d.Id FROM dbo.Deals d
WHERE d.BuyerUserId IN (SELECT Id FROM @DemoUsers)
   OR d.SellerUserId IN (SELECT Id FROM @DemoUsers)
   OR d.ProductId IN (SELECT Id FROM @DemoProducts);

-- Image files to delete from file storage afterwards (empty if no images were uploaded).
SELECT i.StoragePath AS ImageFileToDelete
FROM dbo.ProductImages i
WHERE i.ProductId IN (SELECT Id FROM @DemoProducts);

DECLARE @Users int = (SELECT COUNT(*) FROM @DemoUsers);
DECLARE @Products int = (SELECT COUNT(*) FROM @DemoProducts);
DECLARE @Deals int = (SELECT COUNT(*) FROM @DemoDeals);

DELETE FROM dbo.ActivityEvents
WHERE ActorUserId IN (SELECT Id FROM @DemoUsers)
   OR (TargetType = 'User' AND TargetId IN (SELECT Id FROM @DemoUsers))
   OR (TargetType = 'Product' AND TargetId IN (SELECT Id FROM @DemoProducts))
   OR (TargetType = 'Deal' AND TargetId IN (SELECT Id FROM @DemoDeals));
DECLARE @Events int = @@ROWCOUNT;

DELETE FROM dbo.Reports
WHERE ReporterUserId IN (SELECT Id FROM @DemoUsers)
   OR (TargetType = 'Product' AND TargetId IN (SELECT Id FROM @DemoProducts))
   OR (TargetType = 'Deal' AND TargetId IN (SELECT Id FROM @DemoDeals));
DECLARE @Reports int = @@ROWCOUNT;

-- Admin audit entries about demo users, products or deals (the admins themselves are real accounts and stay).
DELETE FROM dbo.AdminAuditLog
WHERE TargetId IN (SELECT Id FROM @DemoUsers)
   OR TargetId IN (SELECT Id FROM @DemoProducts)
   OR TargetId IN (SELECT Id FROM @DemoDeals);

-- Offers cascade with their deal.
DELETE FROM dbo.Deals WHERE Id IN (SELECT Id FROM @DemoDeals);

-- Verification documents uploaded by demo users. The files stay in private storage (random names, no
-- database row points at them any more); delete the demo users' folders under PrivateFileStorage:RootPath if you want them gone.
DELETE FROM dbo.VerificationDocuments WHERE UserId IN (SELECT Id FROM @DemoUsers);
DECLARE @Documents int = @@ROWCOUNT;

DELETE FROM dbo.ProductImages WHERE ProductId IN (SELECT Id FROM @DemoProducts);
DECLARE @Images int = @@ROWCOUNT;

DELETE FROM dbo.Products WHERE Id IN (SELECT Id FROM @DemoProducts);

-- Cascades to UserRoles, CompanyProfiles, EmailOtps, UserClaims, UserLogins and UserTokens.
DELETE FROM dbo.Users WHERE Id IN (SELECT Id FROM @DemoUsers);

/* ===================== Check ===================== */

DECLARE @Left int =
      (SELECT COUNT(*) FROM dbo.Users WHERE Id IN (SELECT Id FROM @DemoUsers))
    + (SELECT COUNT(*) FROM dbo.Products WHERE SellerUserId IN (SELECT Id FROM @DemoUsers))
    + (SELECT COUNT(*) FROM dbo.Deals WHERE BuyerUserId IN (SELECT Id FROM @DemoUsers) OR SellerUserId IN (SELECT Id FROM @DemoUsers))
    + (SELECT COUNT(*) FROM dbo.Reports WHERE ReporterUserId IN (SELECT Id FROM @DemoUsers))
    + (SELECT COUNT(*) FROM dbo.CompanyProfiles WHERE UserId IN (SELECT Id FROM @DemoUsers))
    + (SELECT COUNT(*) FROM dbo.UserRoles WHERE UserId IN (SELECT Id FROM @DemoUsers))
    + (SELECT COUNT(*) FROM dbo.EmailOtps WHERE UserId IN (SELECT Id FROM @DemoUsers))
    + (SELECT COUNT(*) FROM dbo.VerificationDocuments WHERE UserId IN (SELECT Id FROM @DemoUsers))
    + (SELECT COUNT(*) FROM dbo.ActivityEvents WHERE ActorUserId IN (SELECT Id FROM @DemoUsers));

IF @Left > 0
BEGIN
    ROLLBACK TRANSACTION;
    RAISERROR(N'Stopped: %d demo rows would remain. Nothing was removed.', 16, 1, @Left);
    RETURN;
END;

COMMIT TRANSACTION;
PRINT CONCAT(N'Demo data removed: ', @Users, N' users, ', @Products, N' products, ', @Deals, N' deals, ',
             @Images, N' image rows, ', @Documents, N' verification documents, ', @Reports, N' reports, ', @Events, N' activity events.');
