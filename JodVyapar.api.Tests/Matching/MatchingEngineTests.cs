using JodVyapar.Api.Features.Matching.Engine;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using static JodVyapar.Api.Tests.Matching.MatchBuilders;

namespace JodVyapar.Api.Tests.Matching;

public sealed class MatchingEngineTests
{
    private static MatchResult Score(MatchingOptions? options, params FixedRule[] rules) =>
        Engine(options, rules).Score(Buyer(), Candidate());

    private static FixedRule Rule(string key, decimal score, string? reason = null) =>
        new(key, RuleOutcome.Scored(score, reason ?? key));

    private static FixedRule NotApplicable(string key, string? reason = null) =>
        new(key, RuleOutcome.NotApplicable(reason));

    [Fact]
    public void WeightedAverage_OfApplicableRules()
    {
        // (45 x 1 + 25 x 0.5) / (45 + 25) = 82.1 -> 82
        var result = Score(null, Rule("Category", 1), Rule("Keywords", 0.5m));

        Assert.Equal(82, result.Score);
    }

    [Fact]
    public void NotApplicableRules_AreLeftOutOfTheDenominator()
    {
        var result = Score(null, Rule("Category", 1), NotApplicable("Budget"), NotApplicable("Location"));

        Assert.Equal(100, result.Score);
    }

    [Fact]
    public void NoApplicableRules_ScoresZero() =>
        Assert.Equal(0, Score(null, NotApplicable("Category")).Score);

    [Fact]
    public void Rounds_HalfAwayFromZero()
    {
        // Weights 1 and 1: (1 x 1 + 1 x 0.69) / 2 = 0.845 -> 84.5 -> 85
        var options = Options(o => o.Weights = new MatchWeights { Category = 1, Keywords = 1, Location = 0, Budget = 0 });

        Assert.Equal(85, Score(options, Rule("Category", 1), Rule("Keywords", 0.69m)).Score);
    }

    [Fact]
    public void ZeroWeightRule_DoesNotCount()
    {
        var options = Options(o => o.Weights.Keywords = 0);

        Assert.Equal(100, Score(options, Rule("Category", 1), Rule("Keywords", 0)).Score);
    }

    [Theory]
    [InlineData(1.00, MatchLabel.Best)]
    [InlineData(0.85, MatchLabel.Best)]
    [InlineData(0.84, MatchLabel.Good)]
    [InlineData(0.60, MatchLabel.Good)]
    [InlineData(0.59, MatchLabel.None)]
    [InlineData(0.00, MatchLabel.None)]
    public void LabelThresholds(decimal score, MatchLabel expected) =>
        Assert.Equal(expected, Score(null, Rule("Category", score)).Label);

    [Fact]
    public void LabelThresholds_ComeFromOptions()
    {
        var options = Options(o =>
        {
            o.BestMatchThreshold = 95;
            o.GoodMatchThreshold = 90;
        });

        Assert.Equal(MatchLabel.None, Score(options, Rule("Category", 0.85m)).Label);
    }

    [Fact]
    public void Weights_AreReadFromConfiguration()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Matching:Weights:Category"] = "10",
            ["Matching:Weights:Keywords"] = "30",
        }).Build();
        var options = configuration.GetSection(MatchingOptions.SectionName).Get<MatchingOptions>()!;

        // (10 x 1 + 30 x 0) / 40 = 25
        Assert.Equal(25, Score(options, Rule("Category", 1), Rule("Keywords", 0)).Score);
        Assert.Equal(15, options.Weights.Location);
    }

    [Fact]
    public void Reasons_PositiveFirst_ThenNegative_ThenNotSpecified_AtMostFour()
    {
        var result = Score(
            null,
            NotApplicable("Budget", "Price not specified"),
            Rule("Location", 0, "Different state"),
            Rule("Keywords", 1, "2 matching keywords"),
            Rule("Category", 1, "Same category"),
            Rule("Budget", 0.2m, "Price partly in budget"));

        Assert.Equal(["Same category", "2 matching keywords", "Different state", "Price partly in budget"], result.Reasons.Select(r => r.Text));
        Assert.Equal([true, true, false, false], result.Reasons.Select(r => r.IsPositive));
    }

    [Fact]
    public void FullExample_SearchAgainstProduct()
    {
        var search = Buyer(Fabrics, Textiles, ["cotton", "yarn"], Maharashtra, Pune, Range(100, 200));
        var product = Candidate(Fabrics, Textiles, ["cotton", "yarn", "combed"], state: Maharashtra, city: Mumbai, price: Range(150, 300));

        var result = Engine().Score(search, product);

        // Category 45x1 + Keywords 25x1 + Location 15x0.6 + Budget 15x0.5 = 86.5 / 100 -> 87
        Assert.Equal(87, result.Score);
        Assert.Equal(MatchLabel.Best, result.Label);
        Assert.Contains(result.Reasons, r => r.Text == "Same category");
    }

    [Fact]
    public void IsDeterministic()
    {
        var query = Buyer(Fabrics, Textiles, ["cotton"], Maharashtra, Pune, Range(100, 200));
        var candidate = Candidate(Yarn, Textiles, ["cotton"], state: Gujarat, city: Surat, price: Range(90, 120));
        var engine = Engine();

        Assert.Equal(engine.Score(query, candidate), engine.Score(query, candidate), new ResultComparer());
    }

    [Fact]
    public void Options_Validation()
    {
        Assert.True(new MatchingOptions().IsValid());
        Assert.False(Options(o => o.GoodMatchThreshold = 90).IsValid());
        Assert.False(Options(o => o.Weights = new MatchWeights { Category = 0, Keywords = 0, Location = 0, Budget = 0 }).IsValid());
        Assert.False(Options(o => o.MaxCandidates = 0).IsValid());
    }

    private sealed class ResultComparer : IEqualityComparer<MatchResult>
    {
        public bool Equals(MatchResult? x, MatchResult? y) =>
            x!.Score == y!.Score && x.Label == y.Label && x.Reasons.SequenceEqual(y.Reasons);

        public int GetHashCode(MatchResult obj) => obj.Score;
    }
}

public sealed class MatchRankerTests
{
    private static readonly DateTime Day = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static MatchRanker Ranker(MatchingOptions? options = null) =>
        new(Engine(options), Microsoft.Extensions.Options.Options.Create(options ?? Options()));

    [Fact]
    public void DropsCandidatesBelowMinimumScore_AndSortsByScore()
    {
        var query = Buyer(category: Fabrics, parent: Textiles);
        var exact = Candidate(category: Fabrics);
        var related = Candidate(category: Yarn);
        var unrelated = Candidate(category: Spices, parent: Agriculture);

        var ranked = Ranker().Rank(query, [related, unrelated, exact], MatchSort.Best);

        Assert.Equal([exact.ProductId, related.ProductId], ranked.Select(m => m.Candidate.ProductId));
    }

    [Theory]
    [InlineData(50, 2)]
    [InlineData(51, 1)]
    public void MinimumScore_IsInclusive_AndConfigurable(int minimum, int expectedCount)
    {
        var query = Buyer(category: Fabrics, parent: Textiles);
        var ranked = Ranker(Options(o => o.MinimumScore = minimum)).Rank(query, [Candidate(category: Fabrics), Candidate(category: Yarn)], MatchSort.Best);

        Assert.Equal(expectedCount, ranked.Count);
    }

    [Fact]
    public void EqualScores_NewestFirst()
    {
        var older = Candidate(createdAt: Day);
        var newer = Candidate(createdAt: Day.AddDays(1));

        var ranked = Ranker().Rank(Buyer(category: Fabrics, parent: Textiles), [older, newer], MatchSort.Best);

        Assert.Equal([newer.ProductId, older.ProductId], ranked.Select(m => m.Candidate.ProductId));
    }

    [Fact]
    public void NewestSort_IgnoresScore()
    {
        var bestButOld = Candidate(category: Fabrics, createdAt: Day);
        var weakerButNew = Candidate(category: Yarn, createdAt: Day.AddDays(1));

        var ranked = Ranker().Rank(Buyer(category: Fabrics, parent: Textiles), [bestButOld, weakerButNew], MatchSort.Newest);

        Assert.Equal([weakerButNew.ProductId, bestButOld.ProductId], ranked.Select(m => m.Candidate.ProductId));
    }
}

public sealed class MatchTermsTests
{
    [Fact]
    public void FromListing_SplitsKeywordsAndTitle_DropsFillerWords_FoldsPlurals() =>
        Assert.Equal(
            new HashSet<string> { "combed", "cotton", "yarn", "bag", "box" },
            MatchTerms.FromListing("Need Combed Cotton Yarn for bags", ["cotton yarn", "Boxes"]));

    [Fact]
    public void KeepsDoubleS() =>
        Assert.Contains("glass", MatchTerms.FromText("Glass bottles"));

    [Fact]
    public void SearchTerms_AtMostFive_Distinct() =>
        Assert.Equal(["a1", "b2", "c3", "d4", "e5"], MatchTerms.SearchTerms("a1 b2 b2 c3, d4 e5 f6"));

    [Fact]
    public void SearchTerms_NullOrBlank_Empty()
    {
        Assert.Empty(MatchTerms.SearchTerms(null));
        Assert.Empty(MatchTerms.SearchTerms("  the  "));
    }
}
