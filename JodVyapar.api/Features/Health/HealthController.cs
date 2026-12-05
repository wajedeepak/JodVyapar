using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Storage;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Health;

/// <summary>Liveness: the process answers. Nothing else is checked.</summary>
public sealed record HealthResponse(string Status);

/// <summary>Readiness: each dependency is "Ok" or "Failed" (never why: no paths, server names or errors).</summary>
public sealed record ReadinessResponse(string Status, string Database, string FileStorage, string PrivateFileStorage);

/// <summary>
/// For uptime checks and the deployment smoke test. Anonymous and minimal. GET health: is the API up (no database
/// call, so it stays cheap for a frequent monitor). GET health/ready: can it reach the database and write to both
/// storage folders; 503 when anything fails (the details go to the log).
/// </summary>
[ApiController]
[AllowAnonymous]
[Route(ApiRoutes.Prefix + "/health")]
public sealed class HealthController(
    AppDbContext db,
    IOptions<FileStorageOptions> fileStorage,
    IOptions<PrivateFileStorageOptions> privateFileStorage,
    IHostEnvironment environment,
    ILogger<HealthController> logger) : ControllerBase
{
    public const string CheckOk = "Ok";
    public const string CheckFailed = "Failed";

    [HttpGet]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status200OK)]
    public ActionResult<HealthResponse> Live() => new HealthResponse("Healthy");

    [HttpGet("ready")]
    [ProducesResponseType<ReadinessResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ReadinessResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ReadinessResponse>> Ready(CancellationToken cancellationToken)
    {
        var database = await CanConnectAsync(cancellationToken);
        var files = CanWrite("FileStorage", LocalDiskFileStorage.ResolveRoot(fileStorage.Value, environment.ContentRootPath));
        var privateFiles = CanWrite("PrivateFileStorage", LocalDiskPrivateFileStorage.ResolveRoot(privateFileStorage.Value, environment.ContentRootPath));

        var ready = database && files && privateFiles;
        var response = new ReadinessResponse(ready ? "Healthy" : "Unhealthy", database ? CheckOk : CheckFailed, files ? CheckOk : CheckFailed, privateFiles ? CheckOk : CheckFailed);
        return ready ? Ok(response) : StatusCode(StatusCodes.Status503ServiceUnavailable, response);
    }

    private async Task<bool> CanConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await db.Database.CanConnectAsync(cancellationToken))
            {
                return true;
            }

            logger.LogWarning("Readiness: the database can't be reached");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Readiness: the database check failed");
        }

        return false;
    }

    /// <summary>Creates the folder if needed, then writes and deletes a small file.</summary>
    private bool CanWrite(string name, string? root)
    {
        if (root is null)
        {
            logger.LogWarning("Readiness: {Storage} has no folder configured", name);
            return false;
        }

        try
        {
            Directory.CreateDirectory(root);
            var probe = Path.Combine(root, $".ready-{Guid.NewGuid():N}.tmp");
            System.IO.File.WriteAllText(probe, "ok");
            System.IO.File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Readiness: {Storage} folder is not writable", name);
            return false;
        }
    }
}
