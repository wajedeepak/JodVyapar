using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching.Rules;

/// <summary>
/// Shared words / the smaller set, capped at 1. Words are keywords plus title words (<see cref="MatchTerms"/>).
/// For free search the candidate's description words count too, and a typed word of 3+ letters also
/// matches as a prefix ("cott" finds "cotton"). Not applicable when either side has no words.
/// </summary>
public sealed class KeywordRule : IMatchRule
{
    public const int MinPrefixLength = 3;

    public string Key => nameof(MatchWeights.Keywords);

    public RuleOutcome Evaluate(MatchQuery query, MatchCandidate candidate)
    {
        var candidateTerms = query.IsFreeSearch && candidate.DescriptionTerms.Count > 0
            ? candidate.Terms.Union(candidate.DescriptionTerms).ToHashSet(StringComparer.Ordinal)
            : candidate.Terms;

        if (query.Terms.Count == 0 || candidateTerms.Count == 0)
        {
            return RuleOutcome.NotApplicable();
        }

        var shared = query.Terms.Count(term => candidateTerms.Contains(term)
            || (query.IsFreeSearch && term.Length >= MinPrefixLength && candidateTerms.Any(c => c.StartsWith(term, StringComparison.Ordinal))));

        if (shared == 0)
        {
            return RuleOutcome.Scored(0, "No matching keywords");
        }

        var score = Math.Min(1m, (decimal)shared / Math.Min(query.Terms.Count, candidateTerms.Count));
        return RuleOutcome.Scored(score, shared == 1 ? "1 matching keyword" : $"{shared} matching keywords");
    }
}
