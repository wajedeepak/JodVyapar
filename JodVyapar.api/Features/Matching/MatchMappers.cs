using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Reference;

namespace JodVyapar.Api.Features.Matching;

/// <summary>Converts products and the buyer's search into the engine's models, and results into DTOs.</summary>
public static class MatchMappers
{
    public static MatchCandidate ToCandidate(ProductRow p) => new()
    {
        ProductId = p.Id,
        CreatedAt = p.CreatedAt,
        DescriptionTerms = MatchTerms.FromText(p.Description),
        CategoryId = p.CategoryId,
        ParentCategoryId = p.ParentCategoryId,
        Terms = MatchTerms.FromListing(p.Title, KeywordNormalizer.FromStored(p.Keywords)),
        StateId = p.StateId,
        CityId = p.CityId,
        Price = new PriceRange(p.PriceMin, p.PriceMax ?? p.PriceMin),
        PriceUnit = new UnitScale(p.UnitId, p.UnitGroup, p.UnitFactor),
    };

    /// <summary>
    /// The typed search as a query. Inputs that weren't given stay null, so their rules are not applicable.
    /// <paramref name="category"/> is the resolved category filter (a subcategory with its parent, or a parent alone).
    /// </summary>
    public static MatchQuery ToQuery(SearchQuery search, IReadOnlyList<string> terms, (Guid? CategoryId, Guid ParentId)? category, UnitScale? priceUnit = null) => new()
    {
        CategoryId = category?.CategoryId,
        ParentCategoryId = category?.ParentId,
        Terms = terms.ToHashSet(StringComparer.Ordinal),
        StateId = search.StateId,
        CityId = search.CityId,
        Price = Budget(search.PriceMin, search.PriceMax),
        PriceUnit = priceUnit,
    };

    /// <summary>A buyer's budget: "up to max" starts at 0, "at least min" has no upper limit, neither is null.</summary>
    public static PriceRange? Budget(decimal? min, decimal? max) =>
        min is null && max is null ? null : new PriceRange(min ?? 0, max);

    public static MatchInfoDto ToDto(MatchResult result) =>
        new(result.Score, result.Label.ToString(), result.Reasons.Select(r => new MatchReasonDto(r.Text, r.IsPositive)).ToList());

    public static ProductCardDto ToCard(ProductRow p, SellerSummaryDto seller, MatchResult result) => new(
        p.Id,
        p.Title,
        p.ParentCategoryName,
        p.CategoryName,
        p.PriceMin,
        p.PriceMax,
        p.UnitSymbol,
        p.MinOrderQty,
        p.CityName,
        p.StateName,
        p.FirstImageId is { } imageId ? MediaUrls.ProductImage(imageId) : null,
        seller,
        ToDto(result),
        p.CreatedAt);

    /// <summary>The same card without the match (landing page, Home sections, public browse).</summary>
    public static PublicProductCardDto ToPublicCard(ProductRow p, SellerSummaryDto seller) => new(
        p.Id,
        p.Title,
        p.ParentCategoryName,
        p.CategoryName,
        p.PriceMin,
        p.PriceMax,
        p.UnitSymbol,
        p.MinOrderQty,
        p.CityName,
        p.StateName,
        p.FirstImageId is { } imageId ? MediaUrls.ProductImage(imageId) : null,
        seller,
        p.CreatedAt);
}
