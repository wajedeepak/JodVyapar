using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests.Deals;

/// <summary>
/// The deal endpoints end to end: quote requests, turn-taking, finalizing, closing, expiry, anonymity,
/// admin views, reports, contact-details filtering, snapshots, emails and the daily request cap.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DealTests(ApiFactory factory)
{
    private const string Deals = "/api/v1/deals";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] IdentityFields = ["fullname", "companyname", "mobile", "email", "gstin"];

    private readonly HttpClient _client = factory.CreateClient();

    // ---------- Helpers ----------

    private sealed record Party(AuthResponse Auth, string FullName, string Company, string Mobile)
    {
        public string Token => Auth.AccessToken;
        public Guid Id => Auth.User.Id;
        public string Email => Auth.User.Email;
    }

    /// <summary>A verified user with a distinctive name, company and mobile (so leaks are easy to spot).</summary>
    private async Task<Party> RegisterAsync(params string[] roles)
    {
        var auth = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), roles);
        var suffix = new string(Guid.NewGuid().ToString("N")[..6].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))).ToArray());
        var name = $"Person {suffix}";
        var company = $"Firm {suffix} Industries";
        var mobile = $"9{Random.Shared.NextInt64(100_000_000, 999_999_999)}";
        var update = await TestAccounts.SendAsync(_client, HttpMethod.Put, "/api/v1/profile/me", auth.AccessToken, new
        {
            fullName = name,
            companyName = company,
            mobile,
            stateId = SeedIds.For("state:GJ"),
            cityId = SeedIds.For("city:GJ:Surat"),
            gstin = "24ABCDE1234F1Z5",
            about = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        return new Party(auth, name, company, mobile);
    }

    private static object Quote(Guid productId, decimal quantity = 100, decimal? targetPrice = 120, string quality = "Grade A, 40s count", string? note = "Monthly order") => new
    {
        productId,
        quantity,
        targetPrice,
        quality,
        note,
        deliveryStateId = SeedIds.For("state:MH"),
        deliveryCityId = SeedIds.For("city:MH:Pune"),
        neededBy = (string?)null,
    };

    private static object Counter(decimal quantity = 100, decimal price = 130, string quality = "Grade A, 40s count", string? note = null) =>
        new { quantity, price, quality, note };

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null) =>
        TestAccounts.SendAsync(_client, method, url, token, body);

    private async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected} but got {(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    /// <summary>A seller with one product (MOQ 50 kg, ₹100-150), a buyer, and the buyer's new deal on it.</summary>
    private async Task<(Party Buyer, Party Seller, Guid ProductId, DealDetailDto Deal)> StartAsync(object? quote = null)
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.Token);
        var result = await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, buyer.Token, quote ?? Quote(product.Id)), HttpStatusCode.Created);
        return (buyer, seller, product.Id, result.Deal);
    }

    private async Task<DealDetailDto> ActAsync(Party party, Guid dealId, string action, object? body = null) =>
        await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Post, $"{Deals}/{dealId}/{action}", party.Token, body ?? new { }));

    private async Task AssertConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, await TestAccounts.ProblemCodeAsync(response));
    }

    // ---------- Request a quote ----------

    [Fact]
    public async Task RequestQuote_CreatesAnOpenDeal_WithTheSellerToMove_AndASnapshot()
    {
        var (buyer, seller, productId, deal) = await StartAsync();

        Assert.Matches(@"^JV-\d{6,}$", deal.DealNumber);
        Assert.Equal("Open", deal.Status);
        Assert.Equal("Buyer", deal.MyRole);
        Assert.False(deal.IsMyTurn);
        Assert.Equal([DealActions.Cancel], deal.AvailableActions);
        Assert.Equal("Combed cotton yarn", deal.Product.Title);
        Assert.Equal(productId, deal.Product.ProductId);
        Assert.Equal("kg", deal.Product.UnitSymbol);
        Assert.Equal(50, deal.Product.MinOrderQty);
        Assert.Equal("Pune", deal.DeliveryCityName);
        Assert.Equal(new DealTermsDto(100, 120, "Grade A, 40s count", 12000, false), deal.CurrentTerms);
        Assert.Equal(5, deal.CountersLeft);
        Assert.Equal("Seller", deal.Counterparty.Role);
        Assert.Equal("Surat", deal.Counterparty.CityName);
        Assert.Null(deal.Counterparty.Contact);
        Assert.InRange(deal.ExpiresAt!.Value, DateTime.UtcNow.AddHours(71), DateTime.UtcNow.AddHours(73));

        var sellerView = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", seller.Token));
        Assert.True(sellerView.IsMyTurn);
        Assert.Equal("Seller", sellerView.MyRole);
        Assert.Equal([DealActions.Accept, DealActions.Counter, DealActions.Decline], sellerView.AvailableActions);
        Assert.Equal(1, (await ReadAsync<AttentionCountDto>(await SendAsync(HttpMethod.Get, $"{Deals}/attention-count", seller.Token))).Count);
        Assert.Equal(0, (await ReadAsync<AttentionCountDto>(await SendAsync(HttpMethod.Get, $"{Deals}/attention-count", buyer.Token))).Count);
    }

    [Fact]
    public async Task RequestQuote_NeedsTheBuyerRole_AndNeverOnYourOwnProduct()
    {
        var seller = await RegisterAsync("Seller");
        var both = await RegisterAsync("Buyer", "Seller");
        var product = await CreateProductAsync(_client, seller.Token);
        var own = await CreateProductAsync(_client, both.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await TestAccounts.SendAsync(_client, HttpMethod.Post, Deals, null, Quote(product.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, Deals, seller.Token, Quote(product.Id))).StatusCode);
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Deals, both.Token, Quote(own.Id)), "productId");
        Assert.Equal(HttpStatusCode.Created, (await SendAsync(HttpMethod.Post, Deals, both.Token, Quote(product.Id))).StatusCode);
    }

    [Fact]
    public async Task RequestQuote_OnAPausedOrUnknownProduct_IsNotFound()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.Token);
        await SendAsync(HttpMethod.Post, $"{Products}/{product.Id}/pause", seller.Token);

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(product.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(Guid.NewGuid()))).StatusCode);
    }

    [Fact]
    public async Task RequestQuote_Twice_OpensTheExistingDeal_ButAClosedDealDoesNotBlock()
    {
        var (buyer, seller, productId, deal) = await StartAsync();

        var again = await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(productId, quantity: 999)));
        Assert.True(again.Existing);
        Assert.Equal(deal.Id, again.Deal.Id);
        Assert.Single(again.Deal.Offers);

        await ActAsync(seller, deal.Id, "decline");
        var fresh = await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(productId)), HttpStatusCode.Created);
        Assert.False(fresh.Existing);
        Assert.NotEqual(deal.Id, fresh.Deal.Id);
        Assert.NotEqual(deal.DealNumber, fresh.Deal.DealNumber);
    }

    [Fact]
    public async Task BelowMinimumOrder_IsAllowed_AndFlagged()
    {
        var (buyer, seller, _, deal) = await StartAsync();
        Assert.False(deal.CurrentTerms.IsBelowMoq);

        var product = await CreateProductAsync(_client, seller.Token);
        var below = await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(product.Id, quantity: 20)), HttpStatusCode.Created);

        Assert.True(below.Deal.CurrentTerms.IsBelowMoq);
        Assert.True(below.Deal.Offers[0].IsBelowMoq);
        var sellerView = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{below.Deal.Id}", seller.Token));
        Assert.Equal([DealActions.Accept, DealActions.Counter, DealActions.Decline], sellerView.AvailableActions);
        Assert.Equal("Finalized", (await ActAsync(seller, below.Deal.Id, "accept")).Status);
    }

    [Theory]
    [InlineData("quantity", 0)]
    [InlineData("quantity", -1)]
    [InlineData("targetPrice", 0)]
    [InlineData("targetPrice", 10.123)]
    public async Task RequestQuote_ValidatesAmounts(string field, double value)
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.Token);
        var body = field == "quantity" ? Quote(product.Id, quantity: (decimal)value) : Quote(product.Id, targetPrice: (decimal)value);

        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Deals, buyer.Token, body), field);
    }

    [Fact]
    public async Task RequestQuote_ChecksTheDeliveryCityAndDate()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.Token);

        var wrongCity = await SendAsync(HttpMethod.Post, Deals, buyer.Token, new
        {
            productId = product.Id, quantity = 10, quality = "A",
            deliveryStateId = SeedIds.For("state:GJ"), deliveryCityId = SeedIds.For("city:MH:Pune"),
        });
        var pastDate = await SendAsync(HttpMethod.Post, Deals, buyer.Token, new
        {
            productId = product.Id, quantity = 10, quality = "A",
            deliveryStateId = SeedIds.For("state:MH"), deliveryCityId = SeedIds.For("city:MH:Pune"), neededBy = "2020-01-01",
        });

        await AssertFieldErrorAsync(wrongCity, "deliveryCityId");
        await AssertFieldErrorAsync(pastDate, "neededBy");
    }

    [Fact]
    public async Task QualityAndNote_RejectContactDetails()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.Token);

        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(product.Id, quality: "Grade A, call 98765 43210")), "quality");
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(product.Id, note: "mail me at a@b.com")), "note");
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(product.Id, note: $"From {buyer.Company}")), "note");

        var deal = (await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(product.Id)), HttpStatusCode.Created)).Deal;
        var counter = await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/counter", seller.Token, Counter(note: "see www.myshop.in"));
        await AssertFieldErrorAsync(counter, "note");

        var body = await counter.Content.ReadAsStringAsync();
        Assert.Contains(ContactInfoFilter.Message, body);
    }

    [Fact]
    public async Task Products_RejectContactDetails_InTitleDescriptionAndKeywords()
    {
        var seller = await RegisterAsync("Seller");

        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Products, seller.Token, Product(title: "Yarn - call 9876543210")), "title");
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Products, seller.Token, Product(keywords: ["yarn", "www.yarnshop.com"])), "keywords");
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Products, seller.Token, Product(title: $"{seller.Company} yarn")), "title");

        var product = await CreateProductAsync(_client, seller.Token, Product(title: "Yarn 50 kg 200 mesh"));
        var edit = await SendAsync(HttpMethod.Put, $"{Products}/{product.Id}", seller.Token, new
        {
            title = "Yarn",
            description = "Email orders@yarn.co.in",
            categoryId = SeedIds.For("category:fabrics"),
            priceMin = 100,
            unitId = SeedIds.For("unit:kg"),
            minOrderQty = 50,
            keywords = Array.Empty<string>(),
        });
        await AssertFieldErrorAsync(edit, "description");
    }

    // ---------- Turns and actions ----------

    [Fact]
    public async Task FullNegotiation_SellerCounters_BuyerCounters_SellerAccepts_FinalizesAndLocksTerms()
    {
        var (buyer, seller, _, deal) = await StartAsync();

        var afterSeller = await ActAsync(seller, deal.Id, "counter", Counter(quantity: 100, price: 140, quality: "Grade A", note: "Best I can do"));
        Assert.False(afterSeller.IsMyTurn);
        Assert.Equal([DealActions.Cancel], afterSeller.AvailableActions);
        Assert.Equal(4, afterSeller.CountersLeft);

        var afterBuyer = await ActAsync(buyer, deal.Id, "counter", Counter(quantity: 120, price: 135, quality: "Grade A"));
        Assert.Equal(3, afterBuyer.CountersLeft);
        Assert.Equal(["Superseded", "Superseded", "Pending"], afterBuyer.Offers.Select(o => o.Status));
        Assert.Equal(["Buyer", "Seller", "Buyer"], afterBuyer.Offers.Select(o => o.OfferedBy));

        var finalized = await ActAsync(seller, deal.Id, "accept");
        Assert.Equal("Finalized", finalized.Status);
        Assert.NotNull(finalized.FinalizedAt);
        Assert.Empty(finalized.AvailableActions);
        Assert.Null(finalized.ExpiresAt);
        Assert.Equal(new DealTermsDto(120, 135, "Grade A", 16200, false), finalized.Agreed);
        Assert.Equal("Accepted", finalized.Offers[^1].Status);

        // Locked: nobody can act any more.
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/counter", buyer.Token, Counter()), DealErrorCodes.Closed);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/cancel", buyer.Token, new { }), DealErrorCodes.Closed);

        await factory.WithDbAsync(async db =>
        {
            var stored = await db.Set<Deal>().AsNoTracking().SingleAsync(d => d.Id == deal.Id);
            Assert.Equal((120m, 135m, "Grade A"), (stored.AgreedQuantity!.Value, stored.AgreedPrice!.Value, stored.AgreedQuality!));
            var events = await db.Set<ActivityEvent>().AsNoTracking().Where(e => e.TargetId == deal.Id).Select(e => e.EventType).ToListAsync();
            Assert.Equal(
                new[] { ActivityEventTypes.QuoteRequested, ActivityEventTypes.OfferMade, ActivityEventTypes.OfferMade, ActivityEventTypes.OfferAccepted, ActivityEventTypes.DealFinalized }.Order(),
                events.Order());
        });
    }

    [Fact]
    public async Task OnlyTheOtherParty_CanAnswer_AndTheLatestOfferer_CanOnlyCancel()
    {
        var (buyer, seller, _, deal) = await StartAsync();

        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/accept", buyer.Token, new { }), DealErrorCodes.NotYourTurn);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/counter", buyer.Token, Counter()), DealErrorCodes.NotYourTurn);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/decline", buyer.Token, new { }), DealErrorCodes.NotYourTurn);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/cancel", seller.Token, new { }), DealErrorCodes.NotYourTurn);

        await ActAsync(seller, deal.Id, "counter", Counter());
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/accept", seller.Token, new { }), DealErrorCodes.NotYourTurn);

        var cancelled = await ActAsync(seller, deal.Id, "cancel");
        Assert.Equal("Cancelled", cancelled.Status);
        Assert.NotNull(cancelled.ClosedAt);
        Assert.Equal("Withdrawn", cancelled.Offers[^1].Status);
    }

    [Fact]
    public async Task BuyerCanCancel_BeforeTheSellerResponds()
    {
        var (buyer, seller, _, deal) = await StartAsync();

        var cancelled = await ActAsync(buyer, deal.Id, "cancel");

        Assert.Equal("Cancelled", cancelled.Status);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/accept", seller.Token, new { }), DealErrorCodes.Closed);
    }

    [Fact]
    public async Task Decline_ClosesTheDeal()
    {
        var (buyer, seller, _, deal) = await StartAsync();

        var declined = await ActAsync(seller, deal.Id, "decline");

        Assert.Equal("Declined", declined.Status);
        Assert.Equal("Declined", declined.Offers[0].Status);
        var buyerList = await ReadAsync<PagedListDto>(await SendAsync(HttpMethod.Get, $"{Deals}?bucket=closed", buyer.Token));
        Assert.Contains(buyerList.Items, d => d.Id == deal.Id);
    }

    [Fact]
    public async Task OpenPrice_SellerMustCounterWithAPrice()
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.Token);
        var deal = (await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(product.Id, targetPrice: null)), HttpStatusCode.Created)).Deal;

        Assert.Null(deal.CurrentTerms.PricePerUnit);
        Assert.Null(deal.CurrentTerms.Total);
        var sellerView = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", seller.Token));
        Assert.Equal([DealActions.Counter, DealActions.Decline], sellerView.AvailableActions);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/accept", seller.Token, new { }), DealErrorCodes.PriceRequired);
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/counter", seller.Token, new { quantity = 100, quality = "A" }), "price");

        var priced = await ActAsync(seller, deal.Id, "counter", Counter(price: 125));
        Assert.Equal(12500, priced.CurrentTerms.Total);
    }

    [Fact]
    public async Task CounterCap_LeavesOnlyAcceptAndDecline()
    {
        var (buyer, seller, _, deal) = await StartAsync();
        var parties = new[] { seller, buyer };
        for (var i = 0; i < 5; i++)
        {
            await ActAsync(parties[i % 2], deal.Id, "counter", Counter(price: 130 + i));
        }

        // Five counters: seller, buyer, seller, buyer, seller. The buyer is on turn with none left.
        var view = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", buyer.Token));
        Assert.Equal(0, view.CountersLeft);
        Assert.Equal([DealActions.Accept, DealActions.Decline], view.AvailableActions);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/counter", buyer.Token, Counter()), DealErrorCodes.CounterLimit);
        Assert.Equal("Finalized", (await ActAsync(buyer, deal.Id, "accept")).Status);
    }

    // ---------- Expiry ----------

    [Fact]
    public async Task ExpiredOffer_ClosesTheDeal_OnTheNextVisit_AndBlocksActions()
    {
        var (buyer, seller, _, deal) = await StartAsync();
        await AgeOfferAsync(deal.Id);

        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/accept", seller.Token, new { }), DealErrorCodes.OfferExpired);

        var view = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", buyer.Token));
        Assert.Equal("Expired", view.Status);
        Assert.Equal("Expired", view.Offers[0].Status);
        Assert.Empty(view.AvailableActions);
    }

    [Fact]
    public async Task ExpiryJob_ExpiresDueDeals_LogsAndEmailsBoth()
    {
        var (buyer, seller, _, deal) = await StartAsync();
        await factory.Emails.NextEmailAsync(seller.Email); // the quote request
        await AgeOfferAsync(deal.Id);

        int expired;
        using (var scope = factory.Services.CreateScope())
        {
            expired = await scope.ServiceProvider.GetRequiredService<DealExpiryService>().ExpireDueAsync(null, CancellationToken.None);
        }

        Assert.True(expired >= 1);
        Assert.Contains("expired", (await factory.Emails.NextEmailAsync(buyer.Email)).Subject);
        Assert.Contains("expired", (await factory.Emails.NextEmailAsync(seller.Email)).Subject);
        await factory.WithDbAsync(async db =>
        {
            var stored = await db.Set<Deal>().AsNoTracking().SingleAsync(d => d.Id == deal.Id);
            Assert.Equal(DealStatus.Expired, stored.Status);
            Assert.Null(stored.TurnUserId);
            Assert.True(await db.Set<ActivityEvent>().AnyAsync(e => e.TargetId == deal.Id && e.EventType == ActivityEventTypes.DealExpired));
        });
    }

    private Task AgeOfferAsync(Guid dealId) =>
        factory.WithDbAsync(db => db.Set<DealOffer>().Where(o => o.DealId == dealId && o.Status == OfferStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));

    // ---------- Membership and lists ----------

    [Fact]
    public async Task NonMembers_GetNotFound_Everywhere()
    {
        var (_, _, _, deal) = await StartAsync();
        var stranger = await RegisterAsync("Buyer", "Seller");

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", stranger.Token)).StatusCode);
        foreach (var action in new[] { "accept", "decline", "cancel" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/{action}", stranger.Token, new { })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/counter", stranger.Token, Counter())).StatusCode);
        var list = await ReadAsync<PagedListDto>(await SendAsync(HttpMethod.Get, $"{Deals}?bucket=waitingOnThem", stranger.Token));
        Assert.DoesNotContain(list.Items, d => d.Id == deal.Id);
    }

    [Fact]
    public async Task Buckets_SplitDealsByWhoseMoveItIs()
    {
        var (buyer, seller, _, deal) = await StartAsync();

        async Task<Guid[]> BucketAsync(Party party, string bucket) =>
            (await ReadAsync<PagedListDto>(await SendAsync(HttpMethod.Get, $"{Deals}?bucket={bucket}", party.Token))).Items.Select(i => i.Id).ToArray();

        Assert.Contains(deal.Id, await BucketAsync(seller, DealBuckets.NeedsMyAction));
        Assert.Contains(deal.Id, await BucketAsync(buyer, DealBuckets.WaitingOnThem));
        Assert.DoesNotContain(deal.Id, await BucketAsync(buyer, DealBuckets.NeedsMyAction));

        await ActAsync(seller, deal.Id, "accept");
        Assert.Contains(deal.Id, await BucketAsync(buyer, DealBuckets.Finalized));
        Assert.Contains(deal.Id, await BucketAsync(seller, DealBuckets.Finalized));
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Get, $"{Deals}?bucket=everything", buyer.Token), "bucket");
    }

    [Fact]
    public async Task OneUser_CanBeBuyerInOneDeal_AndSellerInAnother()
    {
        var both = await RegisterAsync("Buyer", "Seller");
        var otherSeller = await RegisterAsync("Seller");
        var otherBuyer = await RegisterAsync("Buyer");
        var theirProduct = await CreateProductAsync(_client, otherSeller.Token);
        var myProduct = await CreateProductAsync(_client, both.Token);

        var asBuyer = (await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, both.Token, Quote(theirProduct.Id)), HttpStatusCode.Created)).Deal;
        var asSeller = (await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, otherBuyer.Token, Quote(myProduct.Id)), HttpStatusCode.Created)).Deal;

        Assert.Equal("Buyer", asBuyer.MyRole);
        Assert.Equal("Seller", (await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{asSeller.Id}", both.Token))).MyRole);
    }

    // ---------- Anonymity ----------

    [Fact]
    public async Task BeforeFinalization_NoResponseIdentifiesTheOtherParty()
    {
        var (buyer, seller, _, deal) = await StartAsync();
        await ActAsync(seller, deal.Id, "counter", Counter());

        foreach (var (party, other) in new[] { (buyer, seller), (seller, buyer) })
        {
            foreach (var url in new[] { $"{Deals}/{deal.Id}", $"{Deals}?bucket={DealBuckets.NeedsMyAction}", $"{Deals}?bucket={DealBuckets.WaitingOnThem}" })
            {
                var json = await (await SendAsync(HttpMethod.Get, url, party.Token)).Content.ReadAsStringAsync();
                AssertNoIdentity(json, other);
            }
        }

        // Closed but not finalized: still anonymous.
        var declined = await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/decline", buyer.Token, new { });
        AssertNoIdentity(await declined.Content.ReadAsStringAsync(), seller);
    }

    [Fact]
    public async Task AfterFinalization_BothSeeTheOthersFullDetails()
    {
        var (buyer, seller, _, deal) = await StartAsync();
        await ActAsync(seller, deal.Id, "accept");

        var buyerView = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", buyer.Token));
        var sellerView = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", seller.Token));

        Assert.Equal(new ContactDetailsDto(seller.FullName, seller.Company, seller.Mobile, seller.Email, "24ABCDE1234F1Z5", "Surat", "Gujarat"), buyerView.Counterparty.Contact);
        Assert.Equal(buyer.FullName, sellerView.Counterparty.Contact!.FullName);
        Assert.Equal(buyer.Email, sellerView.Counterparty.Contact.Email);
    }

    private static void AssertNoIdentity(string json, Party other)
    {
        var names = TestJson.PropertyNames(json);
        foreach (var field in IdentityFields)
        {
            Assert.DoesNotContain(field, names);
        }

        Assert.DoesNotContain(other.FullName, json);
        Assert.DoesNotContain(other.Company, json);
        Assert.DoesNotContain(other.Mobile, json);
        Assert.DoesNotContain(other.Email, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(other.Id.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("24ABCDE1234F1Z5", json);
    }

    // ---------- Snapshot ----------

    [Fact]
    public async Task EditingTheProduct_NeverChangesAnExistingDeal()
    {
        var (buyer, seller, productId, deal) = await StartAsync();

        var edit = await SendAsync(HttpMethod.Put, $"{Products}/{productId}", seller.Token, new
        {
            title = "Renamed yarn",
            categoryId = SeedIds.For("category:spices"),
            priceMin = 999,
            priceMax = 1999,
            unitId = SeedIds.For("unit:kg"),
            minOrderQty = 5000,
            keywords = Array.Empty<string>(),
        });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);

        var view = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", buyer.Token));
        Assert.Equal(deal.Product, view.Product);
        Assert.False(view.CurrentTerms.IsBelowMoq);
    }

    // ---------- Emails ----------

    [Fact]
    public async Task Emails_GoToWhoeverMovesNext_AndToBothWhenFinalized_WithoutIdentities()
    {
        var (buyer, seller, _, deal) = await StartAsync();

        var request = await factory.Emails.NextEmailAsync(seller.Email);
        Assert.Contains(deal.DealNumber, request.Subject);
        Assert.Contains($"https://app.test/deals/{deal.Id}", request.TextBody);
        Assert.Contains("Combed cotton yarn", request.TextBody);

        await ActAsync(seller, deal.Id, "counter", Counter());
        var counter = await factory.Emails.NextEmailAsync(buyer.Email);
        await factory.Emails.AssertNoNewEmailAsync(seller.Email);

        await ActAsync(buyer, deal.Id, "accept");
        var toBuyer = await factory.Emails.NextEmailAsync(buyer.Email);
        var toSeller = await factory.Emails.NextEmailAsync(seller.Email);
        Assert.Contains("finalized", toBuyer.Subject);

        foreach (var email in new[] { request, counter, toBuyer, toSeller })
        {
            foreach (var party in new[] { buyer, seller })
            {
                var content = email.Subject + email.TextBody + email.HtmlBody;
                Assert.DoesNotContain(party.FullName, content);
                Assert.DoesNotContain(party.Company, content);
                Assert.DoesNotContain(party.Mobile, content);
                Assert.DoesNotContain(party.Email, email.TextBody + email.HtmlBody, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("24ABCDE1234F1Z5", content);
            }
        }
    }

    // ---------- Daily cap ----------

    [Fact]
    public async Task QuoteRequests_AreCappedPerBuyerPerDay()
    {
        var (buyer, seller, productId, _) = await StartAsync();
        var other = await CreateProductAsync(_client, seller.Token);

        // 19 more (closed) deals today makes 20, the default cap.
        await factory.WithDbAsync(async db =>
        {
            var template = await db.Set<Deal>().AsNoTracking().FirstAsync(d => d.BuyerUserId == buyer.Id);
            for (var i = 0; i < 19; i++)
            {
                db.Add(new Deal
                {
                    ProductId = productId,
                    BuyerUserId = buyer.Id,
                    SellerUserId = seller.Id,
                    Status = DealStatus.Declined,
                    DeliveryStateId = template.DeliveryStateId,
                    DeliveryCityId = template.DeliveryCityId,
                    ProductTitle = template.ProductTitle,
                    ProductCategoryId = template.ProductCategoryId,
                    ProductCategoryName = template.ProductCategoryName,
                    UnitId = template.UnitId,
                    UnitSymbol = template.UnitSymbol,
                    ProductPriceMin = template.ProductPriceMin,
                    ProductMinOrderQty = template.ProductMinOrderQty,
                    LastActivityAt = DateTime.UtcNow,
                    ClosedAt = DateTime.UtcNow,
                });
            }

            await db.SaveChangesAsync();
        });

        var response = await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(other.Id));

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(DealErrorCodes.TooManyRequests, await TestAccounts.ProblemCodeAsync(response));

        // Opening the existing open deal still works at the cap.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(productId))).StatusCode);
    }

    // ---------- Admin ----------

    [Fact]
    public async Task AdminEndpoints_NeedAdmin_AndShowIdentities()
    {
        var (buyer, seller, _, deal) = await StartAsync();
        var admin = await AdminTokenAsync();

        foreach (var url in new[] { "/api/v1/admin/deals", $"/api/v1/admin/deals/{deal.Id}", $"/api/v1/admin/deals/{deal.Id}/summary" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, url, buyer.Token)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await TestAccounts.SendAsync(_client, HttpMethod.Get, url, null)).StatusCode);
        }

        var detail = await ReadAsync<AdminDealDetailDto>(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals/{deal.Id}", admin));
        Assert.Equal(buyer.FullName, detail.Buyer.FullName);
        Assert.Equal(seller.Mobile, detail.Seller.Mobile);
        Assert.Single(detail.Offers);
        await AssertConflictAsync(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals/{deal.Id}/summary", admin), DealErrorCodes.NotFinalized);

        await ActAsync(seller, deal.Id, "counter", Counter(quantity: 200, price: 110));
        await ActAsync(buyer, deal.Id, "accept");
        var summary = await ReadAsync<AdminDealSummaryDto>(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals/{deal.Id}/summary", admin));
        Assert.Equal((200m, 110m, 22000m, 2, "INR"), (summary.AgreedQuantity, summary.AgreedPrice, summary.TotalValue, summary.Rounds, summary.Currency));
        Assert.Equal(seller.Company, summary.Seller.CompanyName);

        var list = await ReadAsync<AdminListDto>(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals?status=Finalized&stateId={SeedIds.For("state:MH")}&pageSize=50", admin));
        Assert.Contains(list.Items, d => d.Id == deal.Id);
        var otherState = await ReadAsync<AdminListDto>(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals?stateId={SeedIds.For("state:KA")}&pageSize=50", admin));
        Assert.DoesNotContain(otherState.Items, d => d.Id == deal.Id);
        var byCategory = await ReadAsync<AdminListDto>(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals?categoryId={SeedIds.For("category:textiles")}&status=Finalized&pageSize=50", admin));
        Assert.Contains(byCategory.Items, d => d.Id == deal.Id);
    }

    private async Task<string> AdminTokenAsync()
    {
        var email = TestAccounts.UniqueEmail();
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, FullName = "Site Admin", ConsentAcceptedAt = DateTime.UtcNow };
            Assert.True((await users.CreateAsync(user, TestAccounts.Password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, AppRoles.Admin)).Succeeded);
        }

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = TestAccounts.Password });
        return (await login.Content.ReadFromJsonAsync<AuthResponse>())!.AccessToken;
    }

    // ---------- Reports ----------

    [Fact]
    public async Task Reports_ByMembersAndBuyers_OncePerTarget()
    {
        var (buyer, seller, productId, deal) = await StartAsync();
        var stranger = await RegisterAsync("Buyer");
        var sellerOnly = await RegisterAsync("Seller");
        const string url = "/api/v1/reports";

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(HttpMethod.Post, url, seller.Token, new { targetType = "Deal", targetId = deal.Id, reason = "Spam" })).StatusCode);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, url, seller.Token, new { targetType = "Deal", targetId = deal.Id, reason = "Other" }), "REPORT_EXISTS");
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, url, stranger.Token, new { targetType = "Deal", targetId = deal.Id, reason = "Spam" })).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await SendAsync(HttpMethod.Post, url, stranger.Token, new { targetType = "Product", targetId = productId, reason = "ContactDetails", details = "Phone in photo" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, url, sellerOnly.Token, new { targetType = "Product", targetId = productId, reason = "Spam" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, url, seller.Token, new { targetType = "Product", targetId = productId, reason = "Spam" })).StatusCode);
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, url, buyer.Token, new { targetType = "Product", targetId = productId, reason = "Boring" }), "reason");
    }

    private sealed record PagedListDto(List<DealSummaryDto> Items, int Page, int PageSize, int TotalCount);

    private sealed record AdminListDto(List<AdminDealListItemDto> Items, int Page, int PageSize, int TotalCount);
}
