/*
    JodVyapar - 06_RemoveRequirements.sql
    New business model: buyers search products and sellers list products. Buyers no longer post
    requirements and there are no public profiles, so this removes what those features left behind.

    - Run after 01 to 05 (see Database/README.md).
    - Removes:
        * the Requirements table with its indexes, constraints and rows (demo rows included);
        * ActivityEvents rows that only made sense for the old model: RequirementCreated,
          ProfileViewed, anything about a Requirement, seller-side searches and matches
          ("type":"requirements"), and matches shown for the buyer's own requirements
          ("source":"yourListings" | "listing" | "top").
    - A fresh database built from 01 to 05 never has Requirements; this script then only cleans events.
    - Idempotent: safe to re-run; once everything is gone it does nothing.
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO

/* ===================== Requirements ===================== */

-- Dropping the table also drops its indexes, defaults, checks and its own foreign keys. Nothing
-- else references Requirements, so no other object has to go first.
DROP TABLE IF EXISTS dbo.Requirements;
GO

/* ===================== ActivityEvents ===================== */

DELETE FROM dbo.ActivityEvents
WHERE EventType IN ('RequirementCreated', 'ProfileViewed')
   OR TargetType = 'Requirement'
   OR (EventType IN ('SearchPerformed', 'MatchesShown') AND Metadata LIKE N'%"type":"requirements"%')
   OR (EventType = 'MatchesShown' AND (Metadata LIKE N'%"source":"yourListings"%'
                                    OR Metadata LIKE N'%"source":"listing"%'
                                    OR Metadata LIKE N'%"source":"top"%'));
PRINT CONCAT(N'Removed ', @@ROWCOUNT, N' old activity events.');
GO

PRINT N'06_RemoveRequirements.sql completed.';
GO
