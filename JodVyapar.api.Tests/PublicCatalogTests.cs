using System.Net;
using System.Net.Http.Json;
using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests;

/// <summary>
/// The public catalogue (/api/v1/public/...): open to visitors, anonymous sellers, only public products, own products
/// left out when signed in, visitor responses cached, visitors rate limited by IP. The shared factory turns the cache
/// off and raises the limit; the cache and limit tests use their own host with the real settings.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PublicCatalogTests(ApiFactory factory)
{
    private const string Public = "/api/v1/public";

    private readonly HttpClient _client = factory.CreateClient();

    private static readonly string[] IdentityFields = ["userid", "selleruserid", "fullname", "companyname", "email", "mobile", "gstin"];

    private Task<AuthResponse> RegisterAsync(params string[] roles) =>
        TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), roles);

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string? token = null) =>
        TestAccounts.SendAsync(client, HttpMethod.Get, url, token);

    private static async Task<T> GetOkAsync<T>(HttpClient client, string url, string? token = null)
    {
        var response = await GetAsync(client, url, token);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private Task<T> GetOkAsync<T>(string url, string? token = null) => GetOkAsync<T>(_client, url, token);

    /// <summary>A keyword no other test uses (letters only, see SearchTests).</summary>
    private static string Tag() => "pub" + string.Concat(Guid.NewGuid().ToString("N")[..12].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));

    private static object Quote(Guid productId) => new
    {
        productId,
        quantity = 100m,
        targetPrice = 120m,
        quality = "Grade A",
        note = (string?)null,
        deliveryStateId = SeedIds.For("state:MH"),
        deliveryCityId = SeedIds.For("city:MH:Pune"),
        neededBy = (string?)null,
    };

    private async Task<HashSet<Guid>> SearchIdsAsync(string tag, string? token = null, HttpClient? client = null) =>
        (await GetOkAsync<PublicSearchResultDto>(client ?? _client, $"{Public}/search/products?q={tag}", token)).Items.Select(i => i.Id).ToHashSet();

    // ---------- Anonymity ----------

    [Fact]
    public async Task EveryPublicEndpoint_IsOpenToVisitors_AndNeverIdentifiesTheSeller()
    {
        var tag = Tag();
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var updated = await TestAccounts.SendAsync(_client, HttpMethod.Put, "/api/v1/profile/me", seller.AccessToken, new
        {
            fullName = "Meera Kulkarni",
            companyName = "Kulkarni Agro Exports",
            mobile = "9822012345",
            stateId = SeedIds.For("state:MH"),
            cityId = SeedIds.For("city:MH:Pune"),
            gstin = "27KLMNO1234F1Z5",
            about = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag]));
        Assert.Equal(HttpStatusCode.Created, (await TestAccounts.SendAsync(_client, HttpMethod.Post, "/api/v1/deals", buyer.AccessToken, Quote(product.Id))).StatusCode);

        var productUrls = new[]
        {
            $"{Public}/products/trending",
            $"{Public}/products/recent",
            $"{Public}/search/products?q={tag}",
            $"{Public}/search/products",
            $"{Public}/products/{product.Id}",
        };
        var categoryUrls = new[] { $"{Public}/categories", $"{Public}/categories/popular" };

        foreach (var url in productUrls.Concat(categoryUrls))
        {
            var response = await GetAsync(_client, url);
            var json = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {json}");

            var names = TestJson.PropertyNames(json);
            foreach (var field in IdentityFields.Concat(productUrls.Contains(url) ? ["name", "match", "score"] : []))
            {
                Assert.False(names.Contains(field), $"{url} has the field '{field}'");
            }

            Assert.DoesNotContain(seller.User.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Meera Kulkarni", json);
            Assert.DoesNotContain("Kulkarni Agro", json);
            Assert.DoesNotContain(seller.User.Email, json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("9822012345", json);
            Assert.DoesNotContain("27KLMNO1234F1Z5", json, StringComparison.OrdinalIgnoreCase);
        }

        // The product itself is there, with the anonymous seller summary a buyer sees.
        var recent = await GetOkAsync<List<PublicProductCardDto>>($"{Public}/products/recent");
        var card = Assert.Single(recent, c => c.Id == product.Id);
        Assert.Equal("Pune", card.Seller.CityName);
        Assert.True(card.Seller.HasGstin);
        var detail = await GetOkAsync<ProductDetailDto>($"{Public}/products/{product.Id}");
        Assert.False(detail.IsOwn);
        Assert.Equal("Pune", detail.Seller.CityName);
    }

    // ---------- What is public ----------

    [Fact]
    public async Task OnlyPublicProducts_AreShown_NotHiddenPausedDeletedOrFromSuspendedDeletedOrUnverifiedOwners()
    {
        var tag = Tag();
        async Task<(Guid ProductId, Guid OwnerId, string Token)> NewAsync()
        {
            var owner = await RegisterAsync("Seller");
            var product = await CreateProductAsync(_client, owner.AccessToken, Product(keywords: [tag]));
            return (product.Id, owner.User.Id, owner.AccessToken);
        }

        var visible = await NewAsync();
        var hidden = await NewAsync();
        var paused = await NewAsync();
        var deleted = await NewAsync();
        var suspendedOwner = await NewAsync();
        var deletedOwner = await NewAsync();
        var unverifiedOwner = await NewAsync();

        Assert.Equal(HttpStatusCode.OK, (await TestAccounts.SendAsync(_client, HttpMethod.Post, $"{Products}/{paused.ProductId}/pause", paused.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await TestAccounts.SendAsync(_client, HttpMethod.Delete, $"{Products}/{deleted.ProductId}", deleted.Token)).StatusCode);
        await factory.WithDbAsync(async db =>
        {
            await db.Set<Api.Features.Catalog.Product>().Where(p => p.Id == hidden.ProductId).ExecuteUpdateAsync(s => s.SetProperty(p => p.HiddenAt, DateTime.UtcNow));
            await db.Users.Where(u => u.Id == suspendedOwner.OwnerId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsSuspended, true));
            await db.Users.Where(u => u.Id == deletedOwner.OwnerId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDeleted, true));
            await db.Users.Where(u => u.Id == unverifiedOwner.OwnerId).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, false));
        });

        Assert.Equal([visible.ProductId], await SearchIdsAsync(tag));

        var recent = (await GetOkAsync<List<PublicProductCardDto>>($"{Public}/products/recent")).Select(c => c.Id).ToList();
        var trending = (await GetOkAsync<List<PublicProductCardDto>>($"{Public}/products/trending")).Select(c => c.Id).ToList();
        var browse = (await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products?pageSize=50")).Items.Select(c => c.Id).ToList();
        Assert.Contains(visible.ProductId, recent);
        Assert.Contains(visible.ProductId, browse);

        foreach (var excluded in new[] { hidden, paused, deleted, suspendedOwner, deletedOwner, unverifiedOwner })
        {
            Assert.DoesNotContain(excluded.ProductId, recent);
            Assert.DoesNotContain(excluded.ProductId, trending);
            Assert.DoesNotContain(excluded.ProductId, browse);
            Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(_client, $"{Public}/products/{excluded.ProductId}")).StatusCode);
        }
    }

    [Fact]
    public async Task OwnProducts_AreLeftOut_OnlyWhenSignedIn()
    {
        var tag = Tag();
        var seller = await RegisterAsync("Buyer", "Seller");
        var other = await RegisterAsync("Seller");
        var mine = await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag]));
        var theirs = await CreateProductAsync(_client, other.AccessToken, Product(keywords: [tag]));

        Assert.True((await SearchIdsAsync(tag)).SetEquals([mine.Id, theirs.Id]));
        Assert.Equal([theirs.Id], await SearchIdsAsync(tag, seller.AccessToken));
        Assert.Equal([mine.Id], await SearchIdsAsync(tag, other.AccessToken));

        var recentSignedIn = (await GetOkAsync<List<PublicProductCardDto>>($"{Public}/products/recent", seller.AccessToken)).Select(c => c.Id).ToList();
        var recentVisitor = (await GetOkAsync<List<PublicProductCardDto>>($"{Public}/products/recent")).Select(c => c.Id).ToList();
        Assert.DoesNotContain(mine.Id, recentSignedIn);
        Assert.Contains(theirs.Id, recentSignedIn);
        Assert.Contains(mine.Id, recentVisitor);

        var own = await GetOkAsync<ProductDetailDto>($"{Public}/products/{mine.Id}", seller.AccessToken);
        Assert.True(own.IsOwn);
    }

    // ---------- Browse search ----------

    [Fact]
    public async Task Search_UsesTheBuyerFilters_SortsByRelevanceOrNewest_AndAnEmptySearchListsTheNewest()
    {
        var tag = Tag();
        var seller = await RegisterAsync("Seller");
        var older = await CreateProductAsync(_client, seller.AccessToken, Product(title: $"Basmati rice {tag}", category: "category:grains-pulses", keywords: [tag]));
        var newer = await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag], state: "GJ", city: "Surat"));

        var newest = await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products?q={tag}&sort=newest");
        Assert.Equal([newer.Id, older.Id], newest.Items.Select(i => i.Id));
        Assert.Equal(2, newest.TotalCount);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(_client, $"{Public}/search/products?q={tag}&sort=relevance")).StatusCode);

        var inGujarat = await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products?q={tag}&stateId={SeedIds.For("state:GJ")}");
        Assert.Equal([newer.Id], inGujarat.Items.Select(i => i.Id));

        var grains = await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products?q={tag}&categoryId={SeedIds.For("category:grains-pulses")}");
        Assert.Equal([older.Id], grains.Items.Select(i => i.Id));

        var perLitre = await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products?q={tag}&priceUnitId={SeedIds.For("unit:litre")}");
        Assert.Empty(perLitre.Items);
        Assert.Equal(2, perLitre.HiddenByUnitCount);

        // Empty: the newest public products, paged.
        var browse = await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products?pageSize=2");
        Assert.Equal(2, browse.Items.Count);
        Assert.True(browse.TotalCount >= 2);
        Assert.Equal(newer.Id, browse.Items[0].Id);

        await AssertFieldErrorAsync(await GetAsync(_client, $"{Public}/search/products?pageSize=51"), "pageSize");
        await AssertFieldErrorAsync(await GetAsync(_client, $"{Public}/search/products?sort=cheapest"), "sort");
        await AssertFieldErrorAsync(await GetAsync(_client, $"{Public}/search/products?q=x&categoryId={Guid.NewGuid()}"), "categoryId");
    }

    [Fact]
    public async Task Search_ByAVisitor_IsLoggedWithoutAnActor_AndAnEmptyBrowseIsNotLogged()
    {
        var tag = Tag();

        await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products?q={tag}");
        await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products?q={tag}&page=2");
        var before = await CountSearchEventsAsync();
        await GetOkAsync<PublicSearchResultDto>($"{Public}/search/products");

        var events = await factory.WithDbResultAsync(db => db.Set<ActivityEvent>()
            .Where(e => e.EventType == ActivityEventTypes.SearchPerformed && e.Metadata!.Contains(tag))
            .ToListAsync());
        var logged = Assert.Single(events);
        Assert.Null(logged.ActorUserId);
        Assert.Equal(ActivityTargetTypes.Search, logged.TargetType);
        Assert.Equal(Guid.Empty, logged.TargetId);
        Assert.Equal(before, await CountSearchEventsAsync());
    }

    private Task<int> CountSearchEventsAsync() =>
        factory.WithDbResultAsync(db => db.Set<ActivityEvent>().CountAsync(e => e.EventType == ActivityEventTypes.SearchPerformed));

    // ---------- Lists ----------

    [Fact]
    public async Task Trending_PutsRequestedProductsFirst_AndTheListsStayWithinTheirLimits()
    {
        var seller = await RegisterAsync("Seller");
        var requested = await CreateProductAsync(_client, seller.AccessToken);
        foreach (var _ in Enumerable.Range(0, 3))
        {
            var buyer = await RegisterAsync("Buyer");
            Assert.Equal(HttpStatusCode.Created, (await TestAccounts.SendAsync(_client, HttpMethod.Post, "/api/v1/deals", buyer.AccessToken, Quote(requested.Id))).StatusCode);
        }

        var quiet = await CreateProductAsync(_client, seller.AccessToken);

        var trending = (await GetOkAsync<List<PublicProductCardDto>>($"{Public}/products/trending")).Select(c => c.Id).ToList();
        Assert.Contains(requested.Id, trending);
        Assert.True(trending.Count <= PublicCatalogService.MaxProducts);
        if (trending.Contains(quiet.Id))
        {
            Assert.True(trending.IndexOf(requested.Id) < trending.IndexOf(quiet.Id), "A requested product comes before a newer one without requests.");
        }

        var recent = await GetOkAsync<List<PublicProductCardDto>>($"{Public}/products/recent");
        Assert.True(recent.Count <= PublicCatalogService.MaxProducts);
        Assert.Equal(quiet.Id, recent[0].Id);

        // Popular: subcategories with products only, at most 8; the requested product's subcategory is among them.
        var popular = await GetOkAsync<List<PopularCategoryDto>>($"{Public}/categories/popular");
        Assert.InRange(popular.Count, 1, PublicCatalogService.MaxPopularCategories);
        Assert.All(popular, c => Assert.True(c.ProductCount > 0));
        Assert.Contains(popular, c => c.Id == SeedIds.For("category:fabrics"));
        Assert.Equal(popular.Count, popular.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public async Task Categories_AreTheIndustries_WithProductCounts_ZeroIncluded()
    {
        var categories = await GetOkAsync<List<PublicCategoryDto>>($"{Public}/categories");

        // Other tests may add categories (admin), so check the seeded industries are all there.
        Assert.Superset(
            new HashSet<string> { "textiles", "agriculture", "electronics", "machinery", "chemicals", "packaging", "food-beverage", "construction-materials" },
            categories.Select(c => c.Slug).ToHashSet());
        Assert.All(categories, c => Assert.True(c.ProductCount >= 0));

        var seller = await RegisterAsync("Seller");
        var before = categories.Single(c => c.Slug == "textiles").ProductCount;
        await CreateProductAsync(_client, seller.AccessToken);
        var after = (await GetOkAsync<List<PublicCategoryDto>>($"{Public}/categories")).Single(c => c.Slug == "textiles").ProductCount;
        Assert.Equal(before + 1, after);
    }

    [Fact]
    public void Ranking_PutsActivityFirst_AndFallsBackWhenThereIsLittleOrNone()
    {
        Guid[] ids = [.. Enumerable.Range(0, 6).Select(_ => Guid.NewGuid())];
        var fallback = ids.ToList();

        // No activity: the fallback order, cut to the maximum.
        Assert.Equal(ids[..4], PublicRanking.WithFallback([], fallback, 4));

        // Some activity: most hits first, ties in fallback order, zero hits ignored, then the fallback without repeats.
        var ranked = PublicRanking.WithFallback([(ids[4], 2), (ids[2], 5), (ids[5], 2), (ids[1], 0), (ids[4], 1)], fallback, 5);
        Assert.Equal([ids[2], ids[4], ids[5], ids[0], ids[1]], ranked);

        // More activity than room.
        Assert.Equal([ids[3], ids[0]], PublicRanking.WithFallback([(ids[3], 9), (ids[0], 8), (ids[1], 7)], fallback, 2));
    }

    // ---------- Caching and rate limiting ----------

    [Fact]
    public async Task VisitorResponses_AreCached_SignedInResponsesAreNot()
    {
        await using var cached = factory.WithWebHostBuilder(b => b.UseSetting("PublicCatalog:CacheSeconds", "300"));
        var client = cached.CreateClient();
        var tag = Tag();
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var first = await CreateProductAsync(client, seller.AccessToken, Product(keywords: [tag]));

        Assert.Equal([first.Id], await SearchIdsAsync(tag, client: client));
        Assert.Equal([first.Id], await SearchIdsAsync(tag, buyer.AccessToken, client));
        var detail = await GetOkAsync<ProductDetailDto>(client, $"{Public}/products/{first.Id}");

        var second = await CreateProductAsync(client, seller.AccessToken, Product(keywords: [tag]));
        await TestAccounts.SendAsync(client, HttpMethod.Post, $"{Products}/{first.Id}/pause", seller.AccessToken);

        // The visitor gets the cached answers; the signed-in buyer sees the change at once.
        Assert.Equal([first.Id], await SearchIdsAsync(tag, client: client));
        Assert.Equal(detail.Product.Id, (await GetOkAsync<ProductDetailDto>(client, $"{Public}/products/{first.Id}")).Product.Id);
        Assert.Equal([second.Id], await SearchIdsAsync(tag, buyer.AccessToken, client));

        // Different queries are cached apart.
        Assert.Equal([second.Id], (await GetOkAsync<PublicSearchResultDto>(client, $"{Public}/search/products?q={tag}&sort=newest")).Items.Select(i => i.Id));
    }

    [Fact]
    public async Task Visitors_AreRateLimitedByIp_SignedInUsersAreNot()
    {
        await using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Public:PermitLimit", "2"));
        var client = limited.CreateClient();
        var buyer = await RegisterAsync("Buyer");

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, $"{Public}/categories")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, $"{Public}/products/recent")).StatusCode);
        var third = await GetAsync(client, $"{Public}/products/trending");
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal("application/problem+json", third.Content.Headers.ContentType?.MediaType);

        foreach (var _ in Enumerable.Range(0, 4))
        {
            Assert.Equal(HttpStatusCode.OK, (await GetAsync(client, $"{Public}/products/recent", buyer.AccessToken)).StatusCode);
        }
    }
}
