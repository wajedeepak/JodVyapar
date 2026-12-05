using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JodVyapar.Api.Features.Admin;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using JodVyapar.Api.Features.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests.Admin;

/// <summary>Admin authorization, suspension, product hiding, reports, categories, the CSV export and the audit log.</summary>
[Collection(ApiCollection.Name)]
public sealed class AdminTests(ApiFactory factory)
{
    private const string Admin = "/api/v1/admin";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string Id = Guid.NewGuid().ToString();

    private readonly HttpClient _client = factory.CreateClient();

    private Task<AuthResponse> RegisterAsync(params string[] roles) =>
        TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), roles);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token, object? body = null) =>
        TestAccounts.SendAsync(_client, method, url, token, body);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected} but got {(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, await TestAccounts.ProblemCodeAsync(response));
    }

    private static object Quote(Guid productId) => new
    {
        productId,
        quantity = 100,
        targetPrice = 120,
        quality = "Grade A",
        deliveryStateId = SeedIds.For("state:MH"),
        deliveryCityId = SeedIds.For("city:MH:Pune"),
    };

    private async Task<List<AdminAuditLog>> AuditAsync(Guid targetId)
    {
        var entries = new List<AdminAuditLog>();
        await factory.WithDbAsync(async db => entries = await db.Set<AdminAuditLog>().AsNoTracking().Where(a => a.TargetId == targetId).ToListAsync());
        return entries;
    }

    // ===================== Authorization =====================

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", $"{Admin}/overview" },
        { "GET", $"{Admin}/metrics/funnel" },
        { "GET", $"{Admin}/metrics/deals" },
        { "GET", $"{Admin}/metrics/top" },
        { "GET", $"{Admin}/metrics/timeseries?metric=searches" },
        { "GET", $"{Admin}/users" },
        { "GET", $"{Admin}/users/{Id}" },
        { "POST", $"{Admin}/users/{Id}/suspend" },
        { "POST", $"{Admin}/users/{Id}/reactivate" },
        { "GET", $"{Admin}/products" },
        { "GET", $"{Admin}/products/{Id}" },
        { "POST", $"{Admin}/products/{Id}/hide" },
        { "POST", $"{Admin}/products/{Id}/restore" },
        { "GET", $"{Admin}/deals" },
        { "GET", $"{Admin}/deals/export.csv" },
        { "GET", $"{Admin}/deals/{Id}" },
        { "GET", $"{Admin}/deals/{Id}/summary" },
        { "GET", $"{Admin}/reports" },
        { "GET", $"{Admin}/reports/{Id}" },
        { "POST", $"{Admin}/reports/{Id}/resolve" },
        { "GET", $"{Admin}/categories" },
        { "POST", $"{Admin}/categories" },
        { "PUT", $"{Admin}/categories/{Id}" },
        { "POST", $"{Admin}/categories/{Id}/activate" },
        { "POST", $"{Admin}/categories/{Id}/deactivate" },
        { "POST", $"{Admin}/categories/reorder" },
        { "GET", $"{Admin}/audit-log" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task EveryAdminEndpoint_Is401Anonymous_And403ForBuyersAndSellers(string method, string url)
    {
        var both = await RegisterAsync("Buyer", "Seller");
        var body = method == "GET" ? null : new { reason = "x", outcome = "Dismissed", name = "x", orderedIds = new[] { Guid.NewGuid() } };

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(new HttpMethod(method), url, null, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(new HttpMethod(method), url, both.AccessToken, body)).StatusCode);
    }

    // ===================== Suspension =====================

    [Fact]
    public async Task Suspending_BlocksLoginAndTokens_HidesProducts_CancelsOpenDeals_AndIsAudited()
    {
        var (adminId, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(keywords: ["suspendtest"]));
        var deal = await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, "/api/v1/deals", buyer.AccessToken, Quote(product.Id)), HttpStatusCode.Created);
        await factory.Emails.NextEmailAsync(seller.User.Email); // the quote request

        var suspended = await ReadAsync<AdminUserDetailDto>(await SendAsync(HttpMethod.Post, $"{Admin}/users/{seller.User.Id}/suspend", admin, new { reason = "Fake listings" }));
        Assert.True(suspended.IsSuspended);
        Assert.Equal("Fake listings", suspended.SuspendedReason);

        // Existing token rejected at once; login refused with a clear message.
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Get, "/api/v1/products/mine", seller.AccessToken)).StatusCode);
        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email = seller.User.Email, password = TestAccounts.Password });
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(AccountSuspendedException.Code, await TestAccounts.ProblemCodeAsync(login));
        // The message names the support address (App:SupportEmail), so a suspended user knows whom to contact.
        Assert.Contains("This account has been suspended. Contact support at support@jodvyapar.com.", await login.Content.ReadAsStringAsync());

        // Products leave search and product pages.
        var search = await ReadAsync<SearchResultDto>(await SendAsync(HttpMethod.Get, "/api/v1/search/products?q=suspendtest", buyer.AccessToken));
        Assert.DoesNotContain(search.Items, i => i.Id == product.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/products/{product.Id}/public", buyer.AccessToken)).StatusCode);

        // The open deal is cancelled by JodVyapar; the buyer is told without identities.
        var view = await ReadAsync<DealDetailDto>(await SendAsync(HttpMethod.Get, $"/api/v1/deals/{deal.Deal.Id}", buyer.AccessToken));
        Assert.Equal("Cancelled", view.Status);
        Assert.Equal(AdminUserService.DealCloseReason, view.CloseReason);
        var email = await factory.Emails.NextEmailAsync(buyer.User.Email);
        Assert.Contains("closed", email.Subject);
        Assert.DoesNotContain(seller.User.FullName, email.TextBody);
        Assert.DoesNotContain(seller.User.Email, email.TextBody);

        var audit = Assert.Single(await AuditAsync(seller.User.Id));
        Assert.Equal((AdminActions.SuspendUser, adminId), (audit.Action, audit.AdminUserId));
        Assert.Contains("Fake listings", audit.Details);

        // Reactivating restores access (the cancelled deal stays cancelled).
        var reactivated = await ReadAsync<AdminUserDetailDto>(await SendAsync(HttpMethod.Post, $"{Admin}/users/{seller.User.Id}/reactivate", admin));
        Assert.False(reactivated.IsSuspended);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/v1/products/mine", seller.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync("/api/v1/auth/login", new { email = seller.User.Email, password = TestAccounts.Password })).StatusCode);
        Assert.Contains(await AuditAsync(seller.User.Id), a => a.Action == AdminActions.ReactivateUser);
    }

    [Fact]
    public async Task Admins_CannotSuspendThemselvesOrOtherAdmins()
    {
        var (adminId, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        var (otherId, _) = await TestAccounts.CreateAdminAsync(_client, factory, "Seller");

        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Admin}/users/{adminId}/suspend", admin, new { reason = "x" }), AdminErrorCodes.CannotSuspendAdmin);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Admin}/users/{otherId}/suspend", admin, new { reason = "x" }), AdminErrorCodes.CannotSuspendAdmin);
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, $"{Admin}/users/{Guid.NewGuid()}/suspend", admin, new { reason = " " }), "reason");
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, $"{Admin}/users/{Guid.NewGuid()}/suspend", admin, new { reason = "x" })).StatusCode);
    }

    [Fact]
    public async Task Users_CanBeSearchedAndFiltered_AndShowFullDetails()
    {
        var (_, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        var seller = await RegisterAsync("Seller");
        var product = await CreateProductAsync(_client, seller.AccessToken);

        var page = await ReadAsync<PagedListDto<AdminUserRowDto>>(await SendAsync(HttpMethod.Get, $"{Admin}/users?q={seller.User.Email}&role=Seller", admin));
        var row = Assert.Single(page.Items);
        Assert.Equal(["Seller"], row.Roles);

        var detail = await ReadAsync<AdminUserDetailDto>(await SendAsync(HttpMethod.Get, $"{Admin}/users/{seller.User.Id}", admin));
        Assert.Equal("9876543210", detail.Mobile);
        Assert.Equal(1, detail.Counts.Products);
        Assert.NotNull(product);
        Assert.Empty((await ReadAsync<PagedListDto<AdminUserRowDto>>(await SendAsync(HttpMethod.Get, $"{Admin}/users?q={seller.User.Email}&role=Buyer", admin))).Items);
    }

    // ===================== Product hiding =====================

    [Fact]
    public async Task HidingAProduct_RemovesItFromBuyers_ShowsTheOwnerTheReason_AndRestoreBringsItBack()
    {
        var (_, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(keywords: ["hidetest"]));

        var hidden = await ReadAsync<AdminProductDetailDto>(await SendAsync(HttpMethod.Post, $"{Admin}/products/{product.Id}/hide", admin, new { reason = "Misleading photos" }));
        Assert.True(hidden.IsHidden);
        Assert.Equal("Hidden", hidden.Status);

        var search = await ReadAsync<SearchResultDto>(await SendAsync(HttpMethod.Get, "/api/v1/search/products?q=hidetest", buyer.AccessToken));
        Assert.DoesNotContain(search.Items, i => i.Id == product.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/products/{product.Id}/public", buyer.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Post, "/api/v1/deals", buyer.AccessToken, Quote(product.Id))).StatusCode);

        var own = await ReadAsync<ProductDto>(await SendAsync(HttpMethod.Get, $"{Products}/{product.Id}", seller.AccessToken));
        Assert.True(own.IsHidden);
        Assert.Equal("Misleading photos", own.HiddenReason);

        // The seller pausing and re-activating doesn't undo it.
        await SendAsync(HttpMethod.Post, $"{Products}/{product.Id}/pause", seller.AccessToken);
        await SendAsync(HttpMethod.Post, $"{Products}/{product.Id}/activate", seller.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/v1/products/{product.Id}/public", buyer.AccessToken)).StatusCode);

        await ReadAsync<AdminProductDetailDto>(await SendAsync(HttpMethod.Post, $"{Admin}/products/{product.Id}/restore", admin));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, $"/api/v1/products/{product.Id}/public", buyer.AccessToken)).StatusCode);
        Assert.Contains((await ReadAsync<SearchResultDto>(await SendAsync(HttpMethod.Get, "/api/v1/search/products?q=hidetest", buyer.AccessToken))).Items, i => i.Id == product.Id);

        var actions = (await AuditAsync(product.Id)).Select(a => a.Action).ToList();
        Assert.Equal([AdminActions.HideProduct, AdminActions.RestoreProduct], actions.Order());
        var list = await ReadAsync<PagedListDto<AdminProductRowDto>>(await SendAsync(HttpMethod.Get, $"{Admin}/products?sellerId={seller.User.Id}", admin));
        Assert.Equal(product.Id, Assert.Single(list.Items).Id);
    }

    // ===================== Reports =====================

    [Fact]
    public async Task Reports_ShowTheirTarget_AndResolveOnceWithoutActingByThemselves()
    {
        var (_, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.AccessToken);
        var created = await SendAsync(HttpMethod.Post, "/api/v1/reports", buyer.AccessToken, new { targetType = "Product", targetId = product.Id, reason = "ContactDetails", details = "<b>phone</b> in photo" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var reportId = (await created.Content.ReadFromJsonAsync<ReportDto>())!.Id;

        var queue = await ReadAsync<PagedListDto<AdminReportRowDto>>(await SendAsync(HttpMethod.Get, $"{Admin}/reports?status=Open&targetType=Product&pageSize=50", admin));
        Assert.Contains(queue.Items, r => r.Id == reportId && r.TargetLabel == product.Title);

        var detail = await ReadAsync<AdminReportDetailDto>(await SendAsync(HttpMethod.Get, $"{Admin}/reports/{reportId}", admin));
        Assert.Equal("<b>phone</b> in photo", detail.Details);
        Assert.Equal(seller.User.Id, detail.Target.Seller!.Id);

        var resolved = await ReadAsync<AdminReportDetailDto>(await SendAsync(HttpMethod.Post, $"{Admin}/reports/{reportId}/resolve", admin, new { outcome = "ActionTaken", note = "Asked to fix" }));
        Assert.Equal("ActionTaken", resolved.Status);
        Assert.Equal("Asked to fix", resolved.ResolutionNote);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Admin}/reports/{reportId}/resolve", admin, new { outcome = "Dismissed" }), AdminErrorCodes.ReportResolved);
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, $"{Admin}/reports/{reportId}/resolve", admin, new { outcome = "Open" }), "outcome");

        // Resolving didn't hide anything.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, $"/api/v1/products/{product.Id}/public", buyer.AccessToken)).StatusCode);
        Assert.Contains(await AuditAsync(reportId), a => a.Action == AdminActions.ResolveReport);
    }

    // ===================== Categories =====================

    [Fact]
    public async Task Categories_EnforceParentAndUniqueNames_AndReorder()
    {
        var (_, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        var name = $"Test parent {Guid.NewGuid():N}"[..24];
        var parent = await ReadAsync<AdminCategoryDto>(await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name }), HttpStatusCode.Created);
        var a = await ReadAsync<AdminCategoryDto>(await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name = "Alpha", parentId = parent.Id }), HttpStatusCode.Created);
        var b = await ReadAsync<AdminCategoryDto>(await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name = "Beta", parentId = parent.Id }), HttpStatusCode.Created);

        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name = "Alpha", parentId = parent.Id }), AdminErrorCodes.CategoryNameTaken);
        await AssertConflictAsync(await SendAsync(HttpMethod.Put, $"{Admin}/categories/{b.Id}", admin, new { name = "Alpha" }), AdminErrorCodes.CategoryNameTaken);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name = "Gamma", parentId = a.Id }), AdminErrorCodes.CategoryParentInvalid);
        await AssertConflictAsync(await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name = "Gamma", parentId = Guid.NewGuid() }), AdminErrorCodes.CategoryParentInvalid);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"{Admin}/categories/{b.Id}", admin, new { name = "Beta renamed" })).StatusCode);

        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, $"{Admin}/categories/reorder", admin, new { parentId = parent.Id, orderedIds = new[] { b.Id } }), "orderedIds");
        var tree = await ReadAsync<List<AdminCategoryDto>>(await SendAsync(HttpMethod.Post, $"{Admin}/categories/reorder", admin, new { parentId = parent.Id, orderedIds = new[] { b.Id, a.Id } }));
        Assert.Equal(["Beta renamed", "Alpha"], tree.Single(c => c.Id == parent.Id).Children.Select(c => c.Name));
    }

    [Fact]
    public async Task DeactivatedCategories_LeaveFormsAndTheTree_ButProductsKeepThem()
    {
        var (_, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var parent = await ReadAsync<AdminCategoryDto>(await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name = $"Deact {Guid.NewGuid():N}"[..20] }), HttpStatusCode.Created);
        var sub = await ReadAsync<AdminCategoryDto>(await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name = "Widgets", parentId = parent.Id }), HttpStatusCode.Created);
        var body = new
        {
            title = "Blue widget",
            categoryId = sub.Id,
            priceMin = 10,
            unitId = SeedIds.For("unit:kg"),
            minOrderQty = 1,
            keywords = new[] { "deacttest" },
        };
        var product = await CreateProductAsync(_client, seller.AccessToken, body);

        var deactivated = await ReadAsync<AdminCategoryDto>(await SendAsync(HttpMethod.Post, $"{Admin}/categories/{sub.Id}/deactivate", admin));
        Assert.False(deactivated.IsActive);
        Assert.Equal(1, deactivated.ProductCount);

        var publicTree = await (await SendAsync(HttpMethod.Get, "/api/v1/reference/categories", buyer.AccessToken)).Content.ReadAsStringAsync();
        Assert.DoesNotContain(sub.Id.ToString(), publicTree);
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, Products, seller.AccessToken, body), "categoryId");

        // The existing product keeps its category: still searchable, and still editable without changing it.
        var search = await ReadAsync<SearchResultDto>(await SendAsync(HttpMethod.Get, "/api/v1/search/products?q=deacttest", buyer.AccessToken));
        Assert.Contains(search.Items, i => i.Id == product.Id);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Put, $"{Products}/{product.Id}", seller.AccessToken, body)).StatusCode);

        Assert.True((await ReadAsync<AdminCategoryDto>(await SendAsync(HttpMethod.Post, $"{Admin}/categories/{sub.Id}/activate", admin))).IsActive);
        Assert.Contains(sub.Id.ToString(), await (await SendAsync(HttpMethod.Get, "/api/v1/reference/categories", buyer.AccessToken)).Content.ReadAsStringAsync());
    }

    // ===================== CSV export and deal filters =====================

    [Fact]
    public async Task DealExport_AppliesFilters_NeutralisesFormulas_AndIsAudited()
    {
        var (adminId, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        var seller = await RegisterAsync("Seller");
        var buyer = await RegisterAsync("Buyer");
        var product = await CreateProductAsync(_client, seller.AccessToken, Product(title: "=HYPERLINK(1) yarn"));
        var deal = (await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, "/api/v1/deals", buyer.AccessToken, Quote(product.Id)), HttpStatusCode.Created)).Deal;

        var byNumber = await ReadAsync<PagedListDto<AdminDealListItemDto>>(await SendAsync(HttpMethod.Get, $"{Admin}/deals?dealNumber={deal.DealNumber}", admin));
        Assert.Equal(deal.Id, Assert.Single(byNumber.Items).Id);
        var byParty = await ReadAsync<PagedListDto<AdminDealListItemDto>>(await SendAsync(HttpMethod.Get, $"{Admin}/deals?party={buyer.User.Email}", admin));
        Assert.Equal(deal.Id, Assert.Single(byParty.Items).Id);

        var response = await SendAsync(HttpMethod.Get, $"{Admin}/deals/export.csv?dealNumber={deal.DealNumber}", admin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        var lines = (await response.Content.ReadAsStringAsync()).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Deal number,Status,", lines[0]);
        Assert.StartsWith($"{deal.DealNumber},Open,", lines[1]);
        Assert.Contains("'=HYPERLINK(1) yarn", lines[1]);
        Assert.Contains("Patel Textiles Pvt Ltd", lines[1]);

        var audit = await factory.WithDbResultAsync(db => db.Set<AdminAuditLog>().AsNoTracking()
            .Where(a => a.AdminUserId == adminId && a.Action == AdminActions.ExportDeals).ToListAsync());
        Assert.Contains("1 row(s)", Assert.Single(audit).Details);
    }

    [Fact]
    public async Task DealExport_StopsAtTheRowCap()
    {
        var seller = await RegisterAsync("Seller");
        var product = await CreateProductAsync(_client, seller.AccessToken);
        for (var i = 0; i < 3; i++)
        {
            var buyer = await RegisterAsync("Buyer");
            await ReadAsync<QuoteRequestResultDto>(await SendAsync(HttpMethod.Post, "/api/v1/deals", buyer.AccessToken, Quote(product.Id)), HttpStatusCode.Created);
        }

        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AdminDealService>();
        var (csv, rows) = await service.ExportCsvAsync(new AdminDealQuery(), CancellationToken.None, maxRows: 2);

        Assert.Equal(2, rows);
        Assert.Equal(3, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal(5000, AdminDealService.ExportMaxRows);
    }

    [Theory]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+91", "'+91")]
    [InlineData("-1", "'-1")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("\tx", "'\tx")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("Cotton yarn", "Cotton yarn")]
    public void CsvCells_AreFormulaSafe_AndQuoted(string value, string expected) =>
        Assert.Equal(expected, AdminDealService.CsvCell(value));

    // ===================== Audit log =====================

    [Fact]
    public async Task AuditLog_ListsActionsWithTheAdminsName()
    {
        var (adminId, admin) = await TestAccounts.CreateAdminAsync(_client, factory);
        await SendAsync(HttpMethod.Post, $"{Admin}/categories", admin, new { name = $"Audit {Guid.NewGuid():N}"[..20] });

        var log = await ReadAsync<PagedListDto<AuditLogEntryDto>>(await SendAsync(HttpMethod.Get, $"{Admin}/audit-log?adminId={adminId}&targetType=Category", admin));
        var entry = Assert.Single(log.Items);
        Assert.Equal((AdminActions.CreateCategory, "Site Admin"), (entry.Action, entry.AdminName));
        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Get, $"{Admin}/audit-log?targetType=Nope", admin), "targetType");
    }

    private sealed record PagedListDto<T>(List<T> Items, int Page, int PageSize, int TotalCount);
}
