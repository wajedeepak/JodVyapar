using System.Net;
using System.Text.Json;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using Microsoft.EntityFrameworkCore;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests.Deals;

/// <summary>
/// Identities stay hidden until a deal is Finalized: walks deals through every status (Open on each side, Declined,
/// Cancelled, Expired, Finalized) and checks every response either party gets (detail, lists, attention count, the
/// 409 of a refused action) and every email, for the other party's id, name, company, email, mobile and GSTIN.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DealIdentityTests(ApiFactory factory)
{
    private const string Deals = "/api/v1/deals";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Buckets = ["needsMyAction", "waitingOnThem", "finalized", "closed"];

    private readonly HttpClient _client = factory.CreateClient();

    private sealed record Party(AuthResponse Auth, string FullName, string Company, string Mobile, string Gstin)
    {
        public string Token => Auth.AccessToken;
        public Guid Id => Auth.User.Id;
        public string Email => Auth.User.Email;

        public IEnumerable<string> Identity => [Id.ToString(), FullName, Company, Email, Mobile, Gstin];
    }

    private static string Letters(int n) => new(Guid.NewGuid().ToString("N")[..n].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))).ToArray());

    private async Task<Party> RegisterAsync(string role, string gstin)
    {
        var auth = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), [role]);
        var suffix = Letters(6);
        var party = new Party(auth, $"Person {suffix}", $"Firm {suffix} Traders", $"9{Random.Shared.NextInt64(100_000_000, 999_999_999)}", gstin);
        var update = await TestAccounts.SendAsync(_client, HttpMethod.Put, "/api/v1/profile/me", auth.AccessToken, new
        {
            fullName = party.FullName,
            companyName = party.Company,
            mobile = party.Mobile,
            stateId = SeedIds.For("state:GJ"),
            cityId = SeedIds.For("city:GJ:Surat"),
            gstin,
            about = (string?)null,
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        return party;
    }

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

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null) =>
        TestAccounts.SendAsync(_client, method, url, token, body);

    private async Task<Guid> StartAsync(Party buyer, Party seller)
    {
        var product = await CreateProductAsync(_client, seller.Token);
        var response = await SendAsync(HttpMethod.Post, Deals, buyer.Token, Quote(product.Id));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonSerializer.Deserialize<QuoteRequestResultDto>(await response.Content.ReadAsStringAsync(), Json)!.Deal.Id;
    }

    private async Task ActAsync(Party party, Guid dealId, string action, object? body = null)
    {
        var response = await SendAsync(HttpMethod.Post, $"{Deals}/{dealId}/{action}", party.Token, body ?? new { });
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{action}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>Everything this party can read about the deal: detail, every list bucket and the attention count.</summary>
    private async Task<List<string>> ViewsAsync(Party party, Guid dealId)
    {
        var bodies = new List<string>();
        foreach (var url in Buckets.Select(b => $"{Deals}?bucket={b}").Prepend($"{Deals}/{dealId}").Append($"{Deals}/attention-count"))
        {
            var response = await SendAsync(HttpMethod.Get, url, party.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync());
        }

        return bodies;
    }

    private static void AssertHidden(IEnumerable<string> bodies, Party other, string when, bool json = true)
    {
        foreach (var body in bodies)
        {
            foreach (var value in other.Identity)
            {
                Assert.False(body.Contains(value, StringComparison.OrdinalIgnoreCase), $"{when}: the other party's '{value}' is in {body}");
            }

            if (!json)
            {
                continue;
            }

            var names = TestJson.PropertyNames(body);
            foreach (var field in new[] { "fullname", "companyname", "mobile", "email", "gstin", "userid", "buyeruserid", "selleruserid" })
            {
                Assert.False(names.Contains(field), $"{when}: field '{field}' in {body}");
            }
        }
    }

    private async Task AssertBothHiddenAsync(Party buyer, Party seller, Guid dealId, string when)
    {
        AssertHidden(await ViewsAsync(buyer, dealId), seller, $"{when} (buyer's view)");
        AssertHidden(await ViewsAsync(seller, dealId), buyer, $"{when} (seller's view)");
    }

    [Fact]
    public async Task NoResponseOrEmail_IdentifiesTheOtherParty_UntilTheDealIsFinalized()
    {
        var buyer = await RegisterAsync("Buyer", "27PQRST6789K1Z2");
        var seller = await RegisterAsync("Seller", "24ABCDE1234F1Z5");

        // Open, the seller to move; then Open, the buyer to move (after a counter); then Declined.
        var declined = await StartAsync(buyer, seller);
        await AssertBothHiddenAsync(buyer, seller, declined, "Open, seller's turn");
        await ActAsync(seller, declined, "counter", new { quantity = 100m, price = 130m, quality = "Grade A", note = (string?)null });
        await AssertBothHiddenAsync(buyer, seller, declined, "Open, buyer's turn");
        await ActAsync(buyer, declined, "decline");
        await AssertBothHiddenAsync(buyer, seller, declined, "Declined");

        // A refused action on a closed deal (409) says nothing about the other party either.
        var refused = await SendAsync(HttpMethod.Post, $"{Deals}/{declined}/accept", buyer.Token, new { });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        AssertHidden([await refused.Content.ReadAsStringAsync()], seller, "409 on a closed deal");

        // Cancelled by the buyer (who made the latest offer).
        var cancelled = await StartAsync(buyer, seller);
        await ActAsync(buyer, cancelled, "cancel");
        await AssertBothHiddenAsync(buyer, seller, cancelled, "Cancelled");

        // Expired (the pending offer's time ran out; the next read closes it).
        var expired = await StartAsync(buyer, seller);
        await factory.WithDbAsync(db => db.Set<DealOffer>().Where(o => o.DealId == expired && o.Status == OfferStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));
        await AssertBothHiddenAsync(buyer, seller, expired, "Expired");
        Assert.Equal("Expired", JsonSerializer.Deserialize<DealDetailDto>((await ViewsAsync(buyer, expired))[0], Json)!.Status);

        // Finalized: now (and only now) each sees the other's contact details on that deal.
        var finalized = await StartAsync(buyer, seller);
        await ActAsync(seller, finalized, "accept");
        var buyerView = (await ViewsAsync(buyer, finalized))[0];
        var sellerView = (await ViewsAsync(seller, finalized))[0];
        Assert.Contains(seller.FullName, buyerView);
        Assert.Contains(seller.Company, buyerView);
        Assert.Contains(seller.Mobile, buyerView);
        Assert.Contains(buyer.FullName, sellerView);
        Assert.Contains(buyer.Company, sellerView);

        // Emails (request, counter, declined, cancelled, expired, finalized) never name or contact the other party.
        await Task.Delay(500); // the outbox sends in the background
        var buyerEmails = factory.Emails.AllTo(buyer.Email);
        var sellerEmails = factory.Emails.AllTo(seller.Email);
        Assert.NotEmpty(buyerEmails.Where(e => e.Subject.Contains("finalized", StringComparison.OrdinalIgnoreCase)));
        AssertHidden(buyerEmails.Select(e => e.Subject + e.HtmlBody + e.TextBody), seller, "email to the buyer", json: false);
        AssertHidden(sellerEmails.Select(e => e.Subject + e.HtmlBody + e.TextBody), buyer, "email to the seller", json: false);
    }
}
