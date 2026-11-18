using FluentValidation;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Common.Validation;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Requirements;

namespace JodVyapar.Api.Features.Matching;

/// <summary>Query string of GET /search/products and /search/requirements.</summary>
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

    /// <summary>Products: price range wanted. Requirements: budget range of interest.</summary>
    public decimal? PriceMin { get; init; }
    public decimal? PriceMax { get; init; }

    /// <summary>"best" (default) or "newest".</summary>
    public string? Sort { get; init; }

    public MatchSort ParsedSort => string.Equals(Sort, "newest", StringComparison.OrdinalIgnoreCase) ? MatchSort.Newest : MatchSort.Best;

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
        RuleFor(q => q.Sort)
            .Must(s => s is null || s.Equals("best", StringComparison.OrdinalIgnoreCase) || s.Equals("newest", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Sort must be best or newest.");
    }
}

/// <summary>Query string of GET /matches/top.</summary>
public sealed class TopMatchesQuery
{
    /// <summary>"Buyer" (products for my requirements) or "Seller" (requirements for my products). Must be a held role.</summary>
    public string? As { get; init; }
}

public sealed class TopMatchesQueryValidator : AbstractValidator<TopMatchesQuery>
{
    public TopMatchesQueryValidator() =>
        RuleFor(q => q.As)
            .Must(a => a is "Buyer" or "Seller").WithMessage("As must be Buyer or Seller.");
}

/// <summary>Body of POST /activity/match-opened.</summary>
public sealed class MatchOpenedRequest
{
    /// <summary>"Product" or "Requirement".</summary>
    public string TargetType { get; init; } = "";

    public Guid TargetId { get; init; }
    public int Score { get; init; }
}

public sealed class MatchOpenedRequestValidator : AbstractValidator<MatchOpenedRequest>
{
    public MatchOpenedRequestValidator()
    {
        RuleFor(r => r.TargetType).Must(t => t is "Product" or "Requirement").WithMessage("Target type must be Product or Requirement.");
        RuleFor(r => r.TargetId).NotEmpty().WithMessage("Please give the listing id.");
        RuleFor(r => r.Score).InclusiveBetween(0, 100).WithMessage("Score must be between 0 and 100.");
    }
}

/// <summary>Where a results page came from: a typed search, the user's own listings, or one listing.</summary>
public static class ResultSources
{
    public const string Search = "search";
    public const string YourListings = "yourListings";
    public const string Listing = "listing";
}

/// <summary>
/// One page of scored results. <see cref="HasOwnListings"/> is false when Source is yourListings and
/// the user has no Active listings to match from (show "add one" instead of "no results").
/// </summary>
public sealed record SearchResultDto<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    string Source,
    bool HasOwnListings,
    ListingRefDto? For);

/// <summary>A listing named by id and title (the user's own listing a result matched).</summary>
public sealed record ListingRefDto(Guid Id, string Title);

/// <summary>Public summary of a listing's owner. Deliberately has no email, mobile or GSTIN number.</summary>
public sealed record OwnerSummaryDto(
    Guid UserId,
    string FullName,
    string CompanyName,
    string CityName,
    string StateName,
    bool IsEmailVerified,
    bool IsGstinVerified);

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
    OwnerSummaryDto Seller,
    MatchInfoDto Match,
    ListingRefDto? MatchedFor,
    DateTime CreatedAt);

public sealed record RequirementCardDto(
    Guid Id,
    string Title,
    string ParentCategoryName,
    string CategoryName,
    decimal? BudgetMin,
    decimal? BudgetMax,
    decimal Quantity,
    string UnitSymbol,
    DateOnly? NeededBy,
    string CityName,
    string StateName,
    OwnerSummaryDto Buyer,
    MatchInfoDto Match,
    ListingRefDto? MatchedFor,
    DateTime CreatedAt);

/// <summary>Up to 5 best matches across the user's own Active listings, for one side. The other list is empty.</summary>
public sealed record TopMatchesDto(
    string As,
    bool HasOwnListings,
    IReadOnlyList<ProductCardDto> Products,
    IReadOnlyList<RequirementCardDto> Requirements);

/// <summary>GET /products/{id}/public: the listing and its seller. No contact details.</summary>
public sealed record ProductDetailDto(PublicProductDto Product, OwnerSummaryDto Seller);

/// <summary>GET /requirements/{id}/public: the listing and its buyer. No contact details.</summary>
public sealed record RequirementDetailDto(PublicRequirementDto Requirement, OwnerSummaryDto Buyer);
