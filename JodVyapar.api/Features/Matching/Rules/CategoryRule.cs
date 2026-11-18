using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching.Rules;

/// <summary>
/// Same subcategory = 1, same parent category = 0.5, otherwise 0. When the query names only a parent
/// category (free search), any subcategory under it counts as the same. No category: not applicable.
/// </summary>
public sealed class CategoryRule : IMatchRule
{
    public string Key => nameof(MatchWeights.Category);

    public RuleOutcome Evaluate(MatchQuery query, MatchCandidate candidate)
    {
        if (query.CategoryId is { } subcategory)
        {
            if (candidate.CategoryId == subcategory)
            {
                return RuleOutcome.Scored(1, "Same category");
            }

            return query.ParentCategoryId is { } parent && candidate.ParentCategoryId == parent
                ? RuleOutcome.Scored(0.5m, "Related category")
                : RuleOutcome.Scored(0, "Different category");
        }

        if (query.ParentCategoryId is { } parentOnly)
        {
            return candidate.ParentCategoryId == parentOnly
                ? RuleOutcome.Scored(1, "Same category")
                : RuleOutcome.Scored(0, "Different category");
        }

        return RuleOutcome.NotApplicable();
    }
}
