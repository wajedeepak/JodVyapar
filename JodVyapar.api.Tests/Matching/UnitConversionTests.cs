using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Matching.Rules;
using JodVyapar.Api.Features.Reference;
using static JodVyapar.Api.Tests.Matching.MatchBuilders;

namespace JodVyapar.Api.Tests.Matching;

/// <summary>Unit groups and factors as seeded by 09_UnitsVerificationOutcome.sql (base: gram, ml, metre, m², piece).</summary>
internal static class Units
{
    public static readonly UnitScale Gram = new(Guid.NewGuid(), UnitGroups.Mass, 1);
    public static readonly UnitScale Kg = new(Guid.NewGuid(), UnitGroups.Mass, 1000);
    public static readonly UnitScale Quintal = new(Guid.NewGuid(), UnitGroups.Mass, 100_000);
    public static readonly UnitScale Tonne = new(Guid.NewGuid(), UnitGroups.Mass, 1_000_000);
    public static readonly UnitScale Ml = new(Guid.NewGuid(), UnitGroups.Volume, 1);
    public static readonly UnitScale Litre = new(Guid.NewGuid(), UnitGroups.Volume, 1000);
    public static readonly UnitScale Piece = new(Guid.NewGuid(), UnitGroups.Count, 1);
    public static readonly UnitScale Dozen = new(Guid.NewGuid(), UnitGroups.Count, 12);
    public static readonly UnitScale Box = new(Guid.NewGuid(), null, 1);
    public static readonly UnitScale Carton = new(Guid.NewGuid(), null, 1);
}

public sealed class UnitScaleTests
{
    [Theory]
    [InlineData("kg", "tonne", 20, 20_000)]      // ₹20/kg = ₹20,000/tonne
    [InlineData("tonne", "kg", 45_000, 45)]
    [InlineData("kg", "quintal", 25, 2_500)]
    [InlineData("quintal", "kg", 2_400, 24)]
    [InlineData("kg", "gram", 500, 0.5)]
    [InlineData("gram", "kg", 0.25, 250)]
    [InlineData("litre", "ml", 120, 0.12)]
    [InlineData("ml", "litre", 0.09, 90)]
    [InlineData("piece", "dozen", 5, 60)]
    public void ConvertPriceTo_ConvertsWithinAGroup(string from, string to, decimal price, decimal expected) =>
        Assert.Equal(expected, Scale(from).ConvertPriceTo(Scale(to), price));

    [Fact]
    public void ConvertPriceTo_SameUnit_IsUnchanged() =>
        Assert.Equal(17.35m, Units.Box.ConvertPriceTo(Units.Box, 17.35m));

    [Fact]
    public void Compatibility_FollowsTheGroup_AndUngroupedUnitsOnlyMatchThemselves()
    {
        Assert.True(Units.Kg.IsCompatibleWith(Units.Tonne));
        Assert.True(Units.Litre.IsCompatibleWith(Units.Ml));
        Assert.True(Units.Dozen.IsCompatibleWith(Units.Piece));
        Assert.False(Units.Kg.IsCompatibleWith(Units.Litre));
        Assert.False(Units.Piece.IsCompatibleWith(Units.Box));
        Assert.False(Units.Box.IsCompatibleWith(Units.Carton));
        Assert.True(Units.Box.IsCompatibleWith(Units.Box));
    }

    private static UnitScale Scale(string name) => name switch
    {
        "gram" => Units.Gram,
        "kg" => Units.Kg,
        "quintal" => Units.Quintal,
        "tonne" => Units.Tonne,
        "ml" => Units.Ml,
        "litre" => Units.Litre,
        "piece" => Units.Piece,
        "dozen" => Units.Dozen,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };
}

/// <summary>The price rule with a buyer price unit: the budget is converted into the product's unit before scoring.</summary>
public sealed class PriceRuleUnitTests
{
    private readonly PriceRule _rule = new();

    private RuleOutcome Evaluate(PriceRange budget, UnitScale? budgetUnit, PriceRange price, UnitScale productUnit) =>
        _rule.Evaluate(Buyer(budget: budget) with { PriceUnit = budgetUnit }, Candidate(price: price) with { PriceUnit = productUnit });

    [Fact]
    public void BudgetPerKg_ProductPerTonne_InRange()
    {
        // ₹18-25/kg is ₹18,000-25,000/tonne; the product sells at ₹20,000-22,000/tonne.
        var outcome = Evaluate(Range(18, 25), Units.Kg, Range(20_000, 22_000), Units.Tonne);

        Assert.Equal((1m, "Price in range"), (outcome.Score, outcome.Reason));
    }

    [Fact]
    public void BudgetPerKg_ProductPerTonne_OutsideAfterConversion()
    {
        // ₹30,000/tonne is ₹30/kg: above an ₹18-25/kg budget.
        Assert.Equal(0m, Evaluate(Range(18, 25), Units.Kg, Range(30_000, 30_000), Units.Tonne).Score);
    }

    [Fact]
    public void BudgetPerQuintal_ProductPerKg_PartialOverlap()
    {
        // ₹2,000-3,000/quintal = ₹20-30/kg; product ₹25-35/kg overlaps 25-30, half of the budget's width.
        var outcome = Evaluate(Range(2_000, 3_000), Units.Quintal, Range(25, 35), Units.Kg);

        Assert.Equal((0.5m, "Price partly in budget"), (outcome.Score, outcome.Reason));
    }

    [Fact]
    public void BudgetPerLitre_ProductPerMl_BoundaryIsInside()
    {
        // ₹100/litre exactly is ₹0.1/ml: equal bounds count as in range.
        var outcome = Evaluate(Range(50, 100), Units.Litre, Range(0.1m, 0.1m), Units.Ml);

        Assert.Equal(1m, outcome.Score);
    }

    [Fact]
    public void OpenEndedBudget_IsConvertedToo()
    {
        // "At least ₹1/gram" = at least ₹1,000/kg.
        Assert.Equal(0m, Evaluate(Range(1, null), Units.Gram, Range(900, 900), Units.Kg).Score);
        Assert.Equal(1m, Evaluate(Range(1, null), Units.Gram, Range(1_000, 1_200), Units.Kg).Score);
    }

    [Fact]
    public void DifferentUnitGroup_IsNotApplicable_NotAWrongScore()
    {
        var outcome = Evaluate(Range(10, 20), Units.Kg, Range(15, 15), Units.Litre);

        Assert.False(outcome.Applicable);
        Assert.Equal("Different unit type", outcome.Reason);
    }

    [Fact]
    public void WithoutABudgetUnit_BehavesAsBefore_PerTheProductsUnit()
    {
        var outcome = Evaluate(Range(18, 25), null, Range(20, 22), Units.Tonne);

        Assert.Equal(1m, outcome.Score);
    }

    [Fact]
    public void Engine_ScoresMixedUnitsByTheirConvertedPrice()
    {
        var engine = Engine(null, new PriceRule());
        var query = Buyer(budget: Range(18, 25)) with { PriceUnit = Units.Kg };
        var perTonne = Candidate(price: Range(20_000, 22_000)) with { PriceUnit = Units.Tonne };
        var perKgTooDear = Candidate(price: Range(40, 45)) with { PriceUnit = Units.Kg };

        Assert.Equal(100, engine.Score(query, perTonne).Score);
        Assert.Equal(0, engine.Score(query, perKgTooDear).Score);
    }
}
