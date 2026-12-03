using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace JodVyapar.Api.Common.RateLimiting;

public static class RateLimitPolicies
{
    /// <summary>Per-IP fixed window for every /auth endpoint. Limits come from RateLimiting:Auth.</summary>
    public const string Auth = "auth";

    /// <summary>Per-IP limit on deal writes (quote requests and offer actions), on top of the per-buyer daily cap.</summary>
    public const string DealWrites = "deal-writes";

    /// <summary>
    /// Per-IP limit on the public catalogue for visitors (RateLimiting:Public). Signed-in callers are not limited by IP,
    /// which is why UseRateLimiter runs after UseAuthentication.
    /// </summary>
    public const string Public = "public";
}

public static class RateLimitingExtensions
{
    /// <summary>
    /// Built-in ASP.NET Core rate limiter, partitioned by client IP. Behind a reverse proxy, add
    /// UseForwardedHeaders first or every client shares the proxy's IP.
    /// </summary>
    public static IServiceCollection AddAppRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                }

                var problemDetails = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problemDetails.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too many requests.",
                        Detail = "Please wait a minute and try again.",
                    },
                });
            };

            options.AddPolicy(RateLimitPolicies.Auth, httpContext => FixedWindowByIp(httpContext, "RateLimiting:Auth", 20));
            options.AddPolicy(RateLimitPolicies.DealWrites, httpContext => FixedWindowByIp(httpContext, "RateLimiting:DealWrites", 60));
            options.AddPolicy(RateLimitPolicies.Public, httpContext =>
                httpContext.User.Identity?.IsAuthenticated == true
                    ? RateLimitPartition.GetNoLimiter("signed-in")
                    : FixedWindowByIp(httpContext, "RateLimiting:Public", 60));
        });

        return services;
    }

    /// <summary>A fixed window per client IP. The limits are read when a partition is first created, so tests can override them.</summary>
    private static RateLimitPartition<string> FixedWindowByIp(HttpContext httpContext, string section, int defaultPermitLimit) =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ =>
            {
                var settings = httpContext.RequestServices.GetRequiredService<IConfiguration>().GetSection(section);
                return new FixedWindowRateLimiterOptions
                {
                    PermitLimit = settings.GetValue("PermitLimit", defaultPermitLimit),
                    Window = TimeSpan.FromSeconds(settings.GetValue("WindowSeconds", 60)),
                    QueueLimit = 0,
                };
            });
}
