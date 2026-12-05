using System.Net;
using System.Text.Json;
using JodVyapar.Api.Common;
using JodVyapar.Api.Features.Catalog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests;

/// <summary>Pilot hardening: security headers, request ids, deny-by-default, real client IP behind a proxy, startup check.</summary>
[Collection(ApiCollection.Name)]
public sealed class HardeningTests(ApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task EveryResponse_HasTheSecurityHeaders_AndARequestId_ErrorsToo()
    {
        foreach (var url in new[] { "/api/v1/health", "/api/v1/does-not-exist" })
        {
            var response = await _client.GetAsync(url);

            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
            Assert.False(string.IsNullOrWhiteSpace(response.Headers.GetValues("X-Request-Id").Single()));
        }
    }

    [Fact]
    public async Task ErrorResponses_CarryTheRequestId_UsersCanQuote()
    {
        var response = await _client.PostAsync("/api/v1/auth/login", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(response.Headers.GetValues("X-Request-Id").Single(), body.RootElement.GetProperty("requestId").GetString());
    }

    [Fact]
    public async Task AnEndpointWithoutAuthorizeAttributes_StillNeedsASignedInUser()
    {
        var user = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Buyer"]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/v1/test-probe/unmarked")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TestAccounts.SendAsync(_client, HttpMethod.Get, "/api/v1/test-probe/unmarked", user.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task RateLimits_UseTheClientIp_FromATrustedProxy()
    {
        await using var proxied = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimiting:Public:PermitLimit", "2");
            // The test server has no remote address; act as if the request came from a proxy on this machine (trusted).
            b.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new RemoteAddressFilter(IPAddress.Loopback)));
        });
        var client = proxied.CreateClient();

        Task<HttpResponseMessage> FromAsync(string clientIp)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/public/categories");
            request.Headers.Add("X-Forwarded-For", clientIp);
            return client.SendAsync(request);
        }

        Assert.Equal(HttpStatusCode.OK, (await FromAsync("203.0.113.10")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await FromAsync("203.0.113.10")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await FromAsync("203.0.113.10")).StatusCode);

        // Another client behind the same proxy has its own allowance.
        Assert.Equal(HttpStatusCode.OK, (await FromAsync("203.0.113.20")).StatusCode);
    }

    [Fact]
    public async Task ForwardedHeaders_FromAnUntrustedAddress_AreIgnored()
    {
        await using var direct = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimiting:Public:PermitLimit", "1");
            b.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new RemoteAddressFilter(IPAddress.Parse("198.51.100.7"))));
        });
        var client = direct.CreateClient();

        Task<HttpResponseMessage> SpoofAsync(string clientIp)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/public/categories");
            request.Headers.Add("X-Forwarded-For", clientIp);
            return client.SendAsync(request);
        }

        // A client can't dodge the limit by making up X-Forwarded-For: it is counted by its own address.
        Assert.Equal(HttpStatusCode.OK, (await SpoofAsync("203.0.113.30")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SpoofAsync("203.0.113.31")).StatusCode);
    }

    [Fact]
    public async Task Media_NeverReadsAStoredPathOutsideTheStorageFolder()
    {
        var seller = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Seller"]);
        var product = await CreateProductAsync(_client, seller.AccessToken);
        var imageId = Guid.NewGuid();
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "jv-outside.txt"), "secret");
        await factory.WithDbAsync(async db =>
        {
            db.Set<ProductImage>().Add(new ProductImage { Id = imageId, ProductId = product.Id, StoragePath = "..\\..\\jv-outside.txt", ContentType = "image/png" });
            await db.SaveChangesAsync();
        });

        var response = await _client.GetAsync($"/api/v1/media/product-images/{imageId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("secret", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnderAnIisApplicationAtApi_TheFullPathStillRoutes()
    {
        // IIS hosting the API as the /api application: PathBase "/api", Path "/v1/health".
        await using var subApp = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton<IStartupFilter>(new PathBaseFilter("/api"))));

        var response = await subApp.CreateClient().GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---------- Startup check (pure) ----------

    private static readonly Dictionary<string, string?> GoodSettings = new()
    {
        ["ConnectionStrings:Default"] = "Server=db;Database=JodVyapar;User Id=jodvyapar_app;Password=x;",
        ["Jwt:Key"] = new string('k', 48),
        ["Otp:HmacKey"] = new string('h', 48),
        ["Email:Provider"] = "Smtp",
        ["Email:Smtp:Host"] = "smtp.example.com",
        ["Email:Smtp:Username"] = "support@example.com",
        ["Email:Smtp:Password"] = "p",
        ["Email:Smtp:FromAddress"] = "support@example.com",
        ["App:WebBaseUrl"] = "https://jodvyapar.com",
        ["Cors:AllowedOrigins:0"] = "https://jodvyapar.com",
        ["FileStorage:RootPath"] = @"D:\JodVyapar\uploads",
        ["PrivateFileStorage:RootPath"] = @"D:\JodVyapar\private",
    };

    private static IReadOnlyList<string> Problems(Action<Dictionary<string, string?>>? change = null)
    {
        var settings = new Dictionary<string, string?>(GoodSettings);
        change?.Invoke(settings);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return ProductionConfigurationCheck.Problems(configuration, @"C:\inetpub\jodvyapar\api");
    }

    [Fact]
    public void StartupCheck_PassesAComplete_ProductionConfiguration()
    {
        Assert.Empty(Problems());
    }

    [Fact]
    public void StartupCheck_ListsEveryMissingOrPlaceholderSetting_WithoutValues()
    {
        var problems = Problems(s =>
        {
            s["ConnectionStrings:Default"] = AppConfigurationExtensions.SecretPlaceholder;
            s["Jwt:Key"] = "short-key";
            s.Remove("Email:Smtp:Password");
            s["Cors:AllowedOrigins:0"] = "http://localhost:4200";
            s["FileStorage:RootPath"] = "";
            s["PrivateFileStorage:RootPath"] = @"C:\inetpub\jodvyapar\api";
            s["Email:Provider"] = "Log";
        });

        Assert.Contains("ConnectionStrings:Default: not set.", problems);
        Assert.Contains($"Jwt:Key: must be at least {ProductionConfigurationCheck.MinimumKeyLength} characters.", problems);
        Assert.Contains("Email:Smtp:Password: not set.", problems);
        Assert.Contains("Cors:AllowedOrigins: must be an https:// address.", problems);
        Assert.Contains(problems, p => p.StartsWith("FileStorage:RootPath: not set", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("PrivateFileStorage:RootPath: must not be the API folder", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("Email:Provider", StringComparison.Ordinal));
        Assert.DoesNotContain(problems, p => p.Contains("short-key", StringComparison.Ordinal));
    }

    [Fact]
    public void StartupCheck_RefusesLocalhostAndTheSameFolderTwice()
    {
        var problems = Problems(s =>
        {
            s["App:WebBaseUrl"] = "https://localhost:4200";
            s["PrivateFileStorage:RootPath"] = @"D:\JodVyapar\uploads";
        });

        Assert.Contains("App:WebBaseUrl: must not be localhost.", problems);
        Assert.Contains("PrivateFileStorage:RootPath: must be a different folder from FileStorage:RootPath (and not inside it).", problems);
    }

    [Fact]
    public void StartupCheck_AllowsAppDataInsideTheApiFolder_ForSharedHosting()
    {
        Assert.Empty(Problems(s =>
        {
            s["FileStorage:RootPath"] = "app_Data/uploads";
            s["PrivateFileStorage:RootPath"] = @"App_Data\private";
        }));

        // ...but not one folder inside the other.
        Assert.Contains(
            "PrivateFileStorage:RootPath: must be a different folder from FileStorage:RootPath (and not inside it).",
            Problems(s =>
            {
                s["FileStorage:RootPath"] = "App_Data/uploads";
                s["PrivateFileStorage:RootPath"] = "App_Data/uploads/private";
            }));
    }

    /// <summary>Splits the path the way IIS does for an application at <paramref name="pathBase"/>.</summary>
    private sealed class PathBaseFilter(string pathBase) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UsePathBase(pathBase);
            next(app);
        };
    }

    private sealed class RemoteAddressFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware();
            });
            next(app);
        };
    }
}
