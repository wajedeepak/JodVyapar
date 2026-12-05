using System.Net;
using System.Net.Http.Json;
using JodVyapar.Api.Features.Health;
using Microsoft.AspNetCore.Hosting;

namespace JodVyapar.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class HealthTests(ApiFactory factory)
{
    [Fact]
    public async Task Health_IsLiveness_Only()
    {
        var response = await factory.CreateClient().GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", (await response.Content.ReadFromJsonAsync<HealthResponse>())!.Status);
    }

    [Fact]
    public async Task Ready_ChecksTheDatabaseAndBothStorageFolders_WithoutDetails()
    {
        var response = await factory.CreateClient().GetAsync("/api/v1/health/ready");
        var json = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<ReadinessResponse>())!;
        Assert.Equal(new ReadinessResponse("Healthy", "Ok", "Ok", "Ok"), body);
        Assert.DoesNotContain(factory.UploadRoot.Replace("\\", "\\\\"), json);
        Assert.DoesNotContain("localdb", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Ready_Is503_WhenStorageCantBeWritten()
    {
        // A file where the folder should be: the folder can't be created.
        var blocker = Path.Combine(factory.UploadRoot, $"blocker-{Guid.NewGuid():N}");
        Directory.CreateDirectory(factory.UploadRoot);
        await File.WriteAllTextAsync(blocker, "x");
        await using var broken = factory.WithWebHostBuilder(b => b.UseSetting("FileStorage:RootPath", blocker));

        var response = await broken.CreateClient().GetAsync("/api/v1/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(new ReadinessResponse("Unhealthy", "Ok", "Failed", "Ok"), await response.Content.ReadFromJsonAsync<ReadinessResponse>());
    }

    [Fact]
    public async Task UnknownRoute_ReturnsProblemDetails()
    {
        var response = await factory.CreateClient().GetAsync("/api/v1/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
