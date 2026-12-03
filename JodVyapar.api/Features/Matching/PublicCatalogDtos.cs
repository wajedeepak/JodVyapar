namespace JodVyapar.Api.Features.Matching;

/// <summary>Settings of the public catalogue ("PublicCatalog" in appsettings).</summary>
public sealed class PublicCatalogOptions
{
    public const string SectionName = "PublicCatalog";

    /// <summary>How long a visitor's (signed-out) response is cached in memory. 0 turns caching off. Signed-in responses are never cached.</summary>
    public int CacheSeconds { get; set; } = 300;

    /// <summary>The window for "popular" and "trending" (quote requests and searches in the last N days).</summary>
    public int ActivityDays { get; set; } = 30;

    public bool IsValid() => CacheSeconds is >= 0 and <= 3600 && ActivityDays is >= 1 and <= 366;
}

/// <summary>A top-level category (industry) with its count of public products. Zero counts are included; the landing page hides them.</summary>
public sealed record PublicCategoryDto(Guid Id, string Name, string Slug, int ProductCount);

/// <summary>A popular subcategory with its parent, for the "Popular categories" tiles. Only subcategories with public products.</summary>
public sealed record PopularCategoryDto(Guid Id, string Name, string Slug, Guid ParentId, string ParentName, string ParentSlug, int ProductCount);

/// <summary>
/// A product card for the landing page, Home and the public browse: exactly what a signed-in buyer sees on a result card
/// minus the personal match score. The seller is anonymous (<see cref="SellerSummaryDto"/>).
/// </summary>
public sealed record PublicProductCardDto(
    Guid Id,
    string Title,
    string ParentCategoryName,
    string CategoryName,
    decimal PriceMin,
    decimal? PriceMax,
    string UnitSymbol,
    decimal MinOrderQty,
    string CityName,
    string StateName,
    string? ImageUrl,
    SellerSummaryDto Seller,
    DateTime CreatedAt);

/// <summary>One page of the public browse. An empty search lists the newest products.</summary>
public sealed record PublicSearchResultDto(IReadOnlyList<PublicProductCardDto> Items, int Page, int PageSize, int TotalCount, int HiddenByUnitCount = 0);

/// <summary>Pure ordering rules of the public lists, kept apart so the fallbacks can be tested directly.</summary>
public static class PublicRanking
{
    /// <summary>
    /// Items with activity first (most hits first, ties in fallback order), then the fallback order fills the rest,
    /// without repeats, up to <paramref name="max"/>. Callers pass only eligible items in both lists.
    /// </summary>
    public static IReadOnlyList<Guid> WithFallback(IEnumerable<(Guid Id, int Hits)> activity, IReadOnlyList<Guid> fallback, int max)
    {
        var position = fallback.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        var active = activity
            .Where(a => a.Hits > 0)
            .GroupBy(a => a.Id)
            .Select(g => (Id: g.Key, Hits: g.Sum(a => a.Hits)))
            .OrderByDescending(a => a.Hits)
            .ThenBy(a => position.GetValueOrDefault(a.Id, int.MaxValue))
            .Select(a => a.Id)
            .ToList();
        return active.Concat(fallback).Distinct().Take(max).ToList();
    }
}
