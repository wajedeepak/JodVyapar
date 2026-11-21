using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Matching.Engine;

public enum MatchSort
{
    Best,
    Newest,
}

/// <summary>A scored candidate.</summary>
public sealed record RankedMatch(MatchCandidate Candidate, MatchResult Result);

/// <summary>Scores candidates, drops those under MinimumScore and sorts the rest. Pure, like the engine.</summary>
public sealed class MatchRanker(IMatchingEngine engine, IOptions<MatchingOptions> options)
{
    public IReadOnlyList<RankedMatch> Rank(MatchQuery query, IEnumerable<MatchCandidate> candidates, MatchSort sort)
    {
        var minimum = options.Value.MinimumScore;
        var ranked = candidates
            .Select(candidate => new RankedMatch(candidate, engine.Score(query, candidate)))
            .Where(m => m.Result.Score >= minimum);

        var ordered = sort == MatchSort.Newest
            ? ranked.OrderByDescending(m => m.Candidate.CreatedAt)
            : ranked.OrderByDescending(m => m.Result.Score).ThenByDescending(m => m.Candidate.CreatedAt);

        return ordered.ThenBy(m => m.Candidate.ProductId).ToList();
    }
}
