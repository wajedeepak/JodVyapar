namespace JodVyapar.Api.Features.Matching.Engine;

/// <summary>The "Matching" section of appsettings. Checked at startup (see <see cref="IsValid"/>).</summary>
public sealed class MatchingOptions
{
    public const string SectionName = "Matching";

    public MatchWeights Weights { get; set; } = new();

    /// <summary>Score (0-100) at or above which a match is labelled "Best Match".</summary>
    public int BestMatchThreshold { get; set; } = 85;

    /// <summary>Score (0-100) at or above which a match is labelled "Good Match".</summary>
    public int GoodMatchThreshold { get; set; } = 60;

    /// <summary>Candidates scoring below this are dropped from results.</summary>
    public int MinimumScore { get; set; } = 20;

    /// <summary>Most candidates loaded from the database for one scoring run (newest first).</summary>
    public int MaxCandidates { get; set; } = 300;

    public bool IsValid() =>
        Weights.All().All(w => w >= 0) && Weights.All().Any(w => w > 0)
        && GoodMatchThreshold is >= 0 and <= 100 && BestMatchThreshold is >= 0 and <= 100
        && GoodMatchThreshold <= BestMatchThreshold
        && MinimumScore is >= 0 and <= 100
        && MaxCandidates is >= 1 and <= 5000;
}

/// <summary>Relative weight of each rule, looked up by <see cref="Rules.IMatchRule.Key"/>.</summary>
public sealed class MatchWeights
{
    public int Category { get; set; } = 40;
    public int Keywords { get; set; } = 20;
    public int Location { get; set; } = 15;
    public int Budget { get; set; } = 15;
    public int Quantity { get; set; } = 10;

    public int For(string ruleKey) => ruleKey switch
    {
        nameof(Category) => Category,
        nameof(Keywords) => Keywords,
        nameof(Location) => Location,
        nameof(Budget) => Budget,
        nameof(Quantity) => Quantity,
        _ => throw new ArgumentOutOfRangeException(nameof(ruleKey), ruleKey, "No weight is configured for this rule."),
    };

    internal IEnumerable<int> All() => [Category, Keywords, Location, Budget, Quantity];
}
