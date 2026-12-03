using JodVyapar.Api.Common;
using JodVyapar.Api.Features.Reports;

namespace JodVyapar.Api.Features.Deals;

public static class DealsServiceCollectionExtensions
{
    /// <summary>Deals (with the hourly expiry job), admin deal views and Reports. Settings: "Deals" and "App".</summary>
    public static IServiceCollection AddDealsFeature(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DealOptions>()
            .Bind(configuration.GetSection(DealOptions.SectionName))
            .Validate(o => o.IsValid(), "Deals settings are invalid: MaxCounters 0-50, OfferLifetimeHours 1-720, MaxQuoteRequestsPerDay 1 or more, OutcomeReminderDays 1-365.")
            .ValidateOnStart();
        services.AddOptions<AppOptions>()
            .Bind(configuration.GetSection(AppOptions.SectionName))
            .Validate(o => Uri.TryCreate(o.WebBaseUrl, UriKind.Absolute, out _), "App:WebBaseUrl must be the web app's absolute URL (used in email links).")
            .ValidateOnStart();

        services.AddScoped<DealMapper>();
        services.AddScoped<DealNotifier>();
        services.AddScoped<DealExpiryService>();
        services.AddScoped<DealService>();
        services.AddScoped<AdminDealService>();
        services.AddHostedService<DealExpiryJob>();
        services.AddScoped<DealOutcomeReminderService>();
        services.AddHostedService<DealOutcomeReminderJob>();
        services.AddScoped<DealSummaryService>();

        services.AddScoped<ReportService>();
        return services;
    }
}
