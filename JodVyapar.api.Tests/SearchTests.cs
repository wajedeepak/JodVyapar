using System.Net;
using System.Net.Http.Json;
using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using JodVyapar.Api.Features.Requirements;
using Microsoft.EntityFrameworkCore;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests;

/// <summary>
/// GET /search/products, /search/requirements, /products|requirements/{id}/matches, /matches/top,
/// the public listing pages and POST /activity/match-opened. The test database is shared, so each test
/// tags its listings with a unique keyword and searches for it.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SearchTests(ApiFactory factory)
{
    private const string SearchProducts = "/api/v1/search/products";
    private const string SearchRequirements = "/api/v1/search/requirements";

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

    /// <summary>A keyword no other test uses (letters and digits only, so it survives normalization).</summary>
    private static string Tag() => $"tag{Guid.NewGuid():N}"[..15];

    private static string State(string code) => SeedIds.For($"state:{code}").ToString();

    private static string City(string state, string city) => SeedIds.For($"city:{state}:{city}").ToString();

    // ---------- Roles ----------

    [Fact]
    public async Task SearchProducts_NeedsBuyerRole()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(SearchProducts, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(SearchProducts, seller.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(SearchProducts, buyer.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task SearchRequirements_NeedsSellerRole()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(SearchRequirements, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(SearchRequirements, buyer.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(SearchRequirements, seller.AccessToken)).StatusCode);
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

        var result = await GetOkAsync<SearchResultDto<ProductCardDto>>($"{SearchProducts}?q={tag}", me.AccessToken);

        Assert.Equal(ResultSources.Search, result.Source);
        Assert.Equal(active.Id, Assert.Single(result.Items).Id);
        Assert.Equal(seller.User.Id, result.Items[0].Seller.UserId);
    }

    [Fact]
    public async Task SearchRequirements_ShowsOnlyActiveUnexpiredRequirementsOfOthers()
    {
        var tag = Tag();
        var body = Requirement(title: "Need cotton yarn", keywords: [tag]);
        var buyer = await RegisterAsync("Buyer");
        var me = await RegisterAsync("Buyer", "Seller");

        var active = await CreateRequirementAsync(_client, buyer.AccessToken, body);
        var paused = await CreateRequirementAsync(_client, buyer.AccessToken, body);
        var fulfilled = await CreateRequirementAsync(_client, buyer.AccessToken, body);
        var overdue = await CreateRequirementAsync(_client, buyer.AccessToken, body);
        await CreateRequirementAsync(_client, me.AccessToken, body);
        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"{Requirements}/{paused.Id}/pause", buyer.AccessToken);
        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"{Requirements}/{fulfilled.Id}/fulfill", buyer.AccessToken);
        await factory.WithDbAsync(db => db.Set<Requirement>().Where(r => r.Id == overdue.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, DateTime.UtcNow.AddMinutes(-5))));

        var result = await GetOkAsync<SearchResultDto<RequirementCardDto>>($"{SearchRequirements}?q={tag}", me.AccessToken);

        Assert.Equal(active.Id, Assert.Single(result.Items).Id);
        Assert.Equal(buyer.User.Id, result.Items[0].Buyer.UserId);
    }

    [Fact]
    public async Task Results_NeverExposeContactDetails()
    {
        var tag = Tag();
        var user = await RegisterAsync("Buyer", "Seller");
        var viewer = await RegisterAsync("Buyer", "Seller");
        var product = await CreateProductAsync(_client, user.AccessToken, Product(keywords: [tag]));
        var requirement = await CreateRequirementAsync(_client, user.AccessToken, Requirement(keywords: [tag]));

        foreach (var url in new[]
        {
            $"{SearchProducts}?q={tag}",
            $"{SearchRequirements}?q={tag}",
            $"{Products}/{product.Id}/public",
            $"{Requirements}/{requirement.Id}/public",
        })
        {
            var response = await GetAsync(url, viewer.AccessToken);
            var json = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(user.User.Id.ToString(), json);
            Assert.DoesNotContain("9876543210", json);
            Assert.DoesNotContain(user.User.Email, json);
            Assert.DoesNotContain("mobile", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"email\"", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("gstin\"", json, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---------- Scoring and filters ----------

    [Fact]
    public async Task RequirementMatches_SortedByScore_BestFirst()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        // Chemicals: no other test lists there, so the shared database can't crowd these off the page.
        var requirement = await CreateRequirementAsync(_client, buyer.AccessToken, Requirement(category: "category:dyes-pigments", keywords: [tag], budgetMin: 100, budgetMax: 200, quantity: 500));

        var exact = await CreateProductAsync(_client, seller.AccessToken, Product(category: "category:dyes-pigments", keywords: [tag], priceMin: 120, priceMax: 150, moq: 50));
        var near = await CreateProductAsync(_client, seller.AccessToken, Product(category: "category:paints-coatings", keywords: [tag], city: "Mumbai", priceMin: 150, priceMax: 300, moq: 1000));
        var otherCategory = await CreateProductAsync(_client, seller.AccessToken, Product(category: "category:spices", keywords: [tag]));

        var result = await GetOkAsync<SearchResultDto<ProductCardDto>>($"{Requirements}/{requirement.Id}/matches?pageSize=50", buyer.AccessToken);

        Assert.Equal(ResultSources.Listing, result.Source);
        Assert.Equal(requirement.Id, result.For!.Id);
        Assert.Equal(result.Items.Select(i => i.Match.Score).OrderDescending(), result.Items.Select(i => i.Match.Score));
        Assert.DoesNotContain(result.Items, i => i.Id == otherCategory.Id);

        var exactCard = Assert.Single(result.Items, i => i.Id == exact.Id);
        var nearCard = Assert.Single(result.Items, i => i.Id == near.Id);
        Assert.Equal(100, exactCard.Match.Score);
        Assert.Equal("Best", exactCard.Match.Label);
        Assert.Contains(exactCard.Match.Reasons, r => r.Text == "Same category" && r.IsPositive);
        Assert.True(nearCard.Match.Score < exactCard.Match.Score);
        var order = result.Items.Select(i => i.Id).ToList();
        Assert.True(order.IndexOf(exact.Id) < order.IndexOf(near.Id));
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
            (await GetOkAsync<SearchResultDto<ProductCardDto>>($"{SearchProducts}?q={tag}&{filters}", buyer.AccessToken)).Items.Select(i => i.Id).Order().ToArray();

        Assert.Equal(new[] { pune.Id, mumbai.Id, spices.Id }.Order(), await SearchAsync("sort=best"));
        Assert.Equal(new[] { pune.Id, spices.Id }.Order(), await SearchAsync($"stateId={State("MH")}&cityId={City("MH", "Pune")}"));
        Assert.Equal(new[] { pune.Id, spices.Id }.Order(), await SearchAsync("priceMax=200"));
        Assert.Equal(new[] { mumbai.Id }, await SearchAsync("priceMin=300"));
        Assert.Equal(new[] { pune.Id, mumbai.Id }.Order(), await SearchAsync($"categoryId={SeedIds.For("category:textiles")}"));
        Assert.Equal(new[] { spices.Id }, await SearchAsync($"categoryId={SeedIds.For("category:spices")}"));
    }

    [Fact]
    public async Task TextSearch_MatchesTitleDescriptionOrKeywords_AllTermsRequired()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(title: $"Organic {tag} shirts", keywords: ["apparel"]));

        Assert.Contains((await GetOkAsync<SearchResultDto<ProductCardDto>>($"{SearchProducts}?q={tag}", buyer.AccessToken)).Items, i => i.Id == product.Id);
        Assert.Contains((await GetOkAsync<SearchResultDto<ProductCardDto>>($"{SearchProducts}?q={tag}+shirt", buyer.AccessToken)).Items, i => i.Id == product.Id);
        Assert.Empty((await GetOkAsync<SearchResultDto<ProductCardDto>>($"{SearchProducts}?q={tag}+silk", buyer.AccessToken)).Items);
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

    // ---------- Matches for the user's own listings ----------

    [Fact]
    public async Task ListingMatches_OnlyForTheOwner()
    {
        var seller = await RegisterAsync("Seller");
        var otherSeller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.AccessToken);
        var requirement = await CreateRequirementAsync(_client, buyer.AccessToken);

        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{Products}/{product.Id}/matches", seller.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync($"{Products}/{product.Id}/matches", otherSeller.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync($"{Products}/{product.Id}/matches", buyer.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{Requirements}/{requirement.Id}/matches", buyer.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync($"{Requirements}/{requirement.Id}/matches", seller.AccessToken)).StatusCode);
    }

    [Fact]
    public async Task ProductMatches_FindRequirements_NotOwnOnes()
    {
        var tag = Tag();
        var me = await RegisterAsync("Buyer", "Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, me.AccessToken, Product(keywords: [tag]));
        var theirs = await CreateRequirementAsync(_client, buyer.AccessToken, Requirement(keywords: [tag]));
        var mine = await CreateRequirementAsync(_client, me.AccessToken, Requirement(keywords: [tag]));

        var result = await GetOkAsync<SearchResultDto<RequirementCardDto>>($"{Products}/{product.Id}/matches?pageSize=50", me.AccessToken);

        Assert.Contains(result.Items, i => i.Id == theirs.Id);
        Assert.DoesNotContain(result.Items, i => i.Id == mine.Id);
    }

    [Fact]
    public async Task NoQueryOrFilters_ReturnsMatchesForOwnListings()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var newBuyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        var requirement = await CreateRequirementAsync(_client, buyer.AccessToken, Requirement(title: $"Need {tag}", keywords: [tag]));
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(title: $"{tag} yarn", keywords: [tag]));

        var result = await GetOkAsync<SearchResultDto<ProductCardDto>>($"{SearchProducts}?pageSize=50", buyer.AccessToken);
        var none = await GetOkAsync<SearchResultDto<ProductCardDto>>(SearchProducts, newBuyer.AccessToken);

        Assert.Equal(ResultSources.YourListings, result.Source);
        Assert.True(result.HasOwnListings);
        Assert.Equal(requirement.Id, Assert.Single(result.Items, i => i.Id == product.Id).MatchedFor!.Id);
        Assert.False(none.HasOwnListings);
        Assert.Empty(none.Items);
    }

    [Fact]
    public async Task TopMatches_UsesAHeldRole_UpToFive()
    {
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        await CreateRequirementAsync(_client, buyer.AccessToken);
        await CreateProductAsync(_client, seller.AccessToken);

        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/api/v1/matches/top?as=Seller", buyer.AccessToken)).StatusCode);
        await AssertFieldErrorAsync(await GetAsync("/api/v1/matches/top?as=Admin", buyer.AccessToken), "as");

        var top = await GetOkAsync<TopMatchesDto>("/api/v1/matches/top?as=Buyer", buyer.AccessToken);
        var sellerTop = await GetOkAsync<TopMatchesDto>("/api/v1/matches/top?as=Seller", seller.AccessToken);

        Assert.True(top.HasOwnListings);
        Assert.InRange(top.Products.Count, 1, 5);
        Assert.Empty(top.Requirements);
        Assert.InRange(sellerTop.Requirements.Count, 1, 5);
    }

    [Fact]
    public async Task TopMatches_NoListings_Empty()
    {
        var seller = await RegisterAsync("Seller");

        var top = await GetOkAsync<TopMatchesDto>("/api/v1/matches/top?as=Seller", seller.AccessToken);

        Assert.False(top.HasOwnListings);
        Assert.Empty(top.Requirements);
    }

    // ---------- Listing pages ----------

    [Fact]
    public async Task PublicListingPages_ActiveOnly()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var active = await CreateProductAsync(_client, seller.AccessToken);
        var paused = await CreateProductAsync(_client, seller.AccessToken);
        var requirement = await CreateRequirementAsync(_client, buyer.AccessToken);
        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"{Products}/{paused.Id}/pause", seller.AccessToken);

        var detail = await GetOkAsync<ProductDetailDto>($"{Products}/{active.Id}/public", buyer.AccessToken);
        var requirementDetail = await GetOkAsync<RequirementDetailDto>($"{Requirements}/{requirement.Id}/public", seller.AccessToken);

        Assert.Equal(active.Title, detail.Product.Title);
        Assert.Equal("Patel Textiles Pvt Ltd", detail.Seller.CompanyName);
        Assert.Equal(buyer.User.Id, requirementDetail.Buyer.UserId);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync($"{Products}/{paused.Id}/public", buyer.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync($"{Products}/{Guid.NewGuid()}/public", buyer.AccessToken)).StatusCode);
    }

    // ---------- Activity ----------

    [Fact]
    public async Task Search_LogsSearchPerformedAndMatchesShown()
    {
        var tag = Tag();
        var buyer = await RegisterAsync("Buyer");
        var seller = await RegisterAsync("Seller");
        await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag]));

        await GetOkAsync<SearchResultDto<ProductCardDto>>($"{SearchProducts}?q={tag}", buyer.AccessToken);

        var events = await EventsAsync(buyer.User.Id);
        var searched = Assert.Single(events, e => e.EventType == ActivityEventTypes.SearchPerformed);
        var shown = Assert.Single(events, e => e.EventType == ActivityEventTypes.MatchesShown);
        Assert.Contains("\"results\":1", searched.Metadata);
        Assert.Contains($"\"q\":\"{tag}\"", searched.Metadata);
        Assert.Contains("\"count\":1", shown.Metadata);
        Assert.Contains("\"topScore\":100", shown.Metadata);
    }

    [Fact]
    public async Task MatchOpened_LogsEvent_ForPublicListingsOnly()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var active = await CreateProductAsync(_client, seller.AccessToken);
        var paused = await CreateProductAsync(_client, seller.AccessToken);
        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"{Products}/{paused.Id}/pause", seller.AccessToken);
        const string url = "/api/v1/activity/match-opened";

        var opened = await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { targetType = "Product", targetId = active.Id, score = 92 });
        var hidden = await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { targetType = "Product", targetId = paused.Id, score = 50 });
        var wrongType = await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { targetType = "Requirement", targetId = active.Id, score = 50 });

        Assert.Equal(HttpStatusCode.NoContent, opened.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, wrongType.StatusCode);
        await AssertFieldErrorAsync(await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { targetType = "User", targetId = active.Id, score = 50 }), "targetType");
        await AssertFieldErrorAsync(await TestAccounts.SendAsync(_client, HttpMethod.Post, url, buyer.AccessToken, new { targetType = "Product", targetId = active.Id, score = 101 }), "score");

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
