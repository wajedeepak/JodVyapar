using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog.Context;

namespace JodVyapar.Api.Common.Web;

/// <summary>
/// Trusted reverse proxies ("ReverseProxy" in appsettings). Only these may set X-Forwarded-For / X-Forwarded-Proto, so
/// the client IP (rate limits, logs) and the scheme (HTTPS redirect, HSTS) are right behind a proxy and can't be faked.
/// IIS in-process hosting already passes the real client IP; this is for a proxy in front (ARR, a load balancer, Azure
/// Front Door). Loopback is always trusted.
/// </summary>
public sealed class ReverseProxyOptions
{
    public const string SectionName = "ReverseProxy";

    /// <summary>Proxy IP addresses, e.g. "10.0.0.4".</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>Proxy networks in CIDR form, e.g. "10.0.0.0/24".</summary>
    public string[] KnownNetworks { get; set; } = [];

    /// <summary>How many proxies in a row to read through (1 = only the nearest).</summary>
    public int ForwardLimit { get; set; } = 1;
}

public static class WebHardening
{
    public const string RequestIdHeader = "X-Request-Id";

    /// <summary>Forwarded headers from the configured proxies only; RequestId on every ProblemDetails.</summary>
    public static IServiceCollection AddWebHardening(this IServiceCollection services, IConfiguration configuration)
    {
        var proxy = configuration.GetSection(ReverseProxyOptions.SectionName).Get<ReverseProxyOptions>() ?? new ReverseProxyOptions();
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = proxy.ForwardLimit;
            foreach (var address in proxy.KnownProxies)
            {
                options.KnownProxies.Add(IPAddress.Parse(address));
            }

            foreach (var network in proxy.KnownNetworks)
            {
                var parts = network.Split('/');
                options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse(parts[0]), int.Parse(parts[1])));
            }
        });

        // Users can quote this id; it is on every log line of the request too.
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions["requestId"] = context.HttpContext.TraceIdentifier);
        return services;
    }

    /// <summary>
    /// Routes are the full public URL (/api/v1/...). When IIS hosts the API as an application at /api, it hands the app
    /// PathBase "/api" and Path "/v1/..."; put them back together so routing, links and logs see the URL the client used.
    /// Run before routing.
    /// </summary>
    public static IApplicationBuilder UseFullRequestPath(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.Request.PathBase.HasValue)
            {
                context.Request.Path = context.Request.PathBase.Add(context.Request.Path);
                context.Request.PathBase = PathString.Empty;
            }

            return next();
        });

    /// <summary>
    /// The request id as a response header and a log property (RequestId), and the basic security headers:
    /// nosniff, no framing, and a referrer policy that never sends paths to other sites. No Content Security Policy yet.
    /// </summary>
    public static IApplicationBuilder UseRequestIdAndSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            // When the response starts, so the exception handler (which clears headers) can't drop them.
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers[RequestIdHeader] = context.TraceIdentifier;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                return Task.CompletedTask;
            });

            using (LogContext.PushProperty("RequestId", context.TraceIdentifier))
            {
                await next();
            }
        });
}
