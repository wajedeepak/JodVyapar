using FluentValidation;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Common.Validation;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching;

/// <summary>Query string of GET /search/products.</summary>
public sealed class SearchQuery : PageQuery
{
    public const int MaxQueryLength = 100;

    private readonly string? _q;

    /// <summary>Free text matched against title, description and keywords.</summary>
    public string? Q { get => _q; init => _q = TextInput.NullIfBlank(value); }

    /// <summary>A parent category or a subcategory.</summary>
    public Guid? CategoryId { get; init; }

    public Guid? StateId { get; init; }
    public Guid? CityId { get; init; }

    /// <summary>The buyer's budget range: per <see cref="PriceUnitId"/> when given, otherwise per each product's own unit.</summary>
    public decimal? PriceMin { get; init; }
    public decimal? PriceMax { get; init; }

    /// <summary>
    /// Optional unit the price filter is per ("price per kg"). Products are compared per base unit, and products
    /// in a unit of another group (or a unit with no conversion) are left out and counted in HiddenByUnitCount.
    /// </summary>
    public Guid? PriceUnitId { get; init; }

    /// <summary>"best" (default; "relevance" is the same order, used by the public browse) or "newest".</summary>
    public string? Sort { get; init; }

    public MatchSort ParsedSort => string.Equals(Sort, "newest", StringComparison.OrdinalIgnoreCase) ? MatchSort.Newest : MatchSort.Best;

    /// <summary>Whether the buyer gave any text or filter. An empty search returns no results.</summary>
    public bool IsEmpty => Q is null && !HasFilters;

    public bool HasFilters => CategoryId is not null || StateId is not null || CityId is not null || PriceMin is not null || PriceMax is not null;
}

public sealed class SearchQueryValidator : AbstractValidator<SearchQuery>
{
    public SearchQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.Q).MaximumLength(SearchQuery.MaxQueryLength).WithMessage($"Search text must be {SearchQuery.MaxQueryLength} characters or fewer.");
        RuleFor(q => q.PriceMin).PositiveAmount("Minimum price");
        RuleFor(q => q.PriceMax).PositiveAmount("Maximum price");
        RuleFor(q => q.PriceMax)
            .Must((q, max) => max >= q.PriceMin).WithMessage("Maximum price can't be less than the minimum price.")
            .When(q => q.PriceMin is not null && q.PriceMax is not null);
        RuleFor(q => q.StateId).NotEmpty().WithMessage("Please choose a state.").When(q => q.CityId is not null);
        RuleFor(q => q.PriceUnitId).NotEmpty().WithMessage("Please choose a unit.").When(q => q.PriceUnitId is not null);
        RuleFor(q => q.Sort)
            .Must(s => s is null || s.Equals("best", StringComparison.OrdinalIgnoreCase) || s.Equals("relevance", StringComparison.OrdinalIgnoreCase) || s.Equals("newest", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Sort must be best, relevance or newest.");
    }
}

/// <summary>Body of POST /activity/match-opened: a product opened from search results.</summary>
public sealed class MatchOpenedRequest
{
    public Guid ProductId { get; init; }
    public int Score { get; init; }
}

public sealed class MatchOpenedRequestValidator : AbstractValidator<MatchOpenedRequest>
{
    public MatchOpenedRequestValidator()
    {
        RuleFor(r => r.ProductId).NotEmpty().WithMessage("Please give the product id.");
        RuleFor(r => r.Score).InclusiveBetween(0, 100).WithMessage("Score must be between 0 and 100.");
    }
}

/// <summary>
/// One page of scored products. HiddenByUnitCount: products that matched every other filter but were left out
/// because their unit can't be converted to the chosen price unit (0 without a price unit).
/// </summary>
public sealed record SearchResultDto(IReadOnlyList<ProductCardDto> Items, int Page, int PageSize, int TotalCount, int HiddenByUnitCount = 0);

/// <summary>
/// How a buyer sees the seller of a product before a deal is finalized: location, verification and
/// member-since only. Deliberately has no user id, name, company, email, mobile or GSTIN number.
/// </summary>
public sealed record SellerSummaryDto(
    string CityName,
    string StateName,
    bool IsEmailVerified,
    bool IsGstinVerified,
    DateTime MemberSince,
    /// <summary>A GSTIN is on the profile ("GST provided"; the number itself is never sent).</summary>
    bool HasGstin,
    /// <summary>An admin approved the seller's business documents ("Documents verified"; never the document or its type).</summary>
    bool IsDocumentsVerified);

public sealed record MatchReasonDto(string Text, bool IsPositive);

/// <summary>Score 0-100, Label "Best", "Good" or "None", and up to 4 short reasons (positive first).</summary>
public sealed record MatchInfoDto(int Score, string Label, IReadOnlyList<MatchReasonDto> Reasons);

public sealed record ProductCardDto(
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
    MatchInfoDto Match,
    DateTime CreatedAt);

/// <summary>GET /products/{id}/public: the product and an anonymous seller summary. IsOwn hides "Request quote".</summary>
public sealed record ProductDetailDto(PublicProductDto Product, SellerSummaryDto Seller, bool IsOwn);
