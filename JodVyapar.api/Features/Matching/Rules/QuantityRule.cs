using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching.Rules;

/// <summary>
/// Buyer quantity at or above the seller's minimum order = 1, below it = quantity / MOQ. Both must use
/// the same unit (unit conversion is out of scope for V1), otherwise not applicable.
/// </summary>
public sealed class QuantityRule : IMatchRule
{
    public string Key => nameof(MatchWeights.Quantity);

    public RuleOutcome Evaluate(MatchQuery query, MatchCandidate candidate)
    {
        var (buyer, seller) = MatchSides.Of(query, candidate);
        if (buyer.Quantity is not { } quantity || seller.Quantity is not { } minimumOrder || minimumOrder <= 0)
        {
            return RuleOutcome.NotApplicable();
        }

        if (buyer.UnitId is null || seller.UnitId is null || MatchSides.UnitsDiffer(buyer, seller))
        {
            return RuleOutcome.NotApplicable("Different unit");
        }

        return quantity >= minimumOrder
            ? RuleOutcome.Scored(1, "Meets minimum order")
            : RuleOutcome.Scored(quantity / minimumOrder, "Below minimum order");
    }
}
