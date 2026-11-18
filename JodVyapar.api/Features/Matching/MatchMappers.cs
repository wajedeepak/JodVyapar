using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching;

/// <summary>Converts products, requirements and search input into the engine's neutral models, and results into DTOs.</summary>
public static class MatchMappers
{
    // ---------- Stored listings ----------

    public static MatchCandidate ToCandidate(ProductRow p) => new()
    {
        ListingType = ListingType.Product,
        ListingId = p.Id,
        CreatedAt = p.CreatedAt,
        DescriptionTerms = MatchTerms.FromText(p.Description),
        CategoryId = p.CategoryId,
        ParentCategoryId = p.ParentCategoryId,
        Terms = MatchTerms.FromListing(p.Title, KeywordNormalizer.FromStored(p.Keywords)),
        StateId = p.StateId,
        CityId = p.CityId,
        Price = SellerPrice(p.PriceMin, p.PriceMax),
        Quantity = p.MinOrderQty,
        UnitId = p.UnitId,
    };

    public static MatchCandidate ToCandidate(RequirementRow r) => new()
    {
        ListingType = ListingType.Requirement,
        ListingId = r.Id,
        CreatedAt = r.CreatedAt,
        DescriptionTerms = MatchTerms.FromText(r.Description),
        CategoryId = r.CategoryId,
        ParentCategoryId = r.ParentCategoryId,
        Terms = MatchTerms.FromListing(r.Title, KeywordNormalizer.FromStored(r.Keywords)),
        StateId = r.StateId,
        CityId = r.CityId,
        Price = Budget(r.BudgetMin, r.BudgetMax),
        Quantity = r.Quantity,
        UnitId = r.UnitId,
    };

    /// <summary>A seller's product looking for requirements.</summary>
    public static MatchQuery ToQuery(ProductRow p) => new()
    {
        Side = MatchSide.Seller,
        CategoryId = p.CategoryId,
        ParentCategoryId = p.ParentCategoryId,
        Terms = MatchTerms.FromListing(p.Title, KeywordNormalizer.FromStored(p.Keywords)),
        StateId = p.StateId,
        CityId = p.CityId,
        Price = SellerPrice(p.PriceMin, p.PriceMax),
        Quantity = p.MinOrderQty,
        UnitId = p.UnitId,
    };

    /// <summary>A buyer's requirement looking for products.</summary>
    public static MatchQuery ToQuery(RequirementRow r) => new()
    {
        Side = MatchSide.Buyer,
        CategoryId = r.CategoryId,
        ParentCategoryId = r.ParentCategoryId,
        Terms = MatchTerms.FromListing(r.Title, KeywordNormalizer.FromStored(r.Keywords)),
        StateId = r.StateId,
        CityId = r.CityId,
        Price = Budget(r.BudgetMin, r.BudgetMax),
        Quantity = r.Quantity,
        UnitId = r.UnitId,
    };

    // ---------- Free search ----------

    /// <summary>
    /// The typed search as a query. Inputs that weren't given stay null, so their rules are not applicable.
    /// <paramref name="category"/> is the resolved category filter (a subcategory with its parent, or a parent alone).
    /// </summary>
    public static MatchQuery ToQuery(SearchQuery search, MatchSide side, IReadOnlyList<string> terms, (Guid? CategoryId, Guid ParentId)? category) => new()
    {
        Side = side,
        IsFreeSearch = true,
        CategoryId = category?.CategoryId,
        ParentCategoryId = category?.ParentId,
        Terms = terms.ToHashSet(StringComparer.Ordinal),
        StateId = search.StateId,
        CityId = search.CityId,
        Price = side == MatchSide.Buyer
            ? Budget(search.PriceMin, search.PriceMax)
            : search.PriceMin is null && search.PriceMax is null ? null : SellerPrice(search.PriceMin ?? search.PriceMax!.Value, search.PriceMax),
    };

    /// <summary>A seller's price: a single figure when there is no maximum.</summary>
    public static PriceRange SellerPrice(decimal min, decimal? max) => new(min, max ?? min);

    /// <summary>A buyer's budget: "up to max" starts at 0, "at least min" has no upper limit, neither is null.</summary>
    public static PriceRange? Budget(decimal? min, decimal? max) =>
        min is null && max is null ? null : new PriceRange(min ?? 0, max);

    // ---------- DTOs ----------

    public static MatchInfoDto ToDto(MatchResult result) =>
        new(result.Score, result.Label.ToString(), result.Reasons.Select(r => new MatchReasonDto(r.Text, r.IsPositive)).ToList());

    public static ProductCardDto ToCard(ProductRow p, OwnerSummaryDto seller, MatchResult result, ListingRefDto? matchedFor) => new(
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
        matchedFor,
        p.CreatedAt);

    public static RequirementCardDto ToCard(RequirementRow r, OwnerSummaryDto buyer, MatchResult result, ListingRefDto? matchedFor) => new(
        r.Id,
        r.Title,
        r.ParentCategoryName,
        r.CategoryName,
        r.BudgetMin,
        r.BudgetMax,
        r.Quantity,
        r.UnitSymbol,
        r.NeededBy,
        r.CityName,
        r.StateName,
        buyer,
        ToDto(result),
        matchedFor,
        r.CreatedAt);
}
