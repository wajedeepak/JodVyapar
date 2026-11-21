/*
    JodVyapar - 07_Deals.sql
    Deals (a buyer's quote request on a product and the offers that follow), and Reports.

    - Run after 01 to 06 (see Database/README.md).
    - Idempotent: objects that already exist are skipped, so it is safe to re-run.
    - Must match the EF Core mapping (DealConfiguration, DealOfferConfiguration, ReportConfiguration).
    - A deal keeps a snapshot of the product at request time (title, category, unit, prices, MOQ, first
      image), so later product edits never change an existing deal.
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

/* ===================== Deal numbers ===================== */

-- Human-readable, unique deal numbers: JV-000001, JV-000002, ... (more digits after 999999).
IF OBJECT_ID(N'dbo.DealNumberSequence', N'SO') IS NULL
    CREATE SEQUENCE dbo.DealNumberSequence AS int START WITH 1 INCREMENT BY 1;
GO

/* ===================== Deals ===================== */

IF OBJECT_ID(N'dbo.Deals', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Deals (
        Id                  uniqueidentifier NOT NULL,
        -- Every NEXT VALUE FOR in one statement returns the same number, so the padding and the value agree.
        DealNumber          varchar(12)      NOT NULL CONSTRAINT DF_Deals_DealNumber DEFAULT (
                                CONCAT('JV-',
                                       REPLICATE('0', 6 - LEN(CAST(NEXT VALUE FOR dbo.DealNumberSequence AS varchar(9)))),
                                       NEXT VALUE FOR dbo.DealNumberSequence)),
        ProductId           uniqueidentifier NOT NULL,
        BuyerUserId         uniqueidentifier NOT NULL,
        SellerUserId        uniqueidentifier NOT NULL,
        Status              varchar(20)      NOT NULL,
        TurnUserId          uniqueidentifier NULL,
        CounterCount        int              NOT NULL CONSTRAINT DF_Deals_CounterCount DEFAULT 0,
        DeliveryStateId     uniqueidentifier NOT NULL,
        DeliveryCityId      uniqueidentifier NOT NULL,
        NeededBy            date             NULL,
        -- Product snapshot at request time.
        ProductTitle        nvarchar(120)    NOT NULL,
        ProductCategoryId   uniqueidentifier NOT NULL,
        ProductCategoryName nvarchar(250)    NOT NULL,
        UnitId              uniqueidentifier NOT NULL,
        UnitSymbol          nvarchar(20)     NOT NULL,
        ProductPriceMin     decimal(12,2)    NOT NULL,
        ProductPriceMax     decimal(12,2)    NULL,
        ProductMinOrderQty  decimal(12,2)    NOT NULL,
        ProductImageId      uniqueidentifier NULL,
        -- Locked when the deal is finalized.
        AgreedQuantity      decimal(12,2)    NULL,
        AgreedPrice         decimal(12,2)    NULL,
        AgreedQuality       nvarchar(200)    NULL,
        -- Optimistic concurrency: bumped on every change, so two simultaneous actions can't both win.
        Version             int              NOT NULL CONSTRAINT DF_Deals_Version DEFAULT 0,
        CreatedAt           datetime2        NOT NULL CONSTRAINT DF_Deals_CreatedAt DEFAULT SYSUTCDATETIME(),
        UpdatedAt           datetime2        NOT NULL CONSTRAINT DF_Deals_UpdatedAt DEFAULT SYSUTCDATETIME(),
        LastActivityAt      datetime2        NOT NULL,
        FinalizedAt         datetime2        NULL,
        ClosedAt            datetime2        NULL,
        CONSTRAINT PK_Deals PRIMARY KEY (Id),
        CONSTRAINT UQ_Deals_DealNumber UNIQUE (DealNumber),
        CONSTRAINT FK_Deals_Products_ProductId FOREIGN KEY (ProductId) REFERENCES dbo.Products (Id),
        CONSTRAINT FK_Deals_Users_BuyerUserId FOREIGN KEY (BuyerUserId) REFERENCES dbo.Users (Id),
        CONSTRAINT FK_Deals_Users_SellerUserId FOREIGN KEY (SellerUserId) REFERENCES dbo.Users (Id),
        CONSTRAINT FK_Deals_States_DeliveryStateId FOREIGN KEY (DeliveryStateId) REFERENCES dbo.States (Id),
        CONSTRAINT FK_Deals_Cities_DeliveryCityId FOREIGN KEY (DeliveryCityId) REFERENCES dbo.Cities (Id),
        CONSTRAINT CK_Deals_Status CHECK (Status IN ('Open', 'Finalized', 'Declined', 'Cancelled', 'Expired')),
        CONSTRAINT CK_Deals_NotSelf CHECK (BuyerUserId <> SellerUserId),
        CONSTRAINT CK_Deals_Turn CHECK ((Status = 'Open' AND TurnUserId IS NOT NULL) OR (Status <> 'Open' AND TurnUserId IS NULL)),
        CONSTRAINT CK_Deals_Agreed CHECK (Status <> 'Finalized' OR (AgreedQuantity IS NOT NULL AND AgreedPrice IS NOT NULL AND AgreedQuality IS NOT NULL)),
        CONSTRAINT CK_Deals_CounterCount CHECK (CounterCount >= 0)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Deals_BuyerUserId_Status' AND object_id = OBJECT_ID(N'dbo.Deals'))
    CREATE INDEX IX_Deals_BuyerUserId_Status ON dbo.Deals (BuyerUserId, Status);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Deals_SellerUserId_Status' AND object_id = OBJECT_ID(N'dbo.Deals'))
    CREATE INDEX IX_Deals_SellerUserId_Status ON dbo.Deals (SellerUserId, Status);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Deals_ProductId_BuyerUserId_Status' AND object_id = OBJECT_ID(N'dbo.Deals'))
    CREATE INDEX IX_Deals_ProductId_BuyerUserId_Status ON dbo.Deals (ProductId, BuyerUserId, Status);
GO

-- At most one Open deal per buyer and product (closed deals don't block a new request).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Deals_ProductId_BuyerUserId_Open' AND object_id = OBJECT_ID(N'dbo.Deals'))
    CREATE UNIQUE INDEX UX_Deals_ProductId_BuyerUserId_Open ON dbo.Deals (ProductId, BuyerUserId) WHERE Status = 'Open';
GO

/* ===================== DealOffers ===================== */

IF OBJECT_ID(N'dbo.DealOffers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DealOffers (
        Id              uniqueidentifier NOT NULL,
        DealId          uniqueidentifier NOT NULL,
        OfferedByUserId uniqueidentifier NOT NULL,
        Sequence        int              NOT NULL,
        Quantity        decimal(12,2)    NOT NULL,
        -- NULL only on the buyer's first offer: "price open", the seller names one in the first counter.
        PricePerUnit    decimal(12,2)    NULL,
        Quality         nvarchar(200)    NOT NULL,
        Note            nvarchar(200)    NULL,
        IsBelowMoq      bit              NOT NULL,
        Status          varchar(20)      NOT NULL,
        ExpiresAt       datetime2        NOT NULL,
        CreatedAt       datetime2        NOT NULL CONSTRAINT DF_DealOffers_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_DealOffers PRIMARY KEY (Id),
        CONSTRAINT FK_DealOffers_Deals_DealId FOREIGN KEY (DealId) REFERENCES dbo.Deals (Id) ON DELETE CASCADE,
        CONSTRAINT FK_DealOffers_Users_OfferedByUserId FOREIGN KEY (OfferedByUserId) REFERENCES dbo.Users (Id),
        CONSTRAINT UQ_DealOffers_DealId_Sequence UNIQUE (DealId, Sequence),
        CONSTRAINT CK_DealOffers_Quantity CHECK (Quantity > 0),
        CONSTRAINT CK_DealOffers_Price CHECK ((PricePerUnit IS NULL AND Sequence = 1) OR PricePerUnit > 0),
        CONSTRAINT CK_DealOffers_Status CHECK (Status IN ('Pending', 'Accepted', 'Superseded', 'Declined', 'Expired', 'Withdrawn'))
    );
END;
GO

-- Serves the hourly expiry job (pending offers past ExpiresAt).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DealOffers_Status_ExpiresAt' AND object_id = OBJECT_ID(N'dbo.DealOffers'))
    CREATE INDEX IX_DealOffers_Status_ExpiresAt ON dbo.DealOffers (Status, ExpiresAt);
GO

/* ===================== Reports ===================== */

IF OBJECT_ID(N'dbo.Reports', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Reports (
        Id             uniqueidentifier NOT NULL,
        ReporterUserId uniqueidentifier NOT NULL,
        TargetType     varchar(20)      NOT NULL,
        TargetId       uniqueidentifier NOT NULL,
        Reason         varchar(30)      NOT NULL,
        Details        nvarchar(500)    NULL,
        Status         varchar(20)      NOT NULL,
        CreatedAt      datetime2        NOT NULL CONSTRAINT DF_Reports_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_Reports PRIMARY KEY (Id),
        CONSTRAINT FK_Reports_Users_ReporterUserId FOREIGN KEY (ReporterUserId) REFERENCES dbo.Users (Id),
        CONSTRAINT CK_Reports_TargetType CHECK (TargetType IN ('Product', 'Deal')),
        CONSTRAINT CK_Reports_Reason CHECK (Reason IN ('ContactDetails', 'Misleading', 'Spam', 'Inappropriate', 'Other')),
        CONSTRAINT CK_Reports_Status CHECK (Status IN ('Open', 'Reviewed', 'Dismissed'))
    );
END;
GO

-- One open report per user and target.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Reports_Reporter_Target_Open' AND object_id = OBJECT_ID(N'dbo.Reports'))
    CREATE UNIQUE INDEX UX_Reports_Reporter_Target_Open ON dbo.Reports (ReporterUserId, TargetType, TargetId) WHERE Status = 'Open';
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Reports_Status_CreatedAt' AND object_id = OBJECT_ID(N'dbo.Reports'))
    CREATE INDEX IX_Reports_Status_CreatedAt ON dbo.Reports (Status, CreatedAt);
GO

PRINT N'07_Deals.sql completed.';
GO
