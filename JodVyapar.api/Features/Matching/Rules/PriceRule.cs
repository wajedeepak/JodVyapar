using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching.Rules;

/// <summary>
/// Product price range against the buyer's budget range (both per the product's unit). Price inside the
/// budget = 1; partial overlap = overlap length / budget length (price range length when the budget has
/// no upper limit); none = 0. Not applicable when the search has no budget.
/// </summary>
public sealed class PriceRule : IMatchRule
{
    public string Key => nameof(MatchWeights.Budget);

    public RuleOutcome Evaluate(MatchQuery query, MatchCandidate candidate)
    {
        if (query.Price is not { } budget || candidate.Price is not { } price)
        {
            // Only worth saying when the search cared about price (not on a search with no price filter).
            return RuleOutcome.NotApplicable(query.Price is null ? null : "Price not specified");
        }

        var priceMin = price.Min;
        var priceMax = price.Max ?? price.Min;

        if (priceMin >= budget.Min && (budget.Max is null || priceMax <= budget.Max))
        {
            return RuleOutcome.Scored(1, "Price in range");
        }

        var overlapMin = Math.Max(priceMin, budget.Min);
        var overlapMax = budget.Max is { } budgetMax ? Math.Min(priceMax, budgetMax) : priceMax;
        if (overlapMax < overlapMin)
        {
            return RuleOutcome.Scored(0, "Price outside budget");
        }

        var length = budget.Max is { } max ? max - budget.Min : priceMax - priceMin;

        // A single-figure budget that falls inside the seller's range.
        if (length == 0)
        {
            return RuleOutcome.Scored(1, "Price in range");
        }

        return RuleOutcome.Scored((overlapMax - overlapMin) / length, "Price partly in budget");
    }
}
