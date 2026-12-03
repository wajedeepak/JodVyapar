/*
    JodVyapar - 09_UnitsVerificationOutcome.sql
    Slice A: unit groups and conversion factors (buyer search price filter), business type and document
    verification on company profiles, the VerificationDocuments table, and the deal outcome after finalization.

    - Run after 01 to 08 (see Database/README.md).
    - Idempotent: objects that already exist are skipped and unit factors are set by fixed GUID, so it is safe to re-run.
    - Must match the EF Core mapping (UnitConfiguration, CompanyProfileConfiguration,
      VerificationDocumentConfiguration, DealConfiguration).
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

/* ===================== Units: group and factor ===================== */

-- Mass, Volume, Length, Area or Count. NULL = no conversion: the unit only matches itself (box, carton, set).
IF COL_LENGTH(N'dbo.Units', N'UnitGroup') IS NULL
    ALTER TABLE dbo.Units ADD UnitGroup varchar(10) NULL;
GO

-- How many base units one unit is (gram, millilitre, metre, square metre, piece).
IF COL_LENGTH(N'dbo.Units', N'ToBaseFactor') IS NULL
    ALTER TABLE dbo.Units ADD ToBaseFactor decimal(18,8) NOT NULL CONSTRAINT DF_Units_ToBaseFactor DEFAULT 1;
GO

-- New unit: Millilitre (fixed GUID = MD5("jodvyapar:unit:millilitre"), same scheme as 04_Products.sql).
IF NOT EXISTS (SELECT 1 FROM dbo.Units WHERE Id = '9257f276-e98b-fb4e-a313-b5c2752dc737')
    INSERT dbo.Units (Id, Name, Symbol, SortOrder, UnitGroup, ToBaseFactor)
    VALUES ('9257f276-e98b-fb4e-a313-b5c2752dc737', N'Millilitre', N'ml', 15, 'Volume', 1.0);
GO

UPDATE u
SET UnitGroup = v.UnitGroup, ToBaseFactor = v.ToBaseFactor, UpdatedAt = SYSUTCDATETIME()
FROM dbo.Units u
JOIN (VALUES
    ('3ecb06ae-ecfc-45a8-e7dc-6da98a64955c', 'Mass',   1.0),          -- Gram
    ('c3bf02ab-4cd4-ead0-2b19-027196960dea', 'Mass',   1000.0),       -- Kilogram
    ('6a5a24f0-e7d5-dacf-654d-c08f4c883c07', 'Mass',   100000.0),     -- Quintal (100 kg)
    ('7ba72bee-eba4-621f-b00a-67a0f886e0e9', 'Mass',   1000000.0),    -- Tonne (1,000 kg)
    ('9257f276-e98b-fb4e-a313-b5c2752dc737', 'Volume', 1.0),          -- Millilitre
    ('f1c7126e-1cd2-1191-bd81-308c8ba80938', 'Volume', 1000.0),       -- Litre
    ('4e4c9141-35a8-f9bf-7fb9-83631468319f', 'Length', 1.0),          -- Metre
    ('4e7a84e9-fe3f-0c48-107a-872f86ce6ed9', 'Area',   1.0),          -- Square metre
    ('ff9a61c7-c9ad-c598-1ade-b250841b37f5', 'Area',   0.09290304),   -- Square foot
    ('315b32df-156e-9b8a-76d9-517d4b0617e7', 'Count',  1.0),          -- Piece
    ('00bd4869-2bb7-93d6-9dc9-5590babf5299', 'Count',  2.0),          -- Pair
    ('9ee91d3f-37a5-542e-4a9b-b08433fa3874', 'Count',  12.0),         -- Dozen
    ('8ee8603a-a238-1bed-6b63-be99d9df637c', NULL,     1.0),          -- Box (contents vary)
    ('a5149902-eb47-843d-e686-fb77a2956431', NULL,     1.0),          -- Carton (contents vary)
    ('b5a765ac-011c-c34a-8994-378e71b61102', NULL,     1.0)           -- Set (contents vary)
) AS v (Id, UnitGroup, ToBaseFactor) ON u.Id = v.Id
WHERE ISNULL(u.UnitGroup, '') <> ISNULL(v.UnitGroup, '') OR u.ToBaseFactor <> v.ToBaseFactor;
GO

/* ===================== CompanyProfiles: business type and document verification ===================== */

-- Farmer, Individual, Company or Other. NULL for users who registered before it was asked.
IF COL_LENGTH(N'dbo.CompanyProfiles', N'BusinessType') IS NULL
    ALTER TABLE dbo.CompanyProfiles ADD BusinessType varchar(20) NULL;
GO

-- None, Pending, Approved or Rejected (the user's overall document verification).
IF COL_LENGTH(N'dbo.CompanyProfiles', N'DocumentVerificationStatus') IS NULL
    ALTER TABLE dbo.CompanyProfiles ADD DocumentVerificationStatus varchar(10) NOT NULL
        CONSTRAINT DF_CompanyProfiles_DocumentVerificationStatus DEFAULT 'None';
GO

IF COL_LENGTH(N'dbo.CompanyProfiles', N'DocumentRejectionReason') IS NULL
    ALTER TABLE dbo.CompanyProfiles ADD DocumentRejectionReason nvarchar(200) NULL;
GO

-- The admin verification queue filters on status.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_CompanyProfiles_DocumentVerificationStatus' AND object_id = OBJECT_ID(N'dbo.CompanyProfiles'))
    CREATE INDEX IX_CompanyProfiles_DocumentVerificationStatus ON dbo.CompanyProfiles (DocumentVerificationStatus, UpdatedAt);
GO

/* ===================== VerificationDocuments ===================== */

-- Files live in private storage (never the public media endpoint); StoragePath is relative to its root.
IF OBJECT_ID(N'dbo.VerificationDocuments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.VerificationDocuments (
        Id                uniqueidentifier NOT NULL,
        UserId            uniqueidentifier NOT NULL,
        DocumentType      varchar(30)      NOT NULL,
        StoragePath       nvarchar(300)    NOT NULL,
        OriginalFileName  nvarchar(255)    NOT NULL,
        ContentType       varchar(50)      NOT NULL,
        SizeBytes         bigint           NOT NULL,
        Status            varchar(10)      NOT NULL CONSTRAINT DF_VerificationDocuments_Status DEFAULT 'Pending',
        ReviewedByAdminId uniqueidentifier NULL,
        ReviewedAt        datetime2        NULL,
        RejectionReason   nvarchar(200)    NULL,
        CreatedAt         datetime2        NOT NULL CONSTRAINT DF_VerificationDocuments_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_VerificationDocuments PRIMARY KEY (Id),
        CONSTRAINT FK_VerificationDocuments_Users_UserId FOREIGN KEY (UserId) REFERENCES dbo.Users (Id),
        CONSTRAINT FK_VerificationDocuments_Users_ReviewedByAdminId FOREIGN KEY (ReviewedByAdminId) REFERENCES dbo.Users (Id)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_VerificationDocuments_UserId_Status' AND object_id = OBJECT_ID(N'dbo.VerificationDocuments'))
    CREATE INDEX IX_VerificationDocuments_UserId_Status ON dbo.VerificationDocuments (UserId, Status);
GO

/* ===================== Deals: outcome after finalization ===================== */

-- None, Completed or FellThrough. Only a Finalized deal gets anything but None.
IF COL_LENGTH(N'dbo.Deals', N'Outcome') IS NULL
    ALTER TABLE dbo.Deals ADD Outcome varchar(20) NOT NULL CONSTRAINT DF_Deals_Outcome DEFAULT 'None';
GO

IF COL_LENGTH(N'dbo.Deals', N'OutcomeReason') IS NULL
    ALTER TABLE dbo.Deals ADD OutcomeReason nvarchar(200) NULL;
GO

IF COL_LENGTH(N'dbo.Deals', N'OutcomeSetByUserId') IS NULL
    ALTER TABLE dbo.Deals ADD OutcomeSetByUserId uniqueidentifier NULL
        CONSTRAINT FK_Deals_Users_OutcomeSetByUserId FOREIGN KEY REFERENCES dbo.Users (Id);
GO

IF COL_LENGTH(N'dbo.Deals', N'OutcomeSetAt') IS NULL
    ALTER TABLE dbo.Deals ADD OutcomeSetAt datetime2 NULL;
GO

-- When the one "Did this deal go through?" reminder was sent (never sent twice).
IF COL_LENGTH(N'dbo.Deals', N'OutcomeReminderSentAt') IS NULL
    ALTER TABLE dbo.Deals ADD OutcomeReminderSentAt datetime2 NULL;
GO
