using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Matching.Rules;
using static JodVyapar.Api.Tests.Matching.MatchBuilders;

namespace JodVyapar.Api.Tests.Matching;

public sealed class CategoryRuleTests
{
    private readonly CategoryRule _rule = new();

    [Fact]
    public void SameSubcategory_ScoresOne()
    {
        var outcome = _rule.Evaluate(Buyer(category: Fabrics, parent: Textiles), Candidate(category: Fabrics, parent: Textiles));

        Assert.Equal(1m, outcome.Score);
        Assert.Equal("Same category", outcome.Reason);
        Assert.True(outcome.IsPositive);
    }

    [Fact]
    public void SameParentOnly_ScoresHalf()
    {
        var outcome = _rule.Evaluate(Buyer(category: Fabrics, parent: Textiles), Candidate(category: Yarn, parent: Textiles));

        Assert.True(outcome.Applicable);
        Assert.Equal(0.5m, outcome.Score);
        Assert.Equal("Related category", outcome.Reason);
    }

    [Fact]
    public void DifferentParent_ScoresZero()
    {
        var outcome = _rule.Evaluate(Buyer(category: Fabrics, parent: Textiles), Candidate(category: Spices, parent: Agriculture));

        Assert.True(outcome.Applicable);
        Assert.Equal(0m, outcome.Score);
        Assert.False(outcome.IsPositive);
    }

    [Fact]
    public void ParentOnlyQuery_AnySubcategoryUnderIt_ScoresOne() =>
        Assert.Equal(1m, _rule.Evaluate(Buyer(parent: Textiles), Candidate(category: Yarn, parent: Textiles)).Score);

    [Fact]
    public void ParentOnlyQuery_OtherParent_ScoresZero() =>
        Assert.Equal(0m, _rule.Evaluate(Buyer(parent: Textiles), Candidate(category: Spices, parent: Agriculture)).Score);

    [Fact]
    public void NoCategoryInQuery_NotApplicable() =>
        Assert.False(_rule.Evaluate(Buyer(), Candidate()).Applicable);
}

public sealed class KeywordRuleTests
{
    private readonly KeywordRule _rule = new();

    [Fact]
    public void SharedOverSmallerSet()
    {
        // 2 shared, smaller set has 3 words.
        var outcome = _rule.Evaluate(Buyer(terms: ["cotton", "yarn", "combed"]), Candidate(terms: ["cotton", "yarn", "ring", "spun", "white"]));

        Assert.Equal(2m / 3m, outcome.Score);
        Assert.Equal("2 matching keywords", outcome.Reason);
    }

    [Fact]
    public void AllOfSmallerSetShared_ScoresOne() =>
        Assert.Equal(1m, _rule.Evaluate(Buyer(terms: ["cotton"]), Candidate(terms: ["cotton", "yarn", "white"])).Score);

    [Fact]
    public void OneShared_SingularReason() =>
        Assert.Equal("1 matching keyword", _rule.Evaluate(Buyer(terms: ["cotton", "silk"]), Candidate(terms: ["cotton", "yarn"])).Reason);

    [Fact]
    public void NoOverlap_ScoresZero()
    {
        var outcome = _rule.Evaluate(Buyer(terms: ["silk"]), Candidate(terms: ["cotton"]));

        Assert.True(outcome.Applicable);
        Assert.Equal(0m, outcome.Score);
        Assert.Equal("No matching keywords", outcome.Reason);
    }

    [Fact]
    public void QueryWithoutWords_NotApplicable() =>
        Assert.False(_rule.Evaluate(Buyer(), Candidate(terms: ["cotton"])).Applicable);

    [Fact]
    public void CandidateWithoutWords_NotApplicable() =>
        Assert.False(_rule.Evaluate(Buyer(terms: ["cotton"]), Candidate()).Applicable);

    [Fact]
    public void DescriptionWords_CountOnlyForFreeSearch()
    {
        var candidate = Candidate(terms: ["yarn"], descriptionTerms: ["organic"]);

        Assert.Equal(1m, _rule.Evaluate(Buyer(terms: ["organic"], freeSearch: true), candidate).Score);
        Assert.Equal(0m, _rule.Evaluate(Buyer(terms: ["organic"]), candidate).Score);
    }

    [Fact]
    public void PrefixMatch_OnlyForFreeSearch_AndThreeLettersOrMore()
    {
        var candidate = Candidate(terms: ["cotton"]);

        Assert.Equal(1m, _rule.Evaluate(Buyer(terms: ["cott"], freeSearch: true), candidate).Score);
        Assert.Equal(0m, _rule.Evaluate(Buyer(terms: ["cott"]), candidate).Score);
        Assert.Equal(0m, _rule.Evaluate(Buyer(terms: ["co"], freeSearch: true), candidate).Score);
    }
}

public sealed class LocationRuleTests
{
    private readonly LocationRule _rule = new();

    [Fact]
    public void SameCity_ScoresOne()
    {
        var outcome = _rule.Evaluate(Buyer(state: Maharashtra, city: Pune), Candidate(state: Maharashtra, city: Pune));

        Assert.Equal(1m, outcome.Score);
        Assert.Equal("Same city", outcome.Reason);
    }

    [Fact]
    public void SameStateOtherCity_ScoresPointSix()
    {
        var outcome = _rule.Evaluate(Buyer(state: Maharashtra, city: Pune), Candidate(state: Maharashtra, city: Mumbai));

        Assert.Equal(0.6m, outcome.Score);
        Assert.Equal("Same state", outcome.Reason);
    }

    [Fact]
    public void OtherState_ScoresZero()
    {
        var outcome = _rule.Evaluate(Buyer(state: Maharashtra, city: Pune), Candidate(state: Gujarat, city: Surat));

        Assert.True(outcome.Applicable);
        Assert.Equal(0m, outcome.Score);
        Assert.Equal("Different state", outcome.Reason);
    }

    [Fact]
    public void StateOnlyQuery_AnyCityInState_ScoresOne() =>
        Assert.Equal(1m, _rule.Evaluate(Buyer(state: Maharashtra), Candidate(state: Maharashtra, city: Mumbai)).Score);

    [Fact]
    public void NoLocationInQuery_NotApplicable() =>
        Assert.False(_rule.Evaluate(Buyer(), Candidate()).Applicable);
}

public sealed class PriceRuleTests
{
    private readonly PriceRule _rule = new();

    private RuleOutcome Evaluate(PriceRange? budget, PriceRange? price, Guid? buyerUnit = null, Guid? sellerUnit = null) =>
        _rule.Evaluate(Buyer(budget: budget, unit: buyerUnit), Candidate(price: price, unit: sellerUnit));

    [Fact]
    public void PriceInsideBudget_ScoresOne()
    {
        var outcome = Evaluate(Range(100, 200), Range(120, 150));

        Assert.Equal(1m, outcome.Score);
        Assert.Equal("Price in range", outcome.Reason);
    }

    [Fact]
    public void ExactBoundaries_CountAsInside() =>
        Assert.Equal(1m, Evaluate(Range(100, 200), Range(100, 200)).Score);

    [Fact]
    public void SinglePriceInsideBudget_ScoresOne() =>
        Assert.Equal(1m, Evaluate(Range(100, 200), Range(150, null)).Score);

    [Fact]
    public void PartialOverlap_OverlapOverBudgetLength()
    {
        // Overlap 150..200 = 50 out of a budget length of 100.
        var outcome = Evaluate(Range(100, 200), Range(150, 300));

        Assert.Equal(0.5m, outcome.Score);
        Assert.Equal("Price partly in budget", outcome.Reason);
    }

    [Fact]
    public void SmallPartialOverlap_IsNotPositive()
    {
        var outcome = Evaluate(Range(100, 200), Range(180, 400));

        Assert.Equal(0.2m, outcome.Score);
        Assert.False(outcome.IsPositive);
    }

    [Fact]
    public void NoOverlap_ScoresZero()
    {
        var outcome = Evaluate(Range(100, 200), Range(250, 300));

        Assert.True(outcome.Applicable);
        Assert.Equal(0m, outcome.Score);
        Assert.Equal("Price outside budget", outcome.Reason);
    }

    [Fact]
    public void SingleFigureBudgetInsideSellerRange_ScoresOne() =>
        Assert.Equal(1m, Evaluate(Range(150, 150), Range(100, 200)).Score);

    [Fact]
    public void OpenEndedBudget_PriceAboveMinimum_ScoresOne() =>
        Assert.Equal(1m, Evaluate(Range(100, null), Range(150, 300)).Score);

    [Fact]
    public void OpenEndedBudget_PartialOverlap_UsesSellerRangeLength() =>
        Assert.Equal(0.5m, Evaluate(Range(150, null), Range(100, 200)).Score);

    [Fact]
    public void NoBudget_NotApplicable_PriceNotSpecified()
    {
        // The seller's product asks about requirements; this requirement has no budget.
        var outcome = _rule.Evaluate(Seller(price: Range(100, 150)), Candidate(price: null));

        Assert.False(outcome.Applicable);
        Assert.Equal("Price not specified", outcome.Reason);
    }

    [Fact]
    public void SearchWithoutPriceFilter_NotApplicable_WithoutReason()
    {
        var outcome = Evaluate(null, Range(100, 150));

        Assert.False(outcome.Applicable);
        Assert.Null(outcome.Reason);
    }

    [Fact]
    public void DifferentUnits_NotApplicable() =>
        Assert.False(Evaluate(Range(100, 200), Range(120, 150), Kg, Tonne).Applicable);

    [Fact]
    public void WorksFromTheSellerSideToo() =>
        Assert.Equal(0.5m, _rule.Evaluate(Seller(price: Range(150, 300)), Candidate(price: Range(100, 200))).Score);
}

public sealed class QuantityRuleTests
{
    private readonly QuantityRule _rule = new();

    [Theory]
    [InlineData(500, 50)]
    [InlineData(50, 50)]
    public void AtOrAboveMoq_ScoresOne(decimal quantity, decimal moq)
    {
        var outcome = _rule.Evaluate(Buyer(quantity: quantity, unit: Kg), Candidate(quantity: moq, unit: Kg));

        Assert.Equal(1m, outcome.Score);
        Assert.Equal("Meets minimum order", outcome.Reason);
    }

    [Fact]
    public void BelowMoq_QuantityOverMoq()
    {
        var outcome = _rule.Evaluate(Buyer(quantity: 25, unit: Kg), Candidate(quantity: 100, unit: Kg));

        Assert.Equal(0.25m, outcome.Score);
        Assert.Equal("Below minimum order", outcome.Reason);
    }

    [Fact]
    public void DifferentUnits_NotApplicable()
    {
        var outcome = _rule.Evaluate(Buyer(quantity: 5, unit: Tonne), Candidate(quantity: 100, unit: Kg));

        Assert.False(outcome.Applicable);
        Assert.Equal("Different unit", outcome.Reason);
    }

    [Fact]
    public void NoQuantity_NotApplicable() =>
        Assert.False(_rule.Evaluate(Buyer(), Candidate(quantity: 100, unit: Kg)).Applicable);

    [Fact]
    public void WorksFromTheSellerSideToo() =>
        Assert.Equal(1m, _rule.Evaluate(Seller(moq: 50, unit: Kg), Candidate(quantity: 500, unit: Kg)).Score);
}
