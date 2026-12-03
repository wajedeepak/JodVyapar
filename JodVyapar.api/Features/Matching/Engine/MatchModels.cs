using JodVyapar.Api.Features.Reference;

namespace JodVyapar.Api.Features.Matching.Engine;

public enum MatchLabel
{
    None,
    Good,
    Best,
}

/// <summary>A price or budget range. <see cref="Max"/> null means "no upper limit" (a budget of "at least X").</summary>
public readonly record struct PriceRange(decimal Min, decimal? Max);

/// <summary>
/// The fields every rule looks at, shared by the buyer's search and the products it is scored against.
/// Anything left null (or empty) means "not specified", and the rules that need it are not applicable.
/// </summary>
public abstract record MatchSubject
{
    /// <summary>The subcategory. Null when only a parent category is known (a parent category filter).</summary>
    public Guid? CategoryId { get; init; }

    public Guid? ParentCategoryId { get; init; }

    /// <summary>Normalized keyword and title words (see <see cref="MatchTerms"/>).</summary>
    public IReadOnlySet<string> Terms { get; init; } = MatchTerms.None;

    public Guid? StateId { get; init; }
    public Guid? CityId { get; init; }

    /// <summary>Search: the buyer's budget range. Product: its price range.</summary>
    public PriceRange? Price { get; init; }

    /// <summary>
    /// The unit <see cref="Price"/> is per. Search: the buyer's chosen price unit, or null (then the budget is read
    /// as per the product's own unit, as before units existed). Product: its unit.
    /// </summary>
    public UnitScale? PriceUnit { get; init; }
}

/// <summary>A buyer's product search: the typed text and filters.</summary>
public sealed record MatchQuery : MatchSubject;

/// <summary>One product that might match a buyer's search.</summary>
public sealed record MatchCandidate : MatchSubject
{
    public Guid ProductId { get; init; }

    /// <summary>Description words; a search word found here counts as a keyword hit.</summary>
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
