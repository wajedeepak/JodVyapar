using System.Net;
using System.Text.Json;
using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Features.Admin;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using Microsoft.EntityFrameworkCore;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests.Admin;

/// <summary>
/// Every metric against a small dataset with known answers, placed in 1-7 March 2020 (IST), a week no other
/// test writes to (they all use "now"):
/// <list type="bullet">
/// <item>Registered 2 March 10:00 IST: U1 buyer, U2 seller, U3 buyer, U4 seller (unverified), U5 buyer.</item>
/// <item>Searches (category Fabrics): U1 on 2 March 12:00 and 3 March 09:00, U5 on 3 March 11:00.</item>
/// <item>D1: U1 buys from U2. Request 3 March 10:00 (₹110), seller counters 14:00 (₹120), buyer accepts 4 March 10:00.
/// 100 kg x ₹120 = ₹12,000, 2 offers, 24 h to finalize, delivery Pune.</item>
/// <item>D2: U5 asks U2 on 3 March 12:00; the seller declines at 18:00.</item>
/// </list>
/// Responses: the counter after 4 h, the accept after 20 h, the decline after 6 h, so the median is 6 h.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AdminMetricsTests(ApiFactory factory)
{
    private const string Period = "from=2020-03-01&to=2020-03-07";
    private const string EmptyPeriod = "from=2019-06-01&to=2019-06-30";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly SemaphoreSlim SeedLock = new(1, 1);
    private static Guid? _productId;

    private readonly HttpClient _client = factory.CreateClient();

    /// <summary>A UTC instant for an IST day in March 2020 and hour.</summary>
    private static DateTime Ist(int day, int hour) => new DateTime(2020, 3, day, hour, 0, 0, DateTimeKind.Utc) - AdminPeriod.IndiaOffset;

    private async Task<T> GetAsync<T>(string url, string token)
    {
        var response = await TestAccounts.SendAsync(_client, HttpMethod.Get, url, token);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    /// <summary>Seeds the dataset once per test run and returns an admin token.</summary>
    private async Task<string> SetUpAsync()
    {
        await SeedLock.WaitAsync();
        try
        {
            if (_productId is null)
            {
                _productId = await SeedAsync();
            }
        }
        finally
        {
            SeedLock.Release();
        }

        return (await TestAccounts.CreateAdminAsync(_client, factory)).Token;
    }

    private async Task<Guid> SeedAsync()
    {
        var u1 = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Buyer"]);
        var u2 = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Seller"]);
        var u3 = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Buyer"]);
        var u4Email = TestAccounts.UniqueEmail();
        await TestAccounts.RegisterAsync(_client, factory, u4Email, ["Seller"]);
        var u5 = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), ["Buyer"]);
        var product = await CreateProductAsync(_client, u2.AccessToken, Product(category: "category:fabrics"));
        var fabrics = SeedIds.For("category:fabrics");

        await factory.WithDbAsync(async db =>
        {
            var userIds = new[] { u1.User.Id, u2.User.Id, u3.User.Id, u5.User.Id };
            await db.Users.Where(u => userIds.Contains(u.Id) || u.Email == u4Email)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAt, Ist(2, 10)));

            foreach (var (user, at) in new[] { (u1.User.Id, Ist(2, 12)), (u1.User.Id, Ist(3, 9)), (u5.User.Id, Ist(3, 11)) })
            {
                db.Add(new ActivityEvent
                {
                    EventType = ActivityEventTypes.SearchPerformed,
                    ActorUserId = user,
                    TargetType = ActivityTargetTypes.User,
                    TargetId = user,
                    Metadata = $$"""{"text":true,"filters":true,"results":1,"categoryId":"{{fabrics}}"}""",
                    CreatedAt = at,
                });
            }

            var template = new
            {
                ProductId = product.Id,
                SellerUserId = u2.User.Id,
                ProductTitle = product.Title,
                ProductCategoryId = fabrics,
                ProductCategoryName = "Textiles › Fabrics",
                UnitId = product.UnitId,
            };
            var d1 = new Deal
            {
                ProductId = template.ProductId,
                BuyerUserId = u1.User.Id,
                SellerUserId = template.SellerUserId,
                Status = DealStatus.Finalized,
                CounterCount = 1,
                DeliveryStateId = SeedIds.For("state:MH"),
                DeliveryCityId = SeedIds.For("city:MH:Pune"),
                ProductTitle = template.ProductTitle,
                ProductCategoryId = template.ProductCategoryId,
                ProductCategoryName = template.ProductCategoryName,
                UnitId = template.UnitId,
                UnitSymbol = "kg",
                ProductPriceMin = 100,
                ProductMinOrderQty = 50,
                AgreedQuantity = 100,
                AgreedPrice = 120,
                AgreedQuality = "A",
                FinalizedAt = Ist(4, 10),
                LastActivityAt = Ist(4, 10),
            };
            d1.Offers.Add(new DealOffer { OfferedByUserId = u1.User.Id, Sequence = 1, Quantity = 100, PricePerUnit = 110, Quality = "A", Status = OfferStatus.Superseded, ExpiresAt = Ist(6, 10), CreatedAt = Ist(3, 10) });
            d1.Offers.Add(new DealOffer { OfferedByUserId = u2.User.Id, Sequence = 2, Quantity = 100, PricePerUnit = 120, Quality = "A", Status = OfferStatus.Accepted, ExpiresAt = Ist(6, 14), CreatedAt = Ist(3, 14) });

            var d2 = new Deal
            {
                ProductId = template.ProductId,
                BuyerUserId = u5.User.Id,
                SellerUserId = template.SellerUserId,
                Status = DealStatus.Declined,
                DeliveryStateId = SeedIds.For("state:GJ"),
                DeliveryCityId = SeedIds.For("city:GJ:Surat"),
                ProductTitle = template.ProductTitle,
                ProductCategoryId = template.ProductCategoryId,
                ProductCategoryName = template.ProductCategoryName,
                UnitId = template.UnitId,
                UnitSymbol = "kg",
                ProductPriceMin = 100,
                ProductMinOrderQty = 50,
                ClosedAt = Ist(3, 18),
                LastActivityAt = Ist(3, 18),
            };
            d2.Offers.Add(new DealOffer { OfferedByUserId = u5.User.Id, Sequence = 1, Quantity = 80, PricePerUnit = 100, Quality = "A", Status = OfferStatus.Declined, ExpiresAt = Ist(6, 12), CreatedAt = Ist(3, 12) });

            db.AddRange(d1, d2);
            await db.SaveChangesAsync();

            // CreatedAt is stamped "now" by SaveChanges (auditable entities); move the deals into the period.
            await db.Set<Deal>().Where(d => d.Id == d1.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.CreatedAt, Ist(3, 10)));
            await db.Set<Deal>().Where(d => d.Id == d2.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.CreatedAt, Ist(3, 12)));
        });

        return product.Id;
    }

    // ===================== Overview =====================

    [Fact]
    public async Task Overview_CountsThePeriod_AndComparesWithThePreviousOne()
    {
        var admin = await SetUpAsync();

        var overview = await GetAsync<OverviewDto>($"/api/v1/admin/overview?{Period}", admin);

        Assert.Equal((new DateOnly(2020, 2, 23), new DateOnly(2020, 2, 29)), (overview.PreviousFrom, overview.PreviousTo));
        Assert.Equal(new PeriodFiguresDto(5, 3, 2, 0, 4, 3, 2, 1, 1, 1, 0, 0, 0.5), overview.Period);
        Assert.Equal(new PeriodFiguresDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null), overview.Previous);
        Assert.True(overview.Totals.Users >= 5);
        Assert.True(overview.Totals.ActiveProducts >= 1);
    }

    [Fact]
    public async Task Overview_ActiveProductTotal_FollowsHiding()
    {
        var admin = await SetUpAsync();
        var before = (await GetAsync<OverviewDto>("/api/v1/admin/overview", admin)).Totals.ActiveProducts;

        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"/api/v1/admin/products/{_productId}/hide", admin, new { reason = "test" });
        var hidden = (await GetAsync<OverviewDto>("/api/v1/admin/overview", admin)).Totals.ActiveProducts;
        await TestAccounts.SendAsync(_client, HttpMethod.Post, $"/api/v1/admin/products/{_productId}/restore", admin);

        Assert.Equal(before - 1, hidden);
    }

    // ===================== Funnel =====================

    [Fact]
    public async Task Funnel_FollowsTheRegistrationCohort_StepByStep()
    {
        var admin = await SetUpAsync();

        var funnel = await GetAsync<FunnelDto>($"/api/v1/admin/metrics/funnel?{Period}", admin);

        Assert.Equal(["registered", "verified", "activated", "quoted", "countered", "finalized"], funnel.Steps.Select(s => s.Key));
        Assert.Equal([5, 4, 3, 3, 2, 2], funnel.Steps.Select(s => s.Count));
        Assert.Equal([1, 0.8, 0.75, 1, 0.6667, 1], funnel.Steps.Select(s => s.ConversionFromPrevious));
        Assert.Equal(new FunnelActivationDto(1, 2), funnel.Activation);
    }

    // ===================== Deal metrics =====================

    [Fact]
    public async Task DealMetrics_ValueRoundsTimesRateAndResponses()
    {
        var admin = await SetUpAsync();

        var deals = await GetAsync<DealMetricsDto>($"/api/v1/admin/metrics/deals?{Period}", admin);

        Assert.Equal(1, deals.FinalizedDeals);
        Assert.Equal(12000m, deals.TotalAgreedValue);
        Assert.Equal(2, deals.AverageRounds);
        Assert.Equal(24, deals.AverageHoursToFinalize);
        Assert.Equal(24, deals.MedianHoursToFinalize);
        Assert.Equal(1, deals.ClosedWithoutDeal);
        Assert.Equal(0.5, deals.FinalizationRate);
        Assert.Equal(3, deals.Responses);
        Assert.Equal(6, deals.MedianResponseHours);
    }

    // ===================== Top lists =====================

    [Fact]
    public async Task TopLists_RankCategoriesPlacesAndProducts()
    {
        var admin = await SetUpAsync();

        var top = await GetAsync<TopListsDto>($"/api/v1/admin/metrics/top?{Period}", admin);

        var searched = Assert.Single(top.SearchedCategories);
        Assert.Equal((SeedIds.For("category:fabrics"), 3), (searched.Id!.Value, searched.Count));
        Assert.EndsWith("Fabrics", searched.Label);
        Assert.Equal((SeedIds.For("category:textiles"), 2), (Assert.Single(top.QuotedCategories).Id!.Value, top.QuotedCategories[0].Count));
        Assert.Equal(("Mumbai, Maharashtra", 3), (Assert.Single(top.SearchCities).Label, top.SearchCities[0].Count));
        Assert.Equal(("Maharashtra", 3), (Assert.Single(top.SearchStates).Label, top.SearchStates[0].Count));
        Assert.Equal(("Pune, Maharashtra", 1), (Assert.Single(top.DealCities).Label, top.DealCities[0].Count));
        Assert.Equal(("Maharashtra", 1), (Assert.Single(top.DealStates).Label, top.DealStates[0].Count));
        var product = Assert.Single(top.Products);
        Assert.Equal((_productId, 2, "Patel Textiles Pvt Ltd"), (product.Id, product.Count, product.Detail));
    }

    // ===================== Time series =====================

    [Theory]
    [InlineData("registrations", new[] { 0, 5, 0, 0, 0, 0, 0 })]
    [InlineData("searches", new[] { 0, 1, 2, 0, 0, 0, 0 })]
    [InlineData("quoteRequests", new[] { 0, 0, 2, 0, 0, 0, 0 })]
    [InlineData("finalizedDeals", new[] { 0, 0, 0, 1, 0, 0, 0 })]
    public async Task TimeSeries_HasADayBucketForEveryDay(string metric, int[] expected)
    {
        var admin = await SetUpAsync();

        var series = await GetAsync<TimeSeriesDto>($"/api/v1/admin/metrics/timeseries?metric={metric}&{Period}", admin);

        Assert.Equal(Enumerable.Range(1, 7).Select(d => new DateOnly(2020, 3, d)), series.Points.Select(p => p.Start));
        Assert.Equal(expected, series.Points.Select(p => p.Count));
    }

    [Fact]
    public async Task TimeSeries_WeeksStartOnMonday()
    {
        var admin = await SetUpAsync();

        var series = await GetAsync<TimeSeriesDto>($"/api/v1/admin/metrics/timeseries?metric=registrations&interval=week&{Period}", admin);

        // 1 March 2020 was a Sunday: its week began on 24 February; the next on 2 March.
        Assert.Equal([new DateOnly(2020, 2, 24), new DateOnly(2020, 3, 2)], series.Points.Select(p => p.Start));
        Assert.Equal([0, 5], series.Points.Select(p => p.Count));
    }

    // ===================== Empty periods and validation =====================

    [Fact]
    public async Task EmptyPeriod_GivesZerosAndNulls_NotErrors()
    {
        var admin = await SetUpAsync();

        var overview = await GetAsync<OverviewDto>($"/api/v1/admin/overview?{EmptyPeriod}", admin);
        var funnel = await GetAsync<FunnelDto>($"/api/v1/admin/metrics/funnel?{EmptyPeriod}", admin);
        var deals = await GetAsync<DealMetricsDto>($"/api/v1/admin/metrics/deals?{EmptyPeriod}", admin);
        var top = await GetAsync<TopListsDto>($"/api/v1/admin/metrics/top?{EmptyPeriod}", admin);
        var series = await GetAsync<TimeSeriesDto>($"/api/v1/admin/metrics/timeseries?metric=searches&{EmptyPeriod}", admin);

        Assert.Equal(new PeriodFiguresDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null), overview.Period);
        Assert.All(funnel.Steps, s => Assert.Equal(0, s.Count));
        Assert.Equal([1, 0, 0, 0, 0, 0], funnel.Steps.Select(s => s.ConversionFromPrevious));
        Assert.Equal(new DealMetricsDto(new DateOnly(2019, 6, 1), new DateOnly(2019, 6, 30), 0, 0, null, null, null, 0, null, null, 0, 0, 0, 0, null), deals);
        Assert.Empty(top.SearchedCategories);
        Assert.Empty(top.Products);
        Assert.Equal(30, series.Points.Count);
        Assert.All(series.Points, p => Assert.Equal(0, p.Count));
    }

    [Fact]
    public async Task DefaultPeriod_IsTheLast30DaysInIndia()
    {
        var admin = await SetUpAsync();

        var overview = await GetAsync<OverviewDto>("/api/v1/admin/overview", admin);

        Assert.Equal(AdminPeriod.TodayInIndia(), overview.To);
        Assert.Equal(AdminPeriod.TodayInIndia().AddDays(-29), overview.From);
    }

    [Theory]
    [InlineData("/api/v1/admin/overview?from=2020-03-07&to=2020-03-01", "to")]
    [InlineData("/api/v1/admin/metrics/funnel?from=2019-01-01&to=2020-03-01", "from")]
    [InlineData("/api/v1/admin/metrics/timeseries?metric=revenue", "metric")]
    [InlineData("/api/v1/admin/metrics/timeseries?metric=searches&interval=month", "interval")]
    public async Task InvalidPeriodsAndMetrics_Return400(string url, string field)
    {
        var admin = await SetUpAsync();

        await AssertFieldErrorAsync(await TestAccounts.SendAsync(_client, HttpMethod.Get, url, admin), field);
    }
}

/// <summary>The period arithmetic, without a database.</summary>
public sealed class AdminPeriodTests
{
    [Fact]
    public void Period_IsWholeIstDays_AsUtcInstants()
    {
        var period = new AdminPeriod(new DateOnly(2020, 3, 1), new DateOnly(2020, 3, 7));

        Assert.Equal(new DateTime(2020, 2, 29, 18, 30, 0, DateTimeKind.Utc), period.Start);
        Assert.Equal(new DateTime(2020, 3, 7, 18, 30, 0, DateTimeKind.Utc), period.End);
        Assert.Equal(7, period.Days);
        Assert.Equal(new AdminPeriod(new DateOnly(2020, 2, 23), new DateOnly(2020, 2, 29)), period.Previous);
    }

    [Theory]
    [InlineData("2020-03-01", "2020-02-24")]
    [InlineData("2020-03-02", "2020-03-02")]
    [InlineData("2020-03-08", "2020-03-02")]
    public void WeekStart_IsTheMondayOnOrBefore(string day, string monday) =>
        Assert.Equal(DateOnly.Parse(monday), AdminMetricsService.WeekStart(DateOnly.Parse(day)));

    [Theory]
    [InlineData(2, 3, 0.6667)]
    [InlineData(0, 0, 0)]
    [InlineData(5, 5, 1)]
    public void Rate_IsRoundedAndSafeForZero(int count, int of, double expected) =>
        Assert.Equal(expected, AdminMetricsService.Rate(count, of));
}
