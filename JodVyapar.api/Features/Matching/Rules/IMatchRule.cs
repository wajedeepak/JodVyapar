using JodVyapar.Api.Features.Matching.Engine;

namespace JodVyapar.Api.Features.Matching.Rules;

/// <summary>One scoring rule. Its weight comes from configuration (Matching:Weights:{Key}).</summary>
public interface IMatchRule
{
    /// <summary>Name of the weight in <see cref="MatchWeights"/>, e.g. "Category".</summary>
    string Key { get; }

    RuleOutcome Evaluate(MatchQuery query, MatchCandidate candidate);
}
