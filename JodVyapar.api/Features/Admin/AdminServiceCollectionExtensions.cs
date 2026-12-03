namespace JodVyapar.Api.Features.Admin;

public static class AdminServiceCollectionExtensions
{
    /// <summary>The admin area: metrics, users, products, reports, categories, document verification and the audit log (deals live in Features/Deals).</summary>
    public static IServiceCollection AddAdminFeature(this IServiceCollection services)
    {
        services.AddScoped<AdminAuditWriter>();
        services.AddScoped<AdminMetricsService>();
        services.AddScoped<AdminUserService>();
        services.AddScoped<AdminProductService>();
        services.AddScoped<AdminReportService>();
        services.AddScoped<AdminCategoryService>();
        services.AddScoped<AdminVerificationService>();
        return services;
    }
}
