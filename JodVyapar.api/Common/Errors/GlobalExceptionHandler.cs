using JodVyapar.Api.Features.Identity;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace JodVyapar.Api.Common.Errors;

/// <summary>Turns any unhandled exception into an RFC 7807 ProblemDetails response.</summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment,
    Microsoft.Extensions.Options.IOptions<AppOptions> appOptions,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is AccountSuspendedException)
        {
            httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;
            var suspended = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Account suspended.",
                Detail = AccountSuspendedException.MessageWithContact(appOptions.Value.SupportEmail),
            };
            suspended.Extensions["code"] = AccountSuspendedException.Code;
            return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = suspended });
        }

        // The browser went away (page closed, navigation, request cancelled): not a server error, and nobody reads the reply.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation("Client closed the request {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var (status, title) = exception switch
        {
            BadHttpRequestException => (StatusCodes.Status400BadRequest, "The request was invalid."),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred."),
        };

        if (status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning(exception, "Bad request for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = status;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            // Development only: in production the response has a generic title and the requestId, never the
            // exception's message or stack (those go to the log).
            Exception = environment.IsDevelopment() ? exception : null,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = environment.IsDevelopment() ? exception.Message : null,
            },
        });
    }
}
