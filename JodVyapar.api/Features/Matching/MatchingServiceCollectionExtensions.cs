using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Matching.Rules;

namespace JodVyapar.Api.Features.Matching;

public static class MatchingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the rule-based engine. To try another engine (e.g. ML), register a different
    /// <see cref="IMatchingEngine"/> here; the API and UI don't change.
    /// </summary>
    public static IServiceCollection AddMatchingFeature(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MatchingOptions>()
            .Bind(configuration.GetSection(MatchingOptions.SectionName))
            .Validate(o => o.IsValid(), "Matching settings are invalid: weights must be 0 or more (at least one above 0), thresholds 0-100 with Good <= Best, MinimumScore 0-100 and MaxCandidates 1-5000.")
            .ValidateOnStart();

        services.AddSingleton<IMatchRule, CategoryRule>();
        services.AddSingleton<IMatchRule, KeywordRule>();
        services.AddSingleton<IMatchRule, LocationRule>();
        services.AddSingleton<IMatchRule, PriceRule>();
        services.AddSingleton<IMatchRule, QuantityRule>();
        services.AddSingleton<IMatchingEngine, RuleBasedMatchingEngine>();
        services.AddSingleton<MatchRanker>();

        services.AddScoped<CandidateQueries>();
        services.AddScoped<SearchService>();
        services.AddScoped<PublicListingService>();
        return services;
    }
}
