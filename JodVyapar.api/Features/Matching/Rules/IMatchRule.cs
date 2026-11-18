using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching.Rules;

/// <summary>One scoring rule. Its weight comes from configuration (Matching:Weights:{Key}).</summary>
public interface IMatchRule
{
    /// <summary>Name of the weight in <see cref="MatchWeights"/>, e.g. "Category".</summary>
    string Key { get; }

    RuleOutcome Evaluate(MatchQuery query, MatchCandidate candidate);
}

/// <summary>Puts the buyer's and seller's halves of a query/candidate pair the right way round.</summary>
internal static class MatchSides
{
    public static (MatchSubject Buyer, MatchSubject Seller) Of(MatchQuery query, MatchCandidate candidate) =>
        query.Side == MatchSide.Buyer ? (query, candidate) : (candidate, query);

    /// <summary>True when both units are known and different (unit conversion is out of scope for V1).</summary>
    public static bool UnitsDiffer(MatchSubject a, MatchSubject b) =>
        a.UnitId is { } x && b.UnitId is { } y && x != y;
}
