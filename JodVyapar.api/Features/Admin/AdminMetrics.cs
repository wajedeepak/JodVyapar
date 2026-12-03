using FluentValidation;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Admin;

// ===================== DTOs =====================

/// <summary>Counts for one period. Registrations exclude admin-only accounts (no Buyer or Seller role).</summary>
public sealed record PeriodFiguresDto(
    int Registrations,
    int RegisteredBuyers,
    int RegisteredSellers,
    int RegisteredBoth,
    int Verified,
    int Searches,
    int QuoteRequests,
    int CounterOffers,
    int FinalizedDeals,
    int DeclinedDeals,
    int CancelledDeals,
    int ExpiredDeals,
    /// <summary>Finalized ÷ (finalized + declined + cancelled + expired), 0-1; null when no deal ended.</summary>
    double? FinalizationRate);

/// <summary>Right now, whatever the period.</summary>
public sealed record TotalsDto(
    int Users,
    int Buyers,
    int Sellers,
    int Both,
    int VerifiedUsers,
    int ActiveProducts,
    int OpenDeals,
    int OpenReports,
    /// <summary>Users whose verification documents wait for review.</summary>
    int PendingVerifications);

public sealed record OverviewDto(DateOnly From, DateOnly To, DateOnly PreviousFrom, DateOnly PreviousTo, PeriodFiguresDto Period, PeriodFiguresDto Previous, TotalsDto Totals);

/// <summary>One funnel step: distinct users of the period's registration cohort, and the share of the previous step (0-1).</summary>
public sealed record FunnelStepDto(string Key, string Label, int Count, double ConversionFromPrevious);

/// <summary>Step 3 ("Activated") split by what the user did.</summary>
public sealed record FunnelActivationDto(int SellersListed, int BuyersSearched);

public sealed record FunnelDto(DateOnly From, DateOnly To, IReadOnlyList<FunnelStepDto> Steps, FunnelActivationDto Activation);

public sealed record DealMetricsDto(
    DateOnly From,
    DateOnly To,
    int FinalizedDeals,
    decimal TotalAgreedValue,
    double? AverageRounds,
    double? AverageHoursToFinalize,
    double? MedianHoursToFinalize,
    int ClosedWithoutDeal,
    double? FinalizationRate,
    double? MedianResponseHours,
    int Responses,
    /// <summary>Of the deals finalized in the period (outcomes reported up to now): marked Completed.</summary>
    int CompletedDeals,
    int FellThroughDeals,
    /// <summary>Finalized in the period, no outcome reported yet.</summary>
    int OutcomeNotReported,
    /// <summary>Completed ÷ (completed + fell through), 0-1; null when no outcome was reported.</summary>
    double? CompletionRate);

public sealed record TopItemDto(Guid? Id, string Label, int Count, string? Detail = null);

public sealed record TopListsDto(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<TopItemDto> SearchedCategories,
    IReadOnlyList<TopItemDto> QuotedCategories,
    IReadOnlyList<TopItemDto> SearchCities,
    IReadOnlyList<TopItemDto> SearchStates,
    IReadOnlyList<TopItemDto> DealCities,
    IReadOnlyList<TopItemDto> DealStates,
    IReadOnlyList<TopItemDto> Products);

public sealed record TimePointDto(DateOnly Start, int Count);

public sealed record TimeSeriesDto(string Metric, string Interval, DateOnly From, DateOnly To, IReadOnlyList<TimePointDto> Points);

public static class TimeSeriesMetrics
{
    public const string Registrations = "registrations";
    public const string Searches = "searches";
    public const string QuoteRequests = "quoteRequests";
    public const string FinalizedDeals = "finalizedDeals";

    public static readonly IReadOnlyList<string> All = [Registrations, Searches, QuoteRequests, FinalizedDeals];
}

public sealed class TimeSeriesQuery : AdminPeriodQuery
{
    public string Metric { get; init; } = "";

    /// <summary>"day" (default) or "week" (weeks start on Monday).</summary>
    public string Interval { get; init; } = "day";
}

public sealed class TimeSeriesQueryValidator : AbstractValidator<TimeSeriesQuery>
{
    public TimeSeriesQueryValidator()
    {
        AdminPeriodRules.Add(this);
        RuleFor(q => q.Metric).Must(m => TimeSeriesMetrics.All.Contains(m))
            .WithMessage("Metric must be registrations, searches, quoteRequests or finalizedDeals.");
        RuleFor(q => q.Interval).Must(i => i is "day" or "week").WithMessage("Interval must be day or week.");
    }
}

// ===================== Service =====================

/// <summary>
/// Admin metrics. Everything is aggregated in SQL (constant, parameterised queries); only empty time-series
/// buckets are filled in here. Queries are materialised with ToListAsync, never composed with LINQ: EF would wrap
/// them in a subquery, and SQL Server doesn't allow WITH inside one. Periods are whole IST days (see <see cref="AdminPeriod"/>). Definitions are in
/// CLAUDE.md, "Admin metrics".
/// </summary>
public sealed class AdminMetricsService(AppDbContext db)
{
    // Users holding Buyer / Seller (role rows). Admin-only accounts are left out of registrations.
    private const string RoleFlags = """
        CASE WHEN EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles ro ON ro.Id = ur.RoleId WHERE ur.UserId = u.Id AND ro.NormalizedName = 'BUYER') THEN 1 ELSE 0 END AS IsBuyer,
        CASE WHEN EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles ro ON ro.Id = ur.RoleId WHERE ur.UserId = u.Id AND ro.NormalizedName = 'SELLER') THEN 1 ELSE 0 END AS IsSeller
        """;

    // ---------- Overview ----------

    public async Task<OverviewDto> OverviewAsync(AdminPeriod period, CancellationToken cancellationToken)
    {
        var previous = period.Previous;
        return new OverviewDto(
            period.From,
            period.To,
            previous.From,
            previous.To,
            await FiguresAsync(period, cancellationToken),
            await FiguresAsync(previous, cancellationToken),
            await TotalsAsync(cancellationToken));
    }

    private async Task<PeriodFiguresDto> FiguresAsync(AdminPeriod period, CancellationToken cancellationToken)
    {
        var sql = $"""
            WITH r AS (
                SELECT u.Id, u.EmailConfirmed, {RoleFlags}
                FROM dbo.Users u
                WHERE u.CreatedAt >= @s AND u.CreatedAt < @e)
            SELECT
                (SELECT COUNT(*) FROM r WHERE IsBuyer = 1 OR IsSeller = 1) AS Registrations,
                (SELECT COUNT(*) FROM r WHERE IsBuyer = 1 AND IsSeller = 0) AS RegisteredBuyers,
                (SELECT COUNT(*) FROM r WHERE IsBuyer = 0 AND IsSeller = 1) AS RegisteredSellers,
                (SELECT COUNT(*) FROM r WHERE IsBuyer = 1 AND IsSeller = 1) AS RegisteredBoth,
                (SELECT COUNT(*) FROM r WHERE (IsBuyer = 1 OR IsSeller = 1) AND EmailConfirmed = 1) AS Verified,
                (SELECT COUNT(*) FROM dbo.ActivityEvents a WHERE a.EventType = 'SearchPerformed' AND a.CreatedAt >= @s AND a.CreatedAt < @e) AS Searches,
                (SELECT COUNT(*) FROM dbo.Deals d WHERE d.CreatedAt >= @s AND d.CreatedAt < @e) AS QuoteRequests,
                (SELECT COUNT(*) FROM dbo.DealOffers o WHERE o.Sequence > 1 AND o.CreatedAt >= @s AND o.CreatedAt < @e) AS CounterOffers,
                (SELECT COUNT(*) FROM dbo.Deals d WHERE d.FinalizedAt >= @s AND d.FinalizedAt < @e) AS FinalizedDeals,
                (SELECT COUNT(*) FROM dbo.Deals d WHERE d.Status = 'Declined' AND d.ClosedAt >= @s AND d.ClosedAt < @e) AS DeclinedDeals,
                (SELECT COUNT(*) FROM dbo.Deals d WHERE d.Status = 'Cancelled' AND d.ClosedAt >= @s AND d.ClosedAt < @e) AS CancelledDeals,
                (SELECT COUNT(*) FROM dbo.Deals d WHERE d.Status = 'Expired' AND d.ClosedAt >= @s AND d.ClosedAt < @e) AS ExpiredDeals
            """;
        var row = (await db.Database.SqlQueryRaw<FiguresRow>(sql, Params(period)).ToListAsync(cancellationToken)).Single();
        var ended = row.FinalizedDeals + row.DeclinedDeals + row.CancelledDeals + row.ExpiredDeals;
        return new PeriodFiguresDto(
            row.Registrations, row.RegisteredBuyers, row.RegisteredSellers, row.RegisteredBoth, row.Verified, row.Searches,
            row.QuoteRequests, row.CounterOffers, row.FinalizedDeals, row.DeclinedDeals, row.CancelledDeals, row.ExpiredDeals,
            ended == 0 ? null : (double)row.FinalizedDeals / ended);
    }

    private async Task<TotalsDto> TotalsAsync(CancellationToken cancellationToken)
    {
        var sql = $"""
            WITH r AS (
                SELECT u.Id, u.EmailConfirmed, {RoleFlags}
                FROM dbo.Users u
                WHERE u.IsDeleted = 0)
            SELECT
                (SELECT COUNT(*) FROM r WHERE IsBuyer = 1 OR IsSeller = 1) AS Users,
                (SELECT COUNT(*) FROM r WHERE IsBuyer = 1 AND IsSeller = 0) AS Buyers,
                (SELECT COUNT(*) FROM r WHERE IsBuyer = 0 AND IsSeller = 1) AS Sellers,
                (SELECT COUNT(*) FROM r WHERE IsBuyer = 1 AND IsSeller = 1) AS Both,
                (SELECT COUNT(*) FROM r WHERE (IsBuyer = 1 OR IsSeller = 1) AND EmailConfirmed = 1) AS VerifiedUsers,
                (SELECT COUNT(*) FROM dbo.Products p WHERE p.Status = 'Active' AND p.IsDeleted = 0 AND p.HiddenAt IS NULL) AS ActiveProducts,
                (SELECT COUNT(*) FROM dbo.Deals d WHERE d.Status = 'Open') AS OpenDeals,
                (SELECT COUNT(*) FROM dbo.Reports rp WHERE rp.Status = 'Open') AS OpenReports,
                (SELECT COUNT(*) FROM dbo.CompanyProfiles cp WHERE cp.DocumentVerificationStatus = 'Pending' AND cp.IsDeleted = 0) AS PendingVerifications
            """;
        var row = (await db.Database.SqlQueryRaw<TotalsRow>(sql).ToListAsync(cancellationToken)).Single();
        return new TotalsDto(row.Users, row.Buyers, row.Sellers, row.Both, row.VerifiedUsers, row.ActiveProducts, row.OpenDeals, row.OpenReports, row.PendingVerifications);
    }

    // ---------- Funnel ----------

    /// <summary>
    /// The cohort registered in the period, as distinct users, each step requiring the one before:
    /// Registered -> Verified -> Activated (seller listed a product / buyer searched) -> In a quote request ->
    /// In a countered deal -> In a finalized deal. Activity is counted up to now, not just within the period.
    /// </summary>
    public async Task<FunnelDto> FunnelAsync(AdminPeriod period, CancellationToken cancellationToken)
    {
        var sql = $"""
            WITH c AS (
                SELECT u.Id, u.EmailConfirmed, {RoleFlags}
                FROM dbo.Users u
                WHERE u.CreatedAt >= @s AND u.CreatedAt < @e),
            f AS (
                SELECT
                    CAST(c.EmailConfirmed AS int) AS Verified,
                    CASE WHEN c.IsSeller = 1 AND EXISTS (SELECT 1 FROM dbo.Products p WHERE p.SellerUserId = c.Id) THEN 1 ELSE 0 END AS Listed,
                    CASE WHEN c.IsBuyer = 1 AND EXISTS (SELECT 1 FROM dbo.ActivityEvents a WHERE a.EventType = 'SearchPerformed' AND a.ActorUserId = c.Id) THEN 1 ELSE 0 END AS Searched,
                    CASE WHEN EXISTS (SELECT 1 FROM dbo.Deals d WHERE d.BuyerUserId = c.Id OR d.SellerUserId = c.Id) THEN 1 ELSE 0 END AS Quoted,
                    CASE WHEN EXISTS (SELECT 1 FROM dbo.Deals d WHERE (d.BuyerUserId = c.Id OR d.SellerUserId = c.Id) AND d.CounterCount > 0) THEN 1 ELSE 0 END AS Countered,
                    CASE WHEN EXISTS (SELECT 1 FROM dbo.Deals d WHERE (d.BuyerUserId = c.Id OR d.SellerUserId = c.Id) AND d.Status = 'Finalized') THEN 1 ELSE 0 END AS Finalized
                FROM c
                WHERE c.IsBuyer = 1 OR c.IsSeller = 1),
            s AS (
                SELECT
                    Verified,
                    Listed,
                    Searched,
                    CASE WHEN Verified = 1 AND (Listed = 1 OR Searched = 1) THEN 1 ELSE 0 END AS Activated,
                    CASE WHEN Verified = 1 AND (Listed = 1 OR Searched = 1) AND Quoted = 1 THEN 1 ELSE 0 END AS Quoted,
                    CASE WHEN Verified = 1 AND (Listed = 1 OR Searched = 1) AND Quoted = 1 AND Countered = 1 THEN 1 ELSE 0 END AS Countered,
                    CASE WHEN Verified = 1 AND (Listed = 1 OR Searched = 1) AND Quoted = 1 AND Countered = 1 AND Finalized = 1 THEN 1 ELSE 0 END AS Finalized
                FROM f)
            SELECT
                COUNT(*) AS Registered,
                ISNULL(SUM(Verified), 0) AS Verified,
                ISNULL(SUM(CASE WHEN Verified = 1 THEN Listed ELSE 0 END), 0) AS Listed,
                ISNULL(SUM(CASE WHEN Verified = 1 THEN Searched ELSE 0 END), 0) AS Searched,
                ISNULL(SUM(Activated), 0) AS Activated,
                ISNULL(SUM(Quoted), 0) AS Quoted,
                ISNULL(SUM(Countered), 0) AS Countered,
                ISNULL(SUM(Finalized), 0) AS Finalized
            FROM s
            """;
        var row = (await db.Database.SqlQueryRaw<FunnelRow>(sql, Params(period)).ToListAsync(cancellationToken)).Single();

        var counts = new (string Key, string Label, int Count)[]
        {
            ("registered", "Registered", row.Registered),
            ("verified", "Verified email", row.Verified),
            ("activated", "Listed a product / searched", row.Activated),
            ("quoted", "In a quote request", row.Quoted),
            ("countered", "In a countered deal", row.Countered),
            ("finalized", "In a finalized deal", row.Finalized),
        };
        var steps = counts.Select((step, i) => new FunnelStepDto(
            step.Key, step.Label, step.Count, i == 0 ? 1 : Rate(step.Count, counts[i - 1].Count))).ToList();
        return new FunnelDto(period.From, period.To, steps, new FunnelActivationDto(row.Listed, row.Searched));
    }

    // ---------- Deal metrics ----------

    public async Task<DealMetricsDto> DealMetricsAsync(AdminPeriod period, CancellationToken cancellationToken)
    {
        const string finalizedSql = """
            SELECT
                COUNT(*) AS Finalized,
                ISNULL(SUM(CASE WHEN d.Outcome = 'Completed' THEN 1 ELSE 0 END), 0) AS Completed,
                ISNULL(SUM(CASE WHEN d.Outcome = 'FellThrough' THEN 1 ELSE 0 END), 0) AS FellThrough,
                ISNULL(SUM(d.AgreedQuantity * d.AgreedPrice), 0) AS TotalValue,
                AVG(CAST(oc.Offers AS float)) AS AverageRounds,
                AVG(CAST(DATEDIFF(second, d.CreatedAt, d.FinalizedAt) AS float) / 3600.0) AS AverageHours,
                (SELECT COUNT(*) FROM dbo.Deals x WHERE x.Status IN ('Declined', 'Cancelled', 'Expired') AND x.ClosedAt >= @s AND x.ClosedAt < @e) AS ClosedWithoutDeal
            FROM dbo.Deals d
            CROSS APPLY (SELECT COUNT(*) AS Offers FROM dbo.DealOffers o WHERE o.DealId = d.Id) oc
            WHERE d.FinalizedAt >= @s AND d.FinalizedAt < @e
            """;
        const string medianFinalizeSql = """
            SELECT TOP (1) PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY CAST(DATEDIFF(second, d.CreatedAt, d.FinalizedAt) AS float) / 3600.0) OVER () AS Value
            FROM dbo.Deals d
            WHERE d.FinalizedAt >= @s AND d.FinalizedAt < @e
            """;

        // A response is a reply that ends an offer: a counter-offer (time since the previous offer), an accept
        // or a decline (time since the offer answered). Expiry and cancellation are not responses.
        const string responsesSql = """
            WITH o AS (
                SELECT o.DealId, o.Sequence, o.CreatedAt,
                       LAG(o.CreatedAt) OVER (PARTITION BY o.DealId ORDER BY o.Sequence) AS PreviousAt
                FROM dbo.DealOffers o
                WHERE o.DealId IN (SELECT x.DealId FROM dbo.DealOffers x WHERE x.Sequence > 1 AND x.CreatedAt >= @s AND x.CreatedAt < @e)),
            replies AS (
                SELECT CAST(DATEDIFF(second, o.PreviousAt, o.CreatedAt) AS float) / 3600.0 AS Hours
                FROM o
                WHERE o.Sequence > 1 AND o.CreatedAt >= @s AND o.CreatedAt < @e
                UNION ALL
                SELECT CAST(DATEDIFF(second, a.CreatedAt, d.FinalizedAt) AS float) / 3600.0
                FROM dbo.Deals d JOIN dbo.DealOffers a ON a.DealId = d.Id AND a.Status = 'Accepted'
                WHERE d.FinalizedAt >= @s AND d.FinalizedAt < @e
                UNION ALL
                SELECT CAST(DATEDIFF(second, x.CreatedAt, d.ClosedAt) AS float) / 3600.0
                FROM dbo.Deals d JOIN dbo.DealOffers x ON x.DealId = d.Id AND x.Status = 'Declined'
                WHERE d.Status = 'Declined' AND d.ClosedAt >= @s AND d.ClosedAt < @e)
            SELECT CAST((SELECT COUNT(*) FROM replies) AS float) AS Count,
                   (SELECT TOP (1) PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY Hours) OVER () FROM replies) AS Value
            """;

        var finalized = (await db.Database.SqlQueryRaw<DealRow>(finalizedSql, Params(period)).ToListAsync(cancellationToken)).Single();
        var medianFinalize = (await db.Database.SqlQueryRaw<ValueRow>(medianFinalizeSql, Params(period)).ToListAsync(cancellationToken)).FirstOrDefault()?.Value;
        var responses = (await db.Database.SqlQueryRaw<CountValueRow>(responsesSql, Params(period)).ToListAsync(cancellationToken)).Single();
        var ended = finalized.Finalized + finalized.ClosedWithoutDeal;

        return new DealMetricsDto(
            period.From,
            period.To,
            finalized.Finalized,
            finalized.TotalValue,
            Round(finalized.AverageRounds),
            Round(finalized.AverageHours),
            Round(medianFinalize),
            finalized.ClosedWithoutDeal,
            ended == 0 ? null : (double)finalized.Finalized / ended,
            Round(responses.Value),
            (int)responses.Count,
            finalized.Completed,
            finalized.FellThrough,
            finalized.Finalized - finalized.Completed - finalized.FellThrough,
            finalized.Completed + finalized.FellThrough == 0 ? null : (double)finalized.Completed / (finalized.Completed + finalized.FellThrough));
    }

    // ---------- Top lists ----------

    public async Task<TopListsDto> TopAsync(AdminPeriod period, CancellationToken cancellationToken)
    {
        const string searchedCategories = """
            SELECT TOP (10) c.Id AS Id,
                   CASE WHEN p.Name IS NULL THEN c.Name ELSE p.Name + N' › ' + c.Name END AS Label,
                   COUNT(*) AS Count, CAST(NULL AS nvarchar(200)) AS Detail
            FROM dbo.ActivityEvents a
            JOIN dbo.Categories c ON c.Id = TRY_CAST(JSON_VALUE(a.Metadata, '$.categoryId') AS uniqueidentifier)
            LEFT JOIN dbo.Categories p ON p.Id = c.ParentId
            WHERE a.EventType = 'SearchPerformed' AND a.CreatedAt >= @s AND a.CreatedAt < @e AND ISJSON(a.Metadata) = 1
            GROUP BY c.Id, c.Name, p.Name
            ORDER BY COUNT(*) DESC, Label
            """;
        const string quotedCategories = """
            SELECT TOP (10) pc.Id AS Id, pc.Name AS Label, COUNT(*) AS Count, CAST(NULL AS nvarchar(200)) AS Detail
            FROM dbo.Deals d
            JOIN dbo.Categories c ON c.Id = d.ProductCategoryId
            JOIN dbo.Categories pc ON pc.Id = ISNULL(c.ParentId, c.Id)
            WHERE d.CreatedAt >= @s AND d.CreatedAt < @e
            GROUP BY pc.Id, pc.Name
            ORDER BY COUNT(*) DESC, pc.Name
            """;
        const string searchCities = """
            SELECT TOP (10) ci.Id AS Id, ci.Name + N', ' + st.Name AS Label, COUNT(*) AS Count, CAST(NULL AS nvarchar(200)) AS Detail
            FROM dbo.ActivityEvents a
            JOIN dbo.CompanyProfiles cp ON cp.UserId = a.ActorUserId
            JOIN dbo.Cities ci ON ci.Id = cp.CityId
            JOIN dbo.States st ON st.Id = ci.StateId
            WHERE a.EventType = 'SearchPerformed' AND a.CreatedAt >= @s AND a.CreatedAt < @e
            GROUP BY ci.Id, ci.Name, st.Name
            ORDER BY COUNT(*) DESC, Label
            """;
        const string searchStates = """
            SELECT TOP (10) st.Id AS Id, st.Name AS Label, COUNT(*) AS Count, CAST(NULL AS nvarchar(200)) AS Detail
            FROM dbo.ActivityEvents a
            JOIN dbo.CompanyProfiles cp ON cp.UserId = a.ActorUserId
            JOIN dbo.States st ON st.Id = cp.StateId
            WHERE a.EventType = 'SearchPerformed' AND a.CreatedAt >= @s AND a.CreatedAt < @e
            GROUP BY st.Id, st.Name
            ORDER BY COUNT(*) DESC, st.Name
            """;
        const string dealCities = """
            SELECT TOP (10) ci.Id AS Id, ci.Name + N', ' + st.Name AS Label, COUNT(*) AS Count, CAST(NULL AS nvarchar(200)) AS Detail
            FROM dbo.Deals d
            JOIN dbo.Cities ci ON ci.Id = d.DeliveryCityId
            JOIN dbo.States st ON st.Id = ci.StateId
            WHERE d.FinalizedAt >= @s AND d.FinalizedAt < @e
            GROUP BY ci.Id, ci.Name, st.Name
            ORDER BY COUNT(*) DESC, Label
            """;
        const string dealStates = """
            SELECT TOP (10) st.Id AS Id, st.Name AS Label, COUNT(*) AS Count, CAST(NULL AS nvarchar(200)) AS Detail
            FROM dbo.Deals d
            JOIN dbo.States st ON st.Id = d.DeliveryStateId
            WHERE d.FinalizedAt >= @s AND d.FinalizedAt < @e
            GROUP BY st.Id, st.Name
            ORDER BY COUNT(*) DESC, st.Name
            """;
        const string products = """
            SELECT TOP (10) p.Id AS Id, p.Title AS Label, COUNT(*) AS Count, cp.CompanyName AS Detail
            FROM dbo.Deals d
            JOIN dbo.Products p ON p.Id = d.ProductId
            LEFT JOIN dbo.CompanyProfiles cp ON cp.UserId = p.SellerUserId
            WHERE d.CreatedAt >= @s AND d.CreatedAt < @e
            GROUP BY p.Id, p.Title, cp.CompanyName
            ORDER BY COUNT(*) DESC, p.Title
            """;

        return new TopListsDto(
            period.From,
            period.To,
            await ListAsync(searchedCategories, period, cancellationToken),
            await ListAsync(quotedCategories, period, cancellationToken),
            await ListAsync(searchCities, period, cancellationToken),
            await ListAsync(searchStates, period, cancellationToken),
            await ListAsync(dealCities, period, cancellationToken),
            await ListAsync(dealStates, period, cancellationToken),
            await ListAsync(products, period, cancellationToken));
    }

    private async Task<IReadOnlyList<TopItemDto>> ListAsync(string sql, AdminPeriod period, CancellationToken cancellationToken) =>
        (await db.Database.SqlQueryRaw<TopRow>(sql, Params(period)).ToListAsync(cancellationToken))
        .Select(r => new TopItemDto(r.Id, r.Label, r.Count, r.Detail))
        .ToList();

    // ---------- Time series ----------

    /// <summary>Counts per IST day, or per week starting Monday; every bucket in the period is present (0 when empty).</summary>
    public async Task<TimeSeriesDto> TimeSeriesAsync(string metric, string interval, AdminPeriod period, CancellationToken cancellationToken)
    {
        var (table, column, where) = metric switch
        {
            TimeSeriesMetrics.Registrations => ("dbo.Users u", "u.CreatedAt",
                "EXISTS (SELECT 1 FROM dbo.UserRoles ur JOIN dbo.Roles ro ON ro.Id = ur.RoleId WHERE ur.UserId = u.Id AND ro.NormalizedName IN ('BUYER', 'SELLER'))"),
            TimeSeriesMetrics.Searches => ("dbo.ActivityEvents a", "a.CreatedAt", "a.EventType = 'SearchPerformed'"),
            TimeSeriesMetrics.QuoteRequests => ("dbo.Deals d", "d.CreatedAt", "1 = 1"),
            TimeSeriesMetrics.FinalizedDeals => ("dbo.Deals d", "d.FinalizedAt", "d.FinalizedAt IS NOT NULL"),
            _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, "Unknown metric."),
        };

        // Only constants are spliced in (from the switch above); the period is passed as parameters.
        var local = $"CAST(DATEADD(minute, {AdminPeriod.IndiaOffsetMinutes}, {column}) AS date)";
        var bucket = interval == "week" ? $"DATEADD(day, -(DATEDIFF(day, '19000101', {local}) % 7), {local})" : local;
        var sql = $"""
            SELECT {bucket} AS Bucket, COUNT(*) AS Count
            FROM {table}
            WHERE {where} AND {column} >= @s AND {column} < @e
            GROUP BY {bucket}
            """;
        var rows = await db.Database.SqlQueryRaw<BucketRow>(sql, Params(period)).ToListAsync(cancellationToken);
        var counts = rows.ToDictionary(r => DateOnly.FromDateTime(r.Bucket), r => r.Count);

        var step = interval == "week" ? 7 : 1;
        var first = interval == "week" ? WeekStart(period.From) : period.From;
        var points = new List<TimePointDto>();
        for (var day = first; day <= period.To; day = day.AddDays(step))
        {
            points.Add(new TimePointDto(day, counts.GetValueOrDefault(day)));
        }

        return new TimeSeriesDto(metric, interval, period.From, period.To, points);
    }

    /// <summary>The Monday on or before <paramref name="day"/> (same rule as the SQL above: 1900-01-01 was a Monday).</summary>
    public static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    // ---------- Helpers ----------

    private static object[] Params(AdminPeriod period) =>
    [
        new SqlParameter("@s", System.Data.SqlDbType.DateTime2) { Value = period.Start },
        new SqlParameter("@e", System.Data.SqlDbType.DateTime2) { Value = period.End },
    ];

    public static double Rate(int count, int of) => of == 0 ? 0 : Math.Round((double)count / of, 4);

    private static double? Round(double? value) => value is { } v ? Math.Round(v, 2) : null;

    internal sealed class FiguresRow
    {
        public int Registrations { get; set; }
        public int RegisteredBuyers { get; set; }
        public int RegisteredSellers { get; set; }
        public int RegisteredBoth { get; set; }
        public int Verified { get; set; }
        public int Searches { get; set; }
        public int QuoteRequests { get; set; }
        public int CounterOffers { get; set; }
        public int FinalizedDeals { get; set; }
        public int DeclinedDeals { get; set; }
        public int CancelledDeals { get; set; }
        public int ExpiredDeals { get; set; }
    }

    internal sealed class TotalsRow
    {
        public int Users { get; set; }
        public int Buyers { get; set; }
        public int Sellers { get; set; }
        public int Both { get; set; }
        public int VerifiedUsers { get; set; }
        public int ActiveProducts { get; set; }
        public int OpenDeals { get; set; }
        public int OpenReports { get; set; }
        public int PendingVerifications { get; set; }
    }

    internal sealed class FunnelRow
    {
        public int Registered { get; set; }
        public int Verified { get; set; }
        public int Listed { get; set; }
        public int Searched { get; set; }
        public int Activated { get; set; }
        public int Quoted { get; set; }
        public int Countered { get; set; }
        public int Finalized { get; set; }
    }

    internal sealed class DealRow
    {
        public int Finalized { get; set; }
        public int Completed { get; set; }
        public int FellThrough { get; set; }

        // SUM(decimal(12,2) * decimal(12,2)) comes back from SQL Server as decimal(38,4).
        [Precision(38, 4)]
        public decimal TotalValue { get; set; }
        public double? AverageRounds { get; set; }
        public double? AverageHours { get; set; }
        public int ClosedWithoutDeal { get; set; }
    }

    internal sealed class ValueRow
    {
        public double? Value { get; set; }
    }

    internal sealed class CountValueRow
    {
        public double Count { get; set; }
        public double? Value { get; set; }
    }

    internal sealed class TopRow
    {
        public Guid? Id { get; set; }
        public string Label { get; set; } = "";
        public int Count { get; set; }
        public string? Detail { get; set; }
    }

    internal sealed class BucketRow
    {
        public DateTime Bucket { get; set; }
        public int Count { get; set; }
    }
}
