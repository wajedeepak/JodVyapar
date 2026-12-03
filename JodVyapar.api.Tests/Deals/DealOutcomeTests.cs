using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Features.Admin;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests.Deals;

/// <summary>
/// After finalization: the outcome (either party, last write wins, logged), the one-time reminder, the admin
/// outcome filter, CSV, history and metrics, and the PDF summary for members and admins.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DealOutcomeTests(ApiFactory factory)
{
    private const string Deals = "/api/v1/deals";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client = factory.CreateClient();

    private sealed record Party(AuthResponse Auth, string FullName, string Company)
    {
        public string Token => Auth.AccessToken;
        public Guid Id => Auth.User.Id;
        public string Email => Auth.User.Email;
    }

    private async Task<Party> RegisterAsync(string role, string? fullName = null)
    {
        var auth = await TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), [role]);
        var suffix = new string(Guid.NewGuid().ToString("N")[..6].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))).ToArray());
        var name = fullName ?? $"Person {suffix}";
        var company = $"Firm {suffix} Traders";
        var update = await SendAsync(HttpMethod.Put, "/api/v1/profile/me", auth.AccessToken, new
        {
            fullName = name,
            companyName = company,
            mobile = "9876543210",
            stateId = SeedIds.For("state:GJ"),
            cityId = SeedIds.For("city:GJ:Surat"),
            gstin = "24ABCDE1234F1Z5",
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        return new Party(auth, name, company);
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token, object? body = null) =>
        TestAccounts.SendAsync(_client, method, url, token, body);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected} but got {(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    /// <summary>A buyer's quote at ₹120 for 100 kg, open (seller to move).</summary>
    private async Task<(Party Buyer, Party Seller, DealDetailDto Deal)> OpenDealAsync(string? buyerName = null)
    {
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer", buyerName);
        var product = await CreateProductAsync(_client, seller.Token);
        var result = await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, Deals, buyer.Token, new
        {
            productId = product.Id,
            quantity = 100,
            targetPrice = 120,
            quality = "Grade A",
            note = (string?)null,
            deliveryStateId = SeedIds.For("state:MH"),
            deliveryCityId = SeedIds.For("city:MH:Pune"),
            neededBy = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)).ToString("yyyy-MM-dd"),
        }), HttpStatusCode.Created);
        return (buyer, seller, result.Deal);
    }

    /// <summary>The seller accepts the quote: 100 kg at ₹120, ₹12,000.</summary>
    private async Task<(Party Buyer, Party Seller, DealDetailDto Deal)> FinalizedDealAsync(string? buyerName = null)
    {
        var (buyer, seller, deal) = await OpenDealAsync(buyerName);
        var finalized = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Post, $"{Deals}/{deal.Id}/accept", seller.Token, new { }));
        Assert.Equal("Finalized", finalized.Status);
        return (buyer, seller, finalized);
    }

    private Task<HttpResponseMessage> SetOutcomeAsync(Party party, Guid dealId, string outcome, string? reason = null) =>
        SendAsync(HttpMethod.Post, $"{Deals}/{dealId}/outcome", party.Token, new { outcome, reason });

    // ===================== Outcome =====================

    [Fact]
    public async Task Outcome_OnlyOnFinalizedDeals()
    {
        var (buyer, _, deal) = await OpenDealAsync();

        var response = await SetOutcomeAsync(buyer, deal.Id, "Completed");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(DealErrorCodes.NotFinalized, await TestAccounts.ProblemCodeAsync(response));
        Assert.False(deal.Outcome.CanSet);
    }

    [Fact]
    public async Task Outcome_EitherPartyCanSetIt_LastWriteWins_AndEveryChangeIsLogged()
    {
        var (buyer, seller, deal) = await FinalizedDealAsync();
        Assert.Equal(("None", true), (deal.Outcome.Status, deal.Outcome.CanSet));

        var byBuyer = await ReadAsync<DealDetailDto>(await SetOutcomeAsync(buyer, deal.Id, "Completed"));
        Assert.Equal(("Completed", "Buyer", true), (byBuyer.Outcome.Status, byBuyer.Outcome.SetBy, byBuyer.Outcome.IsMine));

        var bySeller = await ReadAsync<DealDetailDto>(await SetOutcomeAsync(seller, deal.Id, "fellthrough", "Payment terms changed later."));
        Assert.Equal(("FellThrough", "Payment terms changed later.", "Seller", true), (bySeller.Outcome.Status, bySeller.Outcome.Reason, bySeller.Outcome.SetBy, bySeller.Outcome.IsMine));

        var buyerView = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}", buyer.Token));
        Assert.Equal(("FellThrough", false), (buyerView.Outcome.Status, buyerView.Outcome.IsMine));
        Assert.Equal("Finalized", buyerView.Status);

        // The same outcome and reason again changes and logs nothing.
        await ReadAsync<DealDetailDto>(await SetOutcomeAsync(seller, deal.Id, "FellThrough", "Payment terms changed later."));

        var events = await factory.WithDbResultAsync(db => db.Set<ActivityEvent>()
            .Where(e => e.EventType == ActivityEventTypes.OutcomeSet && e.TargetId == deal.Id)
            .OrderBy(e => e.CreatedAt)
            .Select(e => e.Metadata!)
            .ToListAsync());
        Assert.Equal(2, events.Count);
        Assert.Contains("\"previous\":\"None\"", events[0]);
        Assert.Contains("\"outcome\":\"Completed\"", events[0]);
        Assert.Contains("\"previous\":\"Completed\"", events[1]);
        Assert.Contains("\"outcome\":\"FellThrough\"", events[1]);

        var list = await ReadAsync<PagedResult<DealSummaryDto>>(await SendAsync(HttpMethod.Get, $"{Deals}?bucket=finalized&pageSize=50", buyer.Token));
        Assert.Equal("FellThrough", list.Items.Single(d => d.Id == deal.Id).Outcome);
    }

    [Fact]
    public async Task Outcome_NonMembersGet404()
    {
        var (_, _, deal) = await FinalizedDealAsync();
        var stranger = await RegisterAsync("Buyer");

        Assert.Equal(HttpStatusCode.NotFound, (await SetOutcomeAsync(stranger, deal.Id, "Completed")).StatusCode);
    }

    [Fact]
    public async Task Outcome_ReasonRules()
    {
        var (buyer, _, deal) = await FinalizedDealAsync();

        await AssertFieldErrorAsync(await SetOutcomeAsync(buyer, deal.Id, "FellThrough"), "reason");
        await AssertFieldErrorAsync(await SetOutcomeAsync(buyer, deal.Id, "FellThrough", new string('x', 201)), "reason");
        await AssertFieldErrorAsync(await SetOutcomeAsync(buyer, deal.Id, "FellThrough", "Call me on 98765 43210"), "reason");
        await AssertFieldErrorAsync(await SetOutcomeAsync(buyer, deal.Id, "FellThrough", $"Talk to {buyer.Company}"), "reason");
        await AssertFieldErrorAsync(await SetOutcomeAsync(buyer, deal.Id, "None"), "outcome");
        await AssertFieldErrorAsync(await SetOutcomeAsync(buyer, deal.Id, "Maybe"), "outcome");

        // A reason is optional for Completed.
        var completed = await ReadAsync<DealDetailDto>(await SetOutcomeAsync(buyer, deal.Id, "Completed"));
        Assert.Null(completed.Outcome.Reason);
    }

    // ===================== Reminder =====================

    [Fact]
    public async Task Reminder_IsSentOnce_ToBothParties_AfterSevenDaysWithoutAnOutcome()
    {
        var (buyer, seller, due) = await FinalizedDealAsync();
        var (_, _, recent) = await FinalizedDealAsync();
        var (reported, _, alreadySet) = await FinalizedDealAsync();
        await ReadAsync<DealDetailDto>(await SetOutcomeAsync(reported, alreadySet.Id, "Completed"));
        var old = DateTime.UtcNow.AddDays(-8);
        await factory.WithDbAsync(db => db.Set<Deal>().Where(d => d.Id == due.Id || d.Id == alreadySet.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.FinalizedAt, old)));

        await RunReminderAsync();
        await RunReminderAsync();

        var stamps = await factory.WithDbResultAsync(db => db.Set<Deal>()
            .Where(d => d.Id == due.Id || d.Id == recent.Id || d.Id == alreadySet.Id)
            .ToDictionaryAsync(d => d.Id, d => d.OutcomeReminderSentAt));
        Assert.NotNull(stamps[due.Id]);
        Assert.Null(stamps[recent.Id]);
        Assert.Null(stamps[alreadySet.Id]);

        await Task.Delay(300); // the outbox delivers in the background
        foreach (var party in new[] { buyer, seller })
        {
            var reminders = factory.Emails.AllTo(party.Email).Where(m => m.Subject.StartsWith("Did deal", StringComparison.Ordinal)).ToList();
            var reminder = Assert.Single(reminders);
            Assert.Contains(due.DealNumber, reminder.TextBody);
            Assert.DoesNotContain(buyer.FullName, reminder.TextBody);
            Assert.DoesNotContain(seller.Company, reminder.TextBody);
        }
    }

    private async Task RunReminderAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DealOutcomeReminderService>().SendDueAsync(CancellationToken.None);
    }

    // ===================== Admin =====================

    [Fact]
    public async Task Admin_FiltersExportsAndShowsTheOutcomeHistory()
    {
        var (buyer, seller, deal) = await FinalizedDealAsync();
        var (_, _, notReported) = await FinalizedDealAsync();
        var admin = await TestAccounts.CreateAdminAsync(_client, factory);
        await ReadAsync<DealDetailDto>(await SetOutcomeAsync(buyer, deal.Id, "Completed"));
        await ReadAsync<DealDetailDto>(await SetOutcomeAsync(seller, deal.Id, "FellThrough", "Quality issue on delivery."));
        var party = Uri.EscapeDataString(buyer.Company);

        var fellThrough = await ReadAsync<PagedResult<AdminDealListItemDto>>(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals?outcome=FellThrough&party={party}", admin.Token));
        var completed = await ReadAsync<PagedResult<AdminDealListItemDto>>(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals?outcome=Completed&party={party}", admin.Token));
        Assert.Equal([deal.Id], fellThrough.Items.Select(d => d.Id));
        Assert.Empty(completed.Items);
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Get, "/api/v1/admin/deals?outcome=Maybe", admin.Token), "outcome");

        var detail = await ReadAsync<AdminDealDetailDto>(await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals/{deal.Id}", admin.Token));
        Assert.Equal(("FellThrough", "Quality issue on delivery.", "Seller"), (detail.Outcome, detail.OutcomeReason, detail.OutcomeSetBy));
        Assert.Equal(
            [("Buyer", "None", "Completed"), ("Seller", "Completed", "FellThrough")],
            detail.OutcomeHistory.Select(h => (h.SetBy, h.Previous!, h.Outcome!)));

        var csv = await (await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals/export.csv?status=Finalized&party={party}", admin.Token)).Content.ReadAsStringAsync();
        Assert.Contains("Outcome,Outcome reason", csv);
        Assert.Contains("Fell through,Quality issue on delivery.", csv);

        var notReportedCsv = await (await SendAsync(HttpMethod.Get, $"/api/v1/admin/deals/export.csv?dealNumber={notReported.DealNumber}", admin.Token)).Content.ReadAsStringAsync();
        Assert.Contains("Not reported", notReportedCsv);
    }

    [Fact]
    public async Task AdminMetrics_CountCompletedFellThroughAndNotReported()
    {
        // Three deals finalized in 1-7 April 2020 (a week no other test writes to): completed, fell through, not reported.
        var (buyer, seller, a) = await FinalizedDealAsync();
        var (_, _, b) = await FinalizedDealAsync();
        var (_, _, c) = await FinalizedDealAsync();
        var admin = await TestAccounts.CreateAdminAsync(_client, factory);
        var inPeriod = new DateTime(2020, 4, 3, 6, 0, 0, DateTimeKind.Utc);
        await factory.WithDbAsync(async db =>
        {
            var ids = new[] { a.Id, b.Id, c.Id };
            await db.Set<Deal>().Where(d => ids.Contains(d.Id)).ExecuteUpdateAsync(s => s
                .SetProperty(d => d.CreatedAt, inPeriod.AddDays(-1))
                .SetProperty(d => d.FinalizedAt, inPeriod));
            await db.Set<Deal>().Where(d => d.Id == a.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Outcome, DealOutcome.Completed));
            await db.Set<Deal>().Where(d => d.Id == b.Id).ExecuteUpdateAsync(s => s
                .SetProperty(d => d.Outcome, DealOutcome.FellThrough)
                .SetProperty(d => d.OutcomeReason, "Changed plans"));
        });

        var metrics = await ReadAsync<DealMetricsDto>(await SendAsync(HttpMethod.Get, "/api/v1/admin/metrics/deals?from=2020-04-01&to=2020-04-07", admin.Token));

        Assert.Equal((3, 1, 1, 1, 0.5), (metrics.FinalizedDeals, metrics.CompletedDeals, metrics.FellThroughDeals, metrics.OutcomeNotReported, metrics.CompletionRate));
    }

    // ===================== PDF summary =====================

    [Fact]
    public async Task SummaryPdf_ForBothMembersAndAdmins_WithPdfHeaders()
    {
        var (buyer, seller, deal) = await FinalizedDealAsync();
        var admin = await TestAccounts.CreateAdminAsync(_client, factory);

        foreach (var token in new[] { buyer.Token, seller.Token, admin.Token })
        {
            var response = await SendAsync(HttpMethod.Get, $"{Deals}/{deal.Id}/summary.pdf", token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal($"JodVyapar-Deal-{deal.DealNumber}.pdf", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString());

            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.True(bytes.Length > 1000, "The PDF looks empty.");
            Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
            Assert.Contains("%%EOF", System.Text.Encoding.ASCII.GetString(bytes, bytes.Length - 32, 32));
        }
    }

    [Fact]
    public async Task SummaryPdf_404ForStrangers_AndForDealsNotFinalized()
    {
        var (buyer, _, open) = await OpenDealAsync();
        var (_, _, finalized) = await FinalizedDealAsync();
        var admin = await TestAccounts.CreateAdminAsync(_client, factory);
        var stranger = await RegisterAsync("Buyer");

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"{Deals}/{open.Id}/summary.pdf", buyer.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"{Deals}/{open.Id}/summary.pdf", admin.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"{Deals}/{finalized.Id}/summary.pdf", stranger.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"{Deals}/{Guid.NewGuid()}/summary.pdf", admin.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Get, $"{Deals}/{finalized.Id}/summary.pdf", null)).StatusCode);
    }

    [Fact]
    public async Task SummaryModel_HasTheAgreedTermsAndBothIdentities_AndTheOutcome()
    {
        var (buyer, seller, deal) = await FinalizedDealAsync(buyerName: "राम कुमार");
        await ReadAsync<DealDetailDto>(await SetOutcomeAsync(seller, deal.Id, "Completed"));

        using var scope = factory.Services.CreateScope();
        var summaries = scope.ServiceProvider.GetRequiredService<DealSummaryService>();
        var (access, summary) = await summaries.GetAsync(deal.Id, buyer.Id, CancellationToken.None);

        Assert.Equal(DealSummaryAccess.Ok, access);
        Assert.Equal((100m, 120m, 12000m, "kg", "Grade A", 1), (summary!.AgreedQuantity, summary.AgreedPrice, summary.TotalValue, summary.UnitSymbol, summary.AgreedQuality, summary.Rounds));
        Assert.Equal(("राम कुमार", buyer.Company, buyer.Email, "24ABCDE1234F1Z5"), (summary.Buyer.FullName, summary.Buyer.CompanyName, summary.Buyer.Email, summary.Buyer.Gstin));
        Assert.Equal((seller.FullName, seller.Company), (summary.Seller.FullName, summary.Seller.CompanyName));
        Assert.Equal(("Pune", "Maharashtra", "Completed"), (summary.DeliveryCityName, summary.DeliveryStateName, summary.Outcome));
        Assert.NotNull(summary.NeededBy);

        // Devanagari names and the rupee sign render with the bundled fonts.
        var pdf = DealSummaryPdf.Render(summary, DateTime.UtcNow);
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(pdf, 0, 5));
        Assert.Equal("₹12,000.00", DealSummaryPdf.Rupees(12000m));
        Assert.Equal("₹12,34,567.50", DealSummaryPdf.Rupees(1234567.5m));

        // Before finalization there is no summary at all, so no identities.
        var (_, _, open) = await OpenDealAsync();
        Assert.Equal(DealSummaryAccess.NotFinalized, (await summaries.GetAsync(open.Id, null, CancellationToken.None)).Access);
    }
}
