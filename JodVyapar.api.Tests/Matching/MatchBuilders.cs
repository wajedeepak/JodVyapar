using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Matching.Rules;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Tests.Matching;

/// <summary>Small, readable test data for the matching unit tests (no database).</summary>
internal static class MatchBuilders
{
    public static readonly Guid Textiles = Guid.NewGuid();
    public static readonly Guid Fabrics = Guid.NewGuid();
    public static readonly Guid Yarn = Guid.NewGuid();
    public static readonly Guid Spices = Guid.NewGuid();
    public static readonly Guid Agriculture = Guid.NewGuid();

    public static readonly Guid Maharashtra = Guid.NewGuid();
    public static readonly Guid Pune = Guid.NewGuid();
    public static readonly Guid Mumbai = Guid.NewGuid();
    public static readonly Guid Gujarat = Guid.NewGuid();
    public static readonly Guid Surat = Guid.NewGuid();

    public static readonly Guid Kg = Guid.NewGuid();
    public static readonly Guid Tonne = Guid.NewGuid();

    /// <summary>A requirement-style query: buyer looking for products. Everything else defaults to "not specified".</summary>
    public static MatchQuery Buyer(
        Guid? category = null,
        Guid? parent = null,
        string[]? terms = null,
        Guid? state = null,
        Guid? city = null,
        PriceRange? budget = null,
        decimal? quantity = null,
        Guid? unit = null,
        bool freeSearch = false) => new()
    {
        Side = MatchSide.Buyer,
        CategoryId = category,
        ParentCategoryId = parent,
        Terms = Set(terms),
        StateId = state,
        CityId = city,
        Price = budget,
        Quantity = quantity,
        UnitId = unit,
        IsFreeSearch = freeSearch,
    };

    /// <summary>A product-style query: seller looking for requirements.</summary>
    public static MatchQuery Seller(
        Guid? category = null,
        Guid? parent = null,
        string[]? terms = null,
        Guid? state = null,
        Guid? city = null,
        PriceRange? price = null,
        decimal? moq = null,
        Guid? unit = null) => new()
    {
        Side = MatchSide.Seller,
        CategoryId = category,
        ParentCategoryId = parent,
        Terms = Set(terms),
        StateId = state,
        CityId = city,
        Price = price,
        Quantity = moq,
        UnitId = unit,
    };

    public static MatchCandidate Candidate(
        Guid? category = null,
        Guid? parent = null,
        string[]? terms = null,
        string[]? descriptionTerms = null,
        Guid? state = null,
        Guid? city = null,
        PriceRange? price = null,
        decimal? quantity = null,
        Guid? unit = null,
        DateTime? createdAt = null,
        Guid? id = null) => new()
    {
        ListingType = ListingType.Product,
        ListingId = id ?? Guid.NewGuid(),
        CategoryId = category ?? Fabrics,
        ParentCategoryId = parent ?? Textiles,
        Terms = Set(terms),
        DescriptionTerms = Set(descriptionTerms),
        StateId = state ?? Maharashtra,
        CityId = city ?? Pune,
        Price = price,
        Quantity = quantity,
        UnitId = unit,
        CreatedAt = createdAt ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    public static PriceRange Range(decimal min, decimal? max) => new(min, max);

    public static MatchingOptions Options(Action<MatchingOptions>? configure = null)
    {
        var options = new MatchingOptions();
        configure?.Invoke(options);
        return options;
    }

    public static IMatchRule[] AllRules() => [new CategoryRule(), new KeywordRule(), new LocationRule(), new PriceRule(), new QuantityRule()];

    public static RuleBasedMatchingEngine Engine(MatchingOptions? options = null, params IMatchRule[] rules) =>
        new(rules.Length == 0 ? AllRules() : rules, Microsoft.Extensions.Options.Options.Create(options ?? Options()));

    private static HashSet<string> Set(string[]? terms) => new(terms ?? [], StringComparer.Ordinal);
}

/// <summary>A rule with a fixed outcome, for testing how the engine combines scores.</summary>
internal sealed class FixedRule(string key, RuleOutcome outcome) : IMatchRule
{
    public string Key => key;

    public RuleOutcome Evaluate(MatchQuery query, MatchCandidate candidate) => outcome;
}
