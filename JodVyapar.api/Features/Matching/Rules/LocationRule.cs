using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching.Rules;

/// <summary>
/// Same city = 1, same state = 0.6, otherwise 0. When the query has a state but no city (a state-only
/// search filter), any city in that state counts fully. No location in the query: not applicable.
/// </summary>
public sealed class LocationRule : IMatchRule
{
    public const decimal SameStateScore = 0.6m;

    public string Key => nameof(MatchWeights.Location);

    public RuleOutcome Evaluate(MatchQuery query, MatchCandidate candidate)
    {
        if (query.StateId is not { } state || candidate.StateId is null)
        {
            return RuleOutcome.NotApplicable();
        }

        if (query.CityId is { } city && candidate.CityId == city)
        {
            return RuleOutcome.Scored(1, "Same city");
        }

        if (candidate.StateId == state)
        {
            return RuleOutcome.Scored(query.CityId is null ? 1 : SameStateScore, "Same state");
        }

        return RuleOutcome.Scored(0, "Different state");
    }
}
