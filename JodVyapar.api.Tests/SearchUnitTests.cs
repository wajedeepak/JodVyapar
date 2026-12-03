using System.Net;
using System.Net.Http.Json;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using JodVyapar.Api.Features.Reference;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests;

/// <summary>
/// The search price filter with a price unit (priceUnitId): products are compared per base unit in SQL, and
/// products in another unit group are hidden and counted. Each test tags its products with a unique keyword.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SearchUnitTests(ApiFactory factory)
{
    private const string SearchProducts = "/api/v1/search/products";

    private readonly HttpClient _client = factory.CreateClient();

    private static Guid Unit(string key) => SeedIds.For($"unit:{key}");

    private static string Tag() => "tag" + string.Concat(Guid.NewGuid().ToString("N")[..12].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));

    private static object ProductIn(string tag, string title, string unit, decimal priceMin, decimal? priceMax = null) => new
    {
        title,
        description = "Good quality.",
        categoryId = SeedIds.For("category:fabrics"),
        priceMin,
        priceMax,
        unitId = Unit(unit),
        minOrderQty = 1,
        stateId = SeedIds.For("state:MH"),
        cityId = SeedIds.For("city:MH:Pune"),
        keywords = new[] { tag },
    };

    private async Task<SearchResultDto> SearchAsync(string token, string query)
    {
        var response = await TestAccounts.SendAsync(_client, HttpMethod.Get, $"{SearchProducts}?{query}", token);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<SearchResultDto>())!;
    }

    /// <summary>A seller with products in kg, tonne, quintal, gram, litre and box, all tagged; and a buyer.</summary>
    private async Task<(string Tag, string Buyer)> SeedAsync()
    {
        var tag = Tag();
        var seller = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Seller"]);
        var buyer = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Buyer"]);
        await CreateProductAsync(_client, seller.AccessToken, ProductIn(tag, "Rice per kg", "kg", 22, 24));          // ₹22-24/kg
        await CreateProductAsync(_client, seller.AccessToken, ProductIn(tag, "Rice per tonne", "tonne", 20_000));     // ₹20/kg
        await CreateProductAsync(_client, seller.AccessToken, ProductIn(tag, "Rice per quintal", "quintal", 3_000));  // ₹30/kg
        await CreateProductAsync(_client, seller.AccessToken, ProductIn(tag, "Rice per gram", "gram", 0.05m));        // ₹50/kg
        await CreateProductAsync(_client, seller.AccessToken, ProductIn(tag, "Rice oil per litre", "litre", 21));
        await CreateProductAsync(_client, seller.AccessToken, ProductIn(tag, "Rice in boxes", "box", 21));
        return (tag, buyer.AccessToken);
    }

    [Fact]
    public async Task PricePerKg_ConvertsOtherMassUnits_AndHidesOtherGroups()
    {
        var (tag, buyer) = await SeedAsync();

        var result = await SearchAsync(buyer, $"q={tag}&priceMin=18&priceMax=25&priceUnitId={Unit("kg")}");

        Assert.Equal(["Rice per kg", "Rice per tonne"], result.Items.Select(i => i.Title).Order());
        Assert.Equal(2, result.HiddenByUnitCount); // litre and box can't be compared with kg
        Assert.All(result.Items, i => Assert.True(i.Match.Score > 0));
    }

    [Fact]
    public async Task PricePerTonne_GivesTheSameProductsAsTheSameRangePerKg()
    {
        var (tag, buyer) = await SeedAsync();

        var perTonne = await SearchAsync(buyer, $"q={tag}&priceMin=18000&priceMax=25000&priceUnitId={Unit("tonne")}");
        var perQuintal = await SearchAsync(buyer, $"q={tag}&priceMin=2500&priceMax=5000&priceUnitId={Unit("quintal")}");

        Assert.Equal(["Rice per kg", "Rice per tonne"], perTonne.Items.Select(i => i.Title).Order());
        Assert.Equal(["Rice per gram", "Rice per quintal"], perQuintal.Items.Select(i => i.Title).Order());
    }

    [Fact]
    public async Task Bounds_AreInclusive_AfterConversion()
    {
        var (tag, buyer) = await SeedAsync();

        // ₹20/kg exactly (the tonne product) and ₹50/kg exactly (the gram product).
        var low = await SearchAsync(buyer, $"q={tag}&priceMax=20&priceUnitId={Unit("kg")}");
        var high = await SearchAsync(buyer, $"q={tag}&priceMin=50&priceUnitId={Unit("kg")}");
        var justBelow = await SearchAsync(buyer, $"q={tag}&priceMax=19.99&priceUnitId={Unit("kg")}");

        Assert.Equal(["Rice per tonne"], low.Items.Select(i => i.Title));
        Assert.Equal(["Rice per gram"], high.Items.Select(i => i.Title));
        Assert.Empty(justBelow.Items);
    }

    [Fact]
    public async Task PricePerGram_KeepsSmallPricesExact()
    {
        var (tag, buyer) = await SeedAsync();

        // ₹0.02/gram is ₹20/kg: only the ₹20,000/tonne product, compared without rounding.
        var result = await SearchAsync(buyer, $"q={tag}&priceMin=0.02&priceMax=0.02&priceUnitId={Unit("gram")}");

        Assert.Equal(["Rice per tonne"], result.Items.Select(i => i.Title));
    }

    [Fact]
    public async Task SquareFoot_UsesItsExactFactor()
    {
        var tag = Tag();
        var seller = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Seller"]);
        var buyer = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Buyer"]);
        await CreateProductAsync(_client, seller.AccessToken, ProductIn(tag, "Tiles per square metre", "sq-metre", 1000));

        // ₹1,000/m² = ₹92.90304/sq ft.
        var inside = await SearchAsync(buyer.AccessToken, $"q={tag}&priceMin=92.90&priceMax=92.91&priceUnitId={Unit("sq-ft")}");
        var outside = await SearchAsync(buyer.AccessToken, $"q={tag}&priceMin=92.91&priceUnitId={Unit("sq-ft")}");

        Assert.Single(inside.Items);
        Assert.Empty(outside.Items);
    }

    [Fact]
    public async Task UngroupedUnit_OnlyMatchesItself()
    {
        var (tag, buyer) = await SeedAsync();

        var result = await SearchAsync(buyer, $"q={tag}&priceMax=100&priceUnitId={Unit("box")}");

        Assert.Equal(["Rice in boxes"], result.Items.Select(i => i.Title));
        Assert.Equal(5, result.HiddenByUnitCount);
    }

    [Fact]
    public async Task WithoutAPriceUnit_BehavesAsBefore()
    {
        var (tag, buyer) = await SeedAsync();

        // 18-25 "per each product's own unit": kg (22-24), litre (21) and box (21); nothing is hidden.
        var result = await SearchAsync(buyer, $"q={tag}&priceMin=18&priceMax=25");

        Assert.Equal(["Rice in boxes", "Rice oil per litre", "Rice per kg"], result.Items.Select(i => i.Title).Order());
        Assert.Equal(0, result.HiddenByUnitCount);
    }

    [Fact]
    public async Task UnknownPriceUnit_IsAFieldError()
    {
        var buyer = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Buyer"]);

        var response = await TestAccounts.SendAsync(_client, HttpMethod.Get, $"{SearchProducts}?q=rice&priceUnitId={Guid.NewGuid()}", buyer.AccessToken);

        await AssertFieldErrorAsync(response, "priceUnitId");
    }

    [Fact]
    public async Task Units_ReturnTheirGroup()
    {
        var units = await _client.GetFromJsonAsync<List<UnitDto>>("/api/v1/reference/units");

        Assert.NotNull(units);
        Assert.Equal(UnitGroups.Mass, units!.Single(u => u.Symbol == "kg").Group);
        Assert.Equal(UnitGroups.Volume, units.Single(u => u.Symbol == "ml").Group);
        Assert.Equal(UnitGroups.Area, units.Single(u => u.Symbol == "sq ft").Group);
        Assert.Equal(UnitGroups.Count, units.Single(u => u.Symbol == "doz").Group);
        Assert.Null(units.Single(u => u.Symbol == "box").Group);
    }
}
