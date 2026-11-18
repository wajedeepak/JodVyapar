/*
    JodVyapar - 05_SearchAndMatching.sql
    Search and matching: ActivityEvents.Metadata and indexes for candidate selection.

    - Run after 01, 02, 03 and 04 (see Database/README.md).
    - Idempotent: objects that already exist are skipped, so it is safe to re-run.
    - Must match the EF Core mapping (ActivityEventConfiguration, ProductConfiguration,
      RequirementConfiguration).
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

/* ===================== ActivityEvents.Metadata ===================== */

-- Short JSON with event details (e.g. {"type":"products","results":12}). Never contact details.
IF COL_LENGTH(N'dbo.ActivityEvents', N'Metadata') IS NULL
    ALTER TABLE dbo.ActivityEvents ADD Metadata nvarchar(500) NULL;
GO

/* ===================== Candidate selection ===================== */

-- Search loads the newest Active listings first (capped at Matching:MaxCandidates) before scoring.
-- Text search uses LIKE for the MVP; a full-text index on Title, Description and Keywords would
-- replace it later (see CandidateQueries.ApplyText in the API).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Products_Status_CreatedAt' AND object_id = OBJECT_ID(N'dbo.Products'))
    CREATE INDEX IX_Products_Status_CreatedAt ON dbo.Products (Status, CreatedAt);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Requirements_Status_CreatedAt' AND object_id = OBJECT_ID(N'dbo.Requirements'))
    CREATE INDEX IX_Requirements_Status_CreatedAt ON dbo.Requirements (Status, CreatedAt);
GO
