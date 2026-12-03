/*
    JodVyapar - 08_Admin.sql
    Admin panel and metrics: the admin audit log, user suspension, admin-hidden products, a close reason on
    deals, report resolution, unique category names among siblings, and the indexes the metrics need.

    - Run after 01 to 07 (see Database/README.md).
    - Idempotent: objects that already exist are skipped, so it is safe to re-run.
    - Must match the EF Core mapping (AdminAuditLogConfiguration, ApplicationUserConfiguration,
      ProductConfiguration, DealConfiguration, ReportConfiguration, CategoryConfiguration).
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

/* ===================== AdminAuditLog ===================== */

-- Every admin ACTION (never reads, except the CSV export, which exports identities). Rows never change.
IF OBJECT_ID(N'dbo.AdminAuditLog', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AdminAuditLog (
        Id          uniqueidentifier NOT NULL,
        AdminUserId uniqueidentifier NOT NULL,
        Action      varchar(50)      NOT NULL,
        TargetType  varchar(20)      NOT NULL,
        TargetId    uniqueidentifier NULL,
        Details     nvarchar(300)    NULL,
        CreatedAt   datetime2        NOT NULL CONSTRAINT DF_AdminAuditLog_CreatedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_AdminAuditLog PRIMARY KEY (Id),
        CONSTRAINT FK_AdminAuditLog_Users_AdminUserId FOREIGN KEY (AdminUserId) REFERENCES dbo.Users (Id)
    );
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AdminAuditLog_CreatedAt' AND object_id = OBJECT_ID(N'dbo.AdminAuditLog'))
    CREATE INDEX IX_AdminAuditLog_CreatedAt ON dbo.AdminAuditLog (CreatedAt);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AdminAuditLog_TargetType_TargetId' AND object_id = OBJECT_ID(N'dbo.AdminAuditLog'))
    CREATE INDEX IX_AdminAuditLog_TargetType_TargetId ON dbo.AdminAuditLog (TargetType, TargetId);
GO

/* ===================== Users: suspension ===================== */

IF COL_LENGTH(N'dbo.Users', N'IsSuspended') IS NULL
    ALTER TABLE dbo.Users ADD IsSuspended bit NOT NULL CONSTRAINT DF_Users_IsSuspended DEFAULT 0;
GO

IF COL_LENGTH(N'dbo.Users', N'SuspendedAt') IS NULL
    ALTER TABLE dbo.Users ADD SuspendedAt datetime2 NULL;
GO

IF COL_LENGTH(N'dbo.Users', N'SuspendedReason') IS NULL
    ALTER TABLE dbo.Users ADD SuspendedReason nvarchar(200) NULL;
GO

-- Registrations per period (overview, funnel, time series).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_CreatedAt' AND object_id = OBJECT_ID(N'dbo.Users'))
    CREATE INDEX IX_Users_CreatedAt ON dbo.Users (CreatedAt);
GO

/* ===================== Products: hidden by an admin ===================== */

-- Separate from the seller's own Status (Active/Paused), so pausing and re-activating can't undo a hide.
IF COL_LENGTH(N'dbo.Products', N'HiddenAt') IS NULL
    ALTER TABLE dbo.Products ADD HiddenAt datetime2 NULL;
GO

IF COL_LENGTH(N'dbo.Products', N'HiddenReason') IS NULL
    ALTER TABLE dbo.Products ADD HiddenReason nvarchar(200) NULL;
GO

IF COL_LENGTH(N'dbo.Products', N'HiddenByUserId') IS NULL
    ALTER TABLE dbo.Products ADD HiddenByUserId uniqueidentifier NULL
        CONSTRAINT FK_Products_Users_HiddenByUserId FOREIGN KEY REFERENCES dbo.Users (Id);
GO

/* ===================== Deals: close reason and metric indexes ===================== */

-- Set when JodVyapar closes a deal (e.g. a party was suspended).
IF COL_LENGTH(N'dbo.Deals', N'CloseReason') IS NULL
    ALTER TABLE dbo.Deals ADD CloseReason nvarchar(200) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Deals_CreatedAt' AND object_id = OBJECT_ID(N'dbo.Deals'))
    CREATE INDEX IX_Deals_CreatedAt ON dbo.Deals (CreatedAt);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Deals_FinalizedAt' AND object_id = OBJECT_ID(N'dbo.Deals'))
    CREATE INDEX IX_Deals_FinalizedAt ON dbo.Deals (FinalizedAt) WHERE FinalizedAt IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Deals_ClosedAt_Status' AND object_id = OBJECT_ID(N'dbo.Deals'))
    CREATE INDEX IX_Deals_ClosedAt_Status ON dbo.Deals (ClosedAt, Status) WHERE ClosedAt IS NOT NULL;
GO

-- Counter-offers per period and response times (LAG over a deal's offers).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DealOffers_CreatedAt' AND object_id = OBJECT_ID(N'dbo.DealOffers'))
    CREATE INDEX IX_DealOffers_CreatedAt ON dbo.DealOffers (CreatedAt) INCLUDE (Sequence, DealId);
GO

/* ===================== ActivityEvents: funnel ===================== */

-- IX_ActivityEvents_EventType_CreatedAt (03) serves the period counts; this one also covers "which users searched".
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ActivityEvents_EventType_ActorUserId' AND object_id = OBJECT_ID(N'dbo.ActivityEvents'))
    CREATE INDEX IX_ActivityEvents_EventType_ActorUserId ON dbo.ActivityEvents (EventType, ActorUserId) INCLUDE (CreatedAt);
GO

/* ===================== Reports: resolution ===================== */

IF COL_LENGTH(N'dbo.Reports', N'ResolvedAt') IS NULL
    ALTER TABLE dbo.Reports ADD ResolvedAt datetime2 NULL;
GO

IF COL_LENGTH(N'dbo.Reports', N'ResolvedByUserId') IS NULL
    ALTER TABLE dbo.Reports ADD ResolvedByUserId uniqueidentifier NULL
        CONSTRAINT FK_Reports_Users_ResolvedByUserId FOREIGN KEY REFERENCES dbo.Users (Id);
GO

IF COL_LENGTH(N'dbo.Reports', N'ResolutionNote') IS NULL
    ALTER TABLE dbo.Reports ADD ResolutionNote nvarchar(500) NULL;
GO

-- Statuses become Open, Dismissed, ActionTaken. "Reviewed" (07) is migrated to ActionTaken.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Reports_Status' AND definition LIKE N'%Reviewed%')
BEGIN
    ALTER TABLE dbo.Reports DROP CONSTRAINT CK_Reports_Status;
END;
GO

UPDATE dbo.Reports SET Status = 'ActionTaken' WHERE Status = 'Reviewed';
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Reports_Status')
    ALTER TABLE dbo.Reports ADD CONSTRAINT CK_Reports_Status CHECK (Status IN ('Open', 'Dismissed', 'ActionTaken'));
GO

/* ===================== Categories ===================== */

-- SortOrder and IsActive already exist (01). Names are unique among siblings (top level: ParentId NULL).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Categories_ParentId_Name' AND object_id = OBJECT_ID(N'dbo.Categories'))
    CREATE UNIQUE INDEX UX_Categories_ParentId_Name ON dbo.Categories (ParentId, Name);
GO

PRINT N'08_Admin.sql completed.';
GO
