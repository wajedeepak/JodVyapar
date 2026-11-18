using JodVyapar.Api.Features.Matching.Rules;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Matching.Engine;

/// <summary>
/// Scores one candidate against one query. The API and UI only see <see cref="MatchResult"/>, so a
/// later AI/ML engine can replace the rule-based one by registering a different implementation.
/// </summary>
public interface IMatchingEngine
{
    MatchResult Score(MatchQuery query, MatchCandidate candidate);
}

/// <summary>
/// Weighted average of the applicable rules: sum(weight x score) / sum(weight of applicable rules) x 100,
/// rounded to a whole number. Deterministic and side-effect free.
/// </summary>
public sealed class RuleBasedMatchingEngine(IEnumerable<IMatchRule> rules, IOptions<MatchingOptions> options) : IMatchingEngine
{
    public const int MaxReasons = 4;

    private readonly IReadOnlyList<IMatchRule> _rules = rules.ToList();
    private readonly MatchingOptions _options = options.Value;

    public MatchResult Score(MatchQuery query, MatchCandidate candidate)
    {
        decimal weighted = 0;
        decimal applicableWeight = 0;
        var reasons = new List<(MatchReason Reason, int Group, int Weight)>();

        foreach (var rule in _rules)
        {
            var weight = _options.Weights.For(rule.Key);
            var outcome = rule.Evaluate(query, candidate);

            if (outcome.Applicable && weight > 0)
            {
                weighted += weight * outcome.Score;
                applicableWeight += weight;
            }

            if (outcome.Reason is { } text)
            {
                // Positive first, then negative, then "not specified"; heavier rules first within each group.
                var group = !outcome.Applicable ? 2 : outcome.IsPositive ? 0 : 1;
                reasons.Add((new MatchReason(text, outcome.Applicable && outcome.IsPositive), group, weight));
            }
        }

        var score = applicableWeight == 0 ? 0 : (int)Math.Round(weighted / applicableWeight * 100, MidpointRounding.AwayFromZero);

        return new MatchResult(
            score,
            LabelFor(score),
            reasons.OrderBy(r => r.Group).ThenByDescending(r => r.Weight).Take(MaxReasons).Select(r => r.Reason).ToList());
    }

    private MatchLabel LabelFor(int score) =>
        score >= _options.BestMatchThreshold ? MatchLabel.Best
        : score >= _options.GoodMatchThreshold ? MatchLabel.Good
        : MatchLabel.None;
}
