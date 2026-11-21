using System.Net;
using System.Net.Http.Json;
using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using Microsoft.EntityFrameworkCore;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests;

/// <summary>
/// GET /search/products, GET /products/{id}/public and POST /activity/match-opened, plus proof that the
/// removed requirement, matches and public-profile routes are gone. The test database is shared, so each
/// test tags its products with a unique keyword and searches for it.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SearchTests(ApiFactory factory)
{
    private const string SearchProducts = "/api/v1/search/products";

    private readonly HttpClient _client = factory.CreateClient();

    private Task<AuthResponse> RegisterAsync(params string[] roles) =>
        TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), roles);

    private Task<HttpResponseMessage> GetAsync(string url, string? token) =>
        TestAccounts.SendAsync(_client, HttpMethod.Get, url, token);

    private async Task<T> GetOkAsync<T>(string url, string token)
    {
        var response = await GetAsync(url, token);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>
    /// A keyword no other test uses. Letters only: it survives normalization, and a run of 10 digits would be
    /// rejected as a phone number by the contact-details filter.
    /// </summary>
    private static string Tag() => "tag" + string.Concat(Guid.NewGuid().ToString("N")[..12].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));

    private static string State(string code) => SeedIds.For($"state:{code}").ToString();

    private static string City(string state, string city) => SeedIds.For($"city:{state}:{city}").ToString();

    // ---------- Roles ----------

    [Fact]
    public async Task SearchProducts_NeedsBuyerRole_SellersGet403()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var both = await RegisterAsync("Buyer", "Seller");

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(SearchProducts, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync($"{SearchProducts}?q=cotton", seller.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{SearchProducts}?q=cotton", buyer.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{SearchProducts}?q=cotton", both.AccessToken)).StatusCode);
    }

    // ---------- Removed routes ----------

    [Theory]
    [InlineData("GET", "/api/v1/requirements/mine")]
    [InlineData("POST", "/api/v1/requirements")]
    [InlineData("GET", "/api/v1/requirements/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/v1/requirements/00000000-0000-0000-0000-000000000001/public")]
    [InlineData("GET", "/api/v1/requirements/00000000-0000-0000-0000-000000000001/matches")]
    [InlineData("GET", "/api/v1/search/requirements")]
    [InlineData("GET", "/api/v1/products/00000000-0000-0000-0000-000000000001/matches")]
    [InlineData("GET", "/api/v1/matches/top?as=Buyer")]
    [InlineData("GET", "/api/v1/profile/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/v1/profile/00000000-0000-0000-0000-000000000001/products")]
    [InlineData("GET", "/api/v1/profile/00000000-0000-0000-0000-000000000001/requirements")]
    public async Task RemovedRoutes_Return404(string method, string url)
    {
        var user = await RegisterAsync("Buyer", "Seller");

        var response = await TestAccounts.SendAsync(_client, new HttpMethod(method), url, user.AccessToken, method == "GET" ? null : new { });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- Anonymity ----------

    [Fact]
    public async Task SearchAndProductPage_NeverIdentifyTheSeller()
    {
        var tag = Tag();
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var updated = await TestAccounts.SendAsync(_client, HttpMethod.Put, "/api/v1/profile/me", seller.AccessToken, new
        {
            fullName = "Asha Patel",
            companyName = "Patel Textiles Pvt Ltd",
            mobile = "9876543210",
            stateId = SeedIds.For("state:MH"),
            cityId = SeedIds.For("city:MH:Pune"),
            gstin = "27ABCDE1234F1Z5",
            about = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag]));

        foreach (var url in new[] { $"{SearchProducts}?q={tag}", $"{Products}/{product.Id}/public" })
        {
            var response = await GetAsync(url, buyer.AccessToken);
            var json = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(product.Id.ToString(), json);

            // No identity field at any depth...
            var names = TestJson.PropertyNames(json);
            foreach (var field in new[] { "userid", "selleruserid", "fullname", "name", "companyname", "email", "mobile", "gstin" })
            {
                Assert.DoesNotContain(field, names);
            }

            // ...and no identity value anywhere.
            Assert.DoesNotContain(seller.User.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Asha Patel", json);
            Assert.DoesNotContain("Patel Textiles", json);
            Assert.DoesNotContain(seller.User.Email, json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("9876543210", json);
            Assert.DoesNotContain("27ABCDE1234F1Z5", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("/profile/", json);
        }
    }

    [Fact]
    public async Task ProductPage_ShowsAnonymousSeller_AndIsOwnOnlyForTheOwner()
    {
        var seller = await RegisterAsync("Buyer", "Seller");
        var buyer = await RegisterAsync("Buyer");
        var active = await CreateProductAsync(_client, seller.AccessToken);
        var paused = await CreateProductAsync(_client, seller.AccessToken);
        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"{Products}/{paused.Id}/pause", seller.AccessToken);

        var detail = await GetOkAsync<ProductDetailDto>($"{Products}/{active.Id}/public", buyer.AccessToken);
        var own = await GetOkAsync<ProductDetailDto>($"{Products}/{active.Id}/public", seller.AccessToken);

        Assert.Equal(active.Title, detail.Product.Title);
        Assert.Equal("Mumbai", detail.Seller.CityName);
        Assert.Equal("Maharashtra", detail.Seller.StateName);
        Assert.True(detail.Seller.IsEmailVerified);
        Assert.False(detail.Seller.IsGstinVerified);
        Assert.InRange(detail.Seller.MemberSince, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddMinutes(1));
        Assert.False(detail.IsOwn);
        Assert.True(own.IsOwn);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync($"{Products}/{paused.Id}/public", buyer.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync($"{Products}/{Guid.NewGuid()}/public", buyer.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task OwnProductEndpoints_StillWork()
    {
        var seller = await RegisterAsync("Seller");
        var product = await CreateProductAsync(_client, seller.AccessToken);

        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{Products}/{product.Id}", seller.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{Products}/mine", seller.AccessToken)).StatusCode);
    }

    // ---------- Hard filters ----------

    [Fact]
    public async Task SearchProducts_ShowsOnlyActiveProductsOfOtherVisibleSellers()
    {
        var tag = Tag();
        var body = Product(title: "Cotton yarn", keywords: [tag]);
        var seller = await RegisterAsync("Seller");
        var unverified = await RegisterAsync("Seller");
        var disabled = await RegisterAsync("Seller");
        var me = await RegisterAsync("Buyer", "Seller");

        var active = await CreateProductAsync(_client, seller.AccessToken, body);
        var paused = await CreateProductAsync(_client, seller.AccessToken, body);
        var deleted = await CreateProductAsync(_client, seller.AccessToken, body);
        await CreateProductAsync(_client, unverified.AccessToken, body);
        await CreateProductAsync(_client, disabled.AccessToken, body);
        await CreateProductAsync(_client, me.AccessToken, body);
        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"{Products}/{paused.Id}/pause", seller.AccessToken);
        await TestAccounts.SendAsync(_client, HttpMethod.Delete, $"{Products}/{deleted.Id}", seller.AccessToken);
        await factory.WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == unverified.User.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, false));
            await db.Users.Where(u => u.Id == disabled.User.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsDeleted, true));
        });

        var result = await GetOkAsync<SearchResultDto>($"{SearchProducts}?q={tag}", me.AccessToken);

        Assert.Equal(active.Id, Assert.Single(result.Items).Id);
        Assert.Equal("Mumbai", result.Items[0].Seller.CityName);
    }

    [Fact]
    public async Task EmptySearch_ReturnsNoResults()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag]));

        var result = await GetOkAsync<SearchResultDto>(SearchProducts, buyer.AccessToken);

        Assert.Empty(result.Items);
        Assert.Equal(0, result.TotalCount);
        Assert.DoesNotContain(await EventsAsync(buyer.User.Id), e => e.EventType == ActivityEventTypes.SearchPerformed);
    }

    // ---------- Scoring and filters ----------

    [Fact]
    public async Task Search_ScoresWithTheBuyerBudget_BestFirst()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        var exact = await CreateProductAsync(_client, seller.AccessToken, Product(category: "category:dyes-pigments", keywords: [tag], priceMin: 120, priceMax: 150));
        var partly = await CreateProductAsync(_client, seller.AccessToken, Product(category: "category:paints-coatings", keywords: [tag], priceMin: 150, priceMax: 300));
        var outside = await CreateProductAsync(_client, seller.AccessToken, Product(category: "category:spices", keywords: [tag], priceMin: 500, priceMax: 600));

        var result = await GetOkAsync<SearchResultDto>($"{SearchProducts}?q={tag}&priceMin=100&priceMax=200", buyer.AccessToken);

        // Keywords 25 x 1 + Budget 15 x 1 = 100; Keywords 25 x 1 + Budget 15 x 0.5 = 32.5 / 40 = 81.
        Assert.Equal([exact.Id, partly.Id], result.Items.Select(i => i.Id));
        Assert.DoesNotContain(result.Items, i => i.Id == outside.Id);
        Assert.Equal(100, result.Items[0].Match.Score);
        Assert.Equal("Best", result.Items[0].Match.Label);
        Assert.Contains(result.Items[0].Match.Reasons, r => r.Text == "Price in range" && r.IsPositive);
        Assert.Equal(81, result.Items[1].Match.Score);
        Assert.Equal("Good", result.Items[1].Match.Label);
        Assert.Contains(result.Items[1].Match.Reasons, r => r.Text == "Price partly in budget");
    }

    [Fact]
    public async Task Filters_NarrowResults()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        var pune = await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag], city: "Pune", priceMin: 100, priceMax: 150));
        var mumbai = await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag], city: "Mumbai", priceMin: 400, priceMax: null));
        var spices = await CreateProductAsync(_client, seller.AccessToken, Product(category: "category:spices", keywords: [tag], city: "Pune", priceMin: 100));

        async Task<Guid[]> SearchAsync(string filters) =>
            (await GetOkAsync<SearchResultDto>($"{SearchProducts}?q={tag}&{filters}", buyer.AccessToken)).Items.Select(i => i.Id).Order().ToArray();

        Assert.Equal(new[] { pune.Id, mumbai.Id, spices.Id }.Order(), await SearchAsync("sort=best"));
        Assert.Equal(new[] { pune.Id, spices.Id }.Order(), await SearchAsync($"stateId={State("MH")}&cityId={City("MH", "Pune")}"));
        Assert.Equal(new[] { pune.Id, spices.Id }.Order(), await SearchAsync("priceMax=200"));
        Assert.Equal(new[] { mumbai.Id }, await SearchAsync("priceMin=300"));
        Assert.Equal(new[] { pune.Id, mumbai.Id }.Order(), await SearchAsync($"categoryId={SeedIds.For("category:textiles")}"));
        Assert.Equal(new[] { spices.Id }, await SearchAsync($"categoryId={SeedIds.For("category:spices")}"));
    }

    [Fact]
    public async Task FiltersWithoutText_StillSearch()
    {
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        // Chemicals: no other test lists dyes, so the shared database can't crowd this off the page.
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(category: "category:dyes-pigments"));

        var result = await GetOkAsync<SearchResultDto>($"{SearchProducts}?categoryId={SeedIds.For("category:dyes-pigments")}&pageSize=50", buyer.AccessToken);

        Assert.Contains(result.Items, i => i.Id == product.Id);
        Assert.All(result.Items, i => Assert.Equal(100, i.Match.Score));
    }

    [Fact]
    public async Task TextSearch_MatchesTitleDescriptionOrKeywords_AllTermsRequired()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(title: $"Organic {tag} shirts", keywords: ["apparel"]));

        Assert.Contains((await GetOkAsync<SearchResultDto>($"{SearchProducts}?q={tag}", buyer.AccessToken)).Items, i => i.Id == product.Id);
        Assert.Contains((await GetOkAsync<SearchResultDto>($"{SearchProducts}?q={tag}+shirt", buyer.AccessToken)).Items, i => i.Id == product.Id);
        Assert.Empty((await GetOkAsync<SearchResultDto>($"{SearchProducts}?q={tag}+silk", buyer.AccessToken)).Items);
    }

    [Theory]
    [InlineData("pageSize=51", "pageSize")]
    [InlineData("page=0", "page")]
    [InlineData("priceMin=200&priceMax=100", "priceMax")]
    [InlineData("priceMin=-5", "priceMin")]
    [InlineData("sort=cheapest", "sort")]
    [InlineData("categoryId=6a1e1f3c-0000-0000-0000-000000000000", "categoryId")]
    [InlineData("cityId=CITY_PUNE", "stateId")]
    [InlineData("stateId=STATE_GJ&cityId=CITY_PUNE", "cityId")]
    public async Task InvalidSearch_Returns400(string query, string field)
    {
        var buyer = await RegisterAsync("Buyer");
        var url = $"{SearchProducts}?{query.Replace("CITY_PUNE", City("MH", "Pune")).Replace("STATE_GJ", State("GJ"))}";

        await AssertFieldErrorAsync(await GetAsync(url, buyer.AccessToken), field);
    }

    [Fact]
    public async Task TooLongQuery_Returns400()
    {
        var buyer = await RegisterAsync("Buyer");

        await AssertFieldErrorAsync(await GetAsync($"{SearchProducts}?q={new string('a', 101)}", buyer.AccessToken), "q");
    }

    // ---------- Activity ----------

    [Fact]
    public async Task Search_LogsSearchPerformedAndMatchesShown()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag]));

        await GetOkAsync<SearchResultDto>($"{SearchProducts}?q={tag}", buyer.AccessToken);

        var events = await EventsAsync(buyer.User.Id);
        var searched = Assert.Single(events, e => e.EventType == ActivityEventTypes.SearchPerformed);
        var shown = Assert.Single(events, e => e.EventType == ActivityEventTypes.MatchesShown);
        Assert.Contains("\"results\":1", searched.Metadata);
        Assert.Contains($"\"q\":\"{tag}\"", searched.Metadata);
        Assert.Contains("\"count\":1", shown.Metadata);
        Assert.Contains("\"topScore\":100", shown.Metadata);
    }

    [Fact]
    public async Task MatchOpened_LogsEvent_ForPublicProductsOnly()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var active = await CreateProductAsync(_client, seller.AccessToken);
        var paused = await CreateProductAsync(_client, seller.AccessToken);
        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"{Products}/{paused.Id}/pause", seller.AccessToken);
        const string url = "/api/v1/activity/match-opened";

        var opened = await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { productId = active.Id, score = 92 });
        var hidden = await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { productId = paused.Id, score = 50 });

        Assert.Equal(HttpStatusCode.NoContent, opened.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        await AssertFieldErrorAsync(await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { productId = Guid.Empty, score = 50 }), "productId");
        await AssertFieldErrorAsync(await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { productId = active.Id, score = 101 }), "score");

        var logged = Assert.Single(await EventsAsync(buyer.User.Id), e => e.EventType == ActivityEventTypes.MatchOpened);
        Assert.Equal(active.Id, logged.TargetId);
        Assert.Equal(ActivityTargetTypes.Product, logged.TargetType);
        Assert.Equal("{\"score\":92}", logged.Metadata);
    }

    private async Task<List<ActivityEvent>> EventsAsync(Guid userId)
    {
        var events = new List<ActivityEvent>();
        await factory.WithDbAsync(async db => events = await db.Set<ActivityEvent>().AsNoTracking().Where(e => e.ActorUserId == userId).ToListAsync());
        return events;
    }
}
