using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Matching.Engine;

public enum MatchSort
{
    Best,
    Newest,
}

/// <summary>A scored candidate. <see cref="QueryIndex"/> says which query it matched best (for "matches across my listings").</summary>
public sealed record RankedMatch(MatchCandidate Candidate, MatchResult Result, int QueryIndex);

/// <summary>Scores candidates, drops those under MinimumScore and sorts the rest. Pure, like the engine.</summary>
public sealed class MatchRanker(IMatchingEngine engine, IOptions<MatchingOptions> options)
{
    public IReadOnlyList<RankedMatch> Rank(MatchQuery query, IEnumerable<MatchCandidate> candidates, MatchSort sort) =>
        RankAcross([query], candidates, sort);

    /// <summary>Scores every candidate against every query and keeps each candidate's best score.</summary>
    public IReadOnlyList<RankedMatch> RankAcross(IReadOnlyList<MatchQuery> queries, IEnumerable<MatchCandidate> candidates, MatchSort sort)
    {
        var minimum = options.Value.MinimumScore;
        var ranked = new List<RankedMatch>();

        foreach (var candidate in candidates)
        {
            RankedMatch? best = null;
            for (var i = 0; i < queries.Count; i++)
            {
                var result = engine.Score(queries[i], candidate);
                if (best is null || result.Score > best.Result.Score)
                {
                    best = new RankedMatch(candidate, result, i);
                }
            }

            if (best is not null && best.Result.Score >= minimum)
            {
                ranked.Add(best);
            }
        }

        var ordered = sort == MatchSort.Newest
            ? ranked.OrderByDescending(m => m.Candidate.CreatedAt)
            : ranked.OrderByDescending(m => m.Result.Score).ThenByDescending(m => m.Candidate.CreatedAt);

        return ordered.ThenBy(m => m.Candidate.ListingId).ToList();
    }
}
