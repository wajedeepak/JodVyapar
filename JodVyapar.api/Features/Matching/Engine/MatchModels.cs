namespace JodVyapar.Api.Features.Matching.Engine;

/// <summary>Which side of the market a <see cref="MatchQuery"/> speaks for. The candidates are always the other side.</summary>
public enum MatchSide
{
    /// <summary>A requirement, or a buyer searching products. Candidates are products.</summary>
    Buyer,

    /// <summary>A product, or a seller searching requirements. Candidates are requirements.</summary>
    Seller,
}

public enum MatchLabel
{
    None,
    Good,
    Best,
}

public enum ListingType
{
    Product,
    Requirement,
}

/// <summary>A price or budget range. <see cref="Max"/> null means "no upper limit" (a budget of "at least X").</summary>
public readonly record struct PriceRange(decimal Min, decimal? Max);

/// <summary>
/// The fields every rule looks at, shared by both sides so the same engine works in both directions.
/// Anything left null (or empty) means "not specified", and the rules that need it are not applicable.
/// </summary>
public abstract record MatchSubject
{
    /// <summary>The subcategory. Null when only a parent category is known (free search).</summary>
    public Guid? CategoryId { get; init; }

    public Guid? ParentCategoryId { get; init; }

    /// <summary>Normalized keyword and title words (see <see cref="MatchTerms"/>).</summary>
    public IReadOnlySet<string> Terms { get; init; } = MatchTerms.None;

    public Guid? StateId { get; init; }
    public Guid? CityId { get; init; }

    /// <summary>Seller: price range. Buyer: budget range.</summary>
    public PriceRange? Price { get; init; }

    /// <summary>Seller: minimum order quantity. Buyer: quantity needed. Measured in <see cref="UnitId"/>.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>The unit of <see cref="Quantity"/> and of the price (price per unit).</summary>
    public Guid? UnitId { get; init; }
}

/// <summary>What we are finding matches for: a stored listing, or the inputs of a free search.</summary>
public sealed record MatchQuery : MatchSubject
{
    public MatchSide Side { get; init; }

    /// <summary>Typed search text rather than a stored listing: description words and word prefixes count as keyword hits.</summary>
    public bool IsFreeSearch { get; init; }
}

/// <summary>One listing that might match a query.</summary>
public sealed record MatchCandidate : MatchSubject
{
    public ListingType ListingType { get; init; }
    public Guid ListingId { get; init; }

    /// <summary>Description words, used by free search only.</summary>
    public IReadOnlySet<string> DescriptionTerms { get; init; } = MatchTerms.None;

    /// <summary>For "newest" ordering and to break ties.</summary>
    public DateTime CreatedAt { get; init; }
}

/// <summary>A short, user-readable reason, e.g. "Same category".</summary>
public sealed record MatchReason(string Text, bool IsPositive);

/// <summary>The engine's verdict on one candidate.</summary>
public sealed record MatchResult(int Score, MatchLabel Label, IReadOnlyList<MatchReason> Reasons);

/// <summary>
/// What one rule says about one candidate. <see cref="Score"/> is 0 to 1. Rules that are not
/// applicable are left out of the score entirely, so missing optional data never penalises a listing.
/// </summary>
public sealed record RuleOutcome(bool Applicable, decimal Score, string? Reason, bool IsPositive)
{
    public static RuleOutcome NotApplicable(string? reason = null) => new(false, 0, reason, false);

    public static RuleOutcome Scored(decimal score, string reason) => new(true, Math.Clamp(score, 0, 1), reason, score >= 0.5m);
}
