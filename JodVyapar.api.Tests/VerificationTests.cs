using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Features.Admin;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using JodVyapar.Api.Features.Profiles;
using Microsoft.EntityFrameworkCore;
using static JodVyapar.Api.Tests.ListingTestData;

namespace JodVyapar.Api.Tests;

/// <summary>
/// Document verification: business type and optional GSTIN at registration, uploads (type, size, signature,
/// limit), owner-only and admin-only file access, the admin queue with approve / reject (audit-logged, emailed),
/// re-upload after a rejection, and the "Documents verified" / "GST provided" badges.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class VerificationTests(ApiFactory factory)
{
    private const string Documents = "/api/v1/profile/me/documents";
    private const string AdminVerifications = "/api/v1/admin/verifications";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly byte[] Pdf = [.. "%PDF-1.7\n"u8, 1, 2, 3, 4];

    private readonly HttpClient _client = factory.CreateClient();

    private Task<AuthResponse> RegisterAsync(params string[] roles) =>
        TestAccounts.RegisterVerifiedAsync(_client, factory, TestAccounts.UniqueEmail(), roles.Length == 0 ? ["Seller"] : roles);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token, object? body = null) =>
        TestAccounts.SendAsync(_client, method, url, token, body);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected} but got {(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    private Task<HttpResponseMessage> UploadAsync(
        string token,
        byte[] bytes,
        string fileName = "land-record.pdf",
        string contentType = "application/pdf",
        string? documentType = VerificationDocumentTypes.LandRecord)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent { { file, "file", fileName } };
        if (documentType is not null)
        {
            form.Add(new StringContent(documentType), "documentType");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, Documents) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }

    private async Task<MyVerificationDto> UploadOkAsync(string token, byte[]? bytes = null, string fileName = "land-record.pdf", string contentType = "application/pdf") =>
        await ReadAsync<MyVerificationDto>(await UploadAsync(token, bytes ?? Pdf, fileName, contentType));

    // ---------- Registration and profile ----------

    [Fact]
    public async Task Register_StoresBusinessTypeAndOptionalGstin()
    {
        var email = TestAccounts.UniqueEmail();
        var body = JsonSerializer.SerializeToNode(TestAccounts.NewRegistration(email, ["Seller"]))!.AsObject();
        body["businessType"] = "farmer";
        body["gstin"] = "27abcde1234f1z5";
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsJsonAsync("/api/v1/auth/register", body)).StatusCode);
        var code = await factory.Emails.NextCodeAsync(email);
        var auth = (await (await _client.PostAsJsonAsync("/api/v1/auth/verify-email", new { email, code })).Content.ReadFromJsonAsync<AuthResponse>())!;

        var profile = await ReadAsync<MyProfileDto>(await SendAsync(HttpMethod.Get, "/api/v1/profile/me", auth.AccessToken));

        Assert.Equal(("Farmer", "27ABCDE1234F1Z5", "None"), (profile.Company!.BusinessType, profile.Company.Gstin, profile.Company.DocumentVerificationStatus));
    }

    [Fact]
    public async Task Register_RejectsAnUnknownBusinessTypeOrABadGstin()
    {
        var body = JsonSerializer.SerializeToNode(TestAccounts.NewRegistration(TestAccounts.UniqueEmail()))!.AsObject();
        body["businessType"] = "Trader";
        body["gstin"] = "NOT-A-GSTIN";

        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", body);

        await AssertFieldErrorAsync(response, "businessType");
        await AssertFieldErrorAsync(response, "gstin");
    }

    [Fact]
    public async Task UpdateProfile_SetsBusinessType_AndKeepsItWhenLeftOut()
    {
        var user = await RegisterAsync();
        object Update(string? businessType) => new
        {
            fullName = "Asha Patel",
            companyName = "Patel Farms",
            mobile = "9876543210",
            stateId = SeedIds.For("state:MH"),
            cityId = SeedIds.For("city:MH:Pune"),
            gstin = (string?)null,
            businessType,
        };

        var set = await ReadAsync<MyProfileDto>(await SendAsync(HttpMethod.Put, "/api/v1/profile/me", user.AccessToken, Update("Individual")));
        var kept = await ReadAsync<MyProfileDto>(await SendAsync(HttpMethod.Put, "/api/v1/profile/me", user.AccessToken, Update(null)));

        Assert.Equal("Individual", set.Company!.BusinessType);
        Assert.Equal("Individual", kept.Company!.BusinessType);
    }

    // ---------- Upload validation ----------

    [Fact]
    public async Task Upload_AcceptsPdfJpgAndPng_AndSetsPending()
    {
        var user = await RegisterAsync();

        await UploadOkAsync(user.AccessToken);
        await UploadOkAsync(user.AccessToken, Jpeg, "passbook.jpg", "image/jpeg");
        var result = await UploadOkAsync(user.AccessToken, Png, "licence.png", "image/png");

        Assert.Equal("Pending", result.Status);
        Assert.Equal(3, result.Documents.Count);
        Assert.All(result.Documents, d => Assert.Equal("Pending", d.Status));
        Assert.Equal("Land record", result.Documents.Single(d => d.OriginalFileName == "land-record.pdf").DocumentTypeLabel);
        Assert.Contains("Aadhaar", result.Hint);
        Assert.DoesNotContain(result.DocumentTypes, t => t.Label.Contains("Aadhaar", StringComparison.OrdinalIgnoreCase) || t.Label.Contains("PAN", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("doc.gif", "image/gif")]               // not an accepted type
    [InlineData("doc.pdf", "image/png")]               // extension and content type disagree
    [InlineData("doc.exe", "application/pdf")]
    public async Task Upload_RejectsOtherTypes(string fileName, string contentType)
    {
        var user = await RegisterAsync();

        await AssertFieldErrorAsync(await UploadAsync(user.AccessToken, Pdf, fileName, contentType), "file");
    }

    [Fact]
    public async Task Upload_ChecksTheFileSignature()
    {
        var user = await RegisterAsync();

        // A PNG renamed to .pdf, and a text file claiming to be a PNG.
        await AssertFieldErrorAsync(await UploadAsync(user.AccessToken, Png, "renamed.pdf", "application/pdf"), "file");
        await AssertFieldErrorAsync(await UploadAsync(user.AccessToken, "hello world"u8.ToArray(), "fake.png", "image/png"), "file");
    }

    [Fact]
    public async Task Upload_RejectsEmptyAndOversizedFiles()
    {
        var user = await RegisterAsync();
        var big = new byte[(5 * 1024 * 1024) + 1];
        "%PDF-"u8.CopyTo(big);

        await AssertFieldErrorAsync(await UploadAsync(user.AccessToken, [], "empty.pdf"), "file");
        await AssertFieldErrorAsync(await UploadAsync(user.AccessToken, big, "big.pdf"), "file");
    }

    [Fact]
    public async Task Upload_NeedsAKnownDocumentType()
    {
        var user = await RegisterAsync();

        await AssertFieldErrorAsync(await UploadAsync(user.AccessToken, Pdf, documentType: "Aadhaar"), "documentType");
        await AssertFieldErrorAsync(await UploadAsync(user.AccessToken, Pdf, documentType: null), "documentType");
    }

    [Fact]
    public async Task Upload_AllowsAtMostThreeActiveDocuments()
    {
        var user = await RegisterAsync();
        for (var i = 0; i < 3; i++)
        {
            await UploadOkAsync(user.AccessToken);
        }

        var fourth = await UploadAsync(user.AccessToken, Pdf);

        Assert.Equal(HttpStatusCode.Conflict, fourth.StatusCode);
        Assert.Equal(VerificationErrorCodes.DocumentLimit, await TestAccounts.ProblemCodeAsync(fourth));
    }

    [Fact]
    public async Task Upload_StoresTheFileUnderARandomNameInPrivateStorage()
    {
        var user = await RegisterAsync();
        var result = await UploadOkAsync(user.AccessToken, fileName: "my land.pdf");

        var path = await factory.WithDbResultAsync(db => db.Set<VerificationDocument>().Where(d => d.Id == result.Documents[0].Id).Select(d => d.StoragePath).SingleAsync());

        Assert.DoesNotContain("land", path, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"^verification/[0-9a-f]{32}/[0-9a-f]{32}\.pdf$", path);
        Assert.True(File.Exists(Path.Combine(factory.PrivateRoot, path)));
        Assert.DoesNotContain("storagePath", JsonSerializer.Serialize(result, Json), StringComparison.OrdinalIgnoreCase);
    }

    // ---------- Access ----------

    [Fact]
    public async Task File_OnlyItsOwnerOrAnAdminCanDownloadIt()
    {
        var owner = await RegisterAsync();
        var other = await RegisterAsync("Buyer");
        var admin = await TestAccounts.CreateAdminAsync(_client, factory);
        var documentId = (await UploadOkAsync(owner.AccessToken)).Documents[0].Id;

        var own = await SendAsync(HttpMethod.Get, $"{Documents}/{documentId}/file", owner.AccessToken);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("application/pdf", own.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Pdf, await own.Content.ReadAsByteArrayAsync());
        Assert.Contains("no-store", own.Headers.CacheControl?.ToString());

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"{Documents}/{documentId}/file", other.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Get, $"{Documents}/{documentId}/file", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"{Documents}/{documentId}", other.AccessToken)).StatusCode);

        var adminFile = $"{AdminVerifications}/{owner.User.Id}/documents/{documentId}/file";
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, adminFile, admin.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Get, adminFile, other.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"{AdminVerifications}/{other.User.Id}/documents/{documentId}/file", admin.Token)).StatusCode);
    }

    [Fact]
    public async Task Documents_AreNeverOnThePublicMediaRoute()
    {
        var owner = await RegisterAsync();
        var documentId = (await UploadOkAsync(owner.AccessToken)).Documents[0].Id;

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/v1/media/product-images/{documentId}")).StatusCode);
    }

    [Fact]
    public async Task AdminEndpoints_NeedTheAdminRole()
    {
        var user = await RegisterAsync();

        foreach (var (method, url) in new[]
                 {
                     (HttpMethod.Get, AdminVerifications),
                     (HttpMethod.Get, $"{AdminVerifications}/{user.User.Id}"),
                     (HttpMethod.Post, $"{AdminVerifications}/{user.User.Id}/approve"),
                     (HttpMethod.Post, $"{AdminVerifications}/{user.User.Id}/reject"),
                 })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(method, url, user.AccessToken, method == HttpMethod.Post ? new { reason = "x" } : null)).StatusCode);
        }
    }

    // ---------- Review ----------

    [Fact]
    public async Task Approve_VerifiesEveryPendingDocument_AuditsAndEmails_AndShowsTheBadge()
    {
        var seller = await RegisterAsync();
        var buyer = await RegisterAsync("Buyer");
        var admin = await TestAccounts.CreateAdminAsync(_client, factory);
        await UploadOkAsync(seller.AccessToken);
        await UploadOkAsync(seller.AccessToken, Png, "fpo.png", "image/png");
        var tag = "tag" + string.Concat(Guid.NewGuid().ToString("N")[..10].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));
        await CreateProductAsync(_client, seller.AccessToken, Product(keywords: [tag]));

        var row = await FindInQueueAsync(admin.Token, seller.User.Id);
        Assert.Equal((2, "Pending"), (row.DocumentCount, row.Status));
        var overview = await ReadAsync<OverviewDto>(await SendAsync(HttpMethod.Get, "/api/v1/admin/overview", admin.Token));
        Assert.True(overview.Totals.PendingVerifications >= 1);

        var before = (await ReadAsync<SearchResultDto>(await SendAsync(HttpMethod.Get, $"/api/v1/search/products?q={tag}", buyer.AccessToken))).Items.Single();
        Assert.False(before.Seller.IsDocumentsVerified);

        var detail = await ReadAsync<AdminVerificationDetailDto>(await SendAsync(HttpMethod.Post, $"{AdminVerifications}/{seller.User.Id}/approve", admin.Token));

        Assert.Equal("Approved", detail.Status);
        Assert.All(detail.Documents, d => Assert.Equal("Approved", d.Status));
        var audit = await factory.WithDbResultAsync(db => db.Set<AdminAuditLog>().Where(a => a.TargetId == seller.User.Id).Select(a => a.Action).ToListAsync());
        Assert.Contains(AdminActions.ApproveVerification, audit);

        var email = await LastEmailAsync(seller.User.Email);
        Assert.Contains("verified", email.Subject);
        Assert.DoesNotContain("Land record", email.TextBody);
        Assert.DoesNotContain("land-record.pdf", email.TextBody);

        var after = (await ReadAsync<SearchResultDto>(await SendAsync(HttpMethod.Get, $"/api/v1/search/products?q={tag}", buyer.AccessToken))).Items.Single();
        Assert.True(after.Seller.IsDocumentsVerified);
        Assert.False(after.Seller.HasGstin);

        // Approved: nothing more to upload, and approved documents stay.
        var again = await UploadAsync(seller.AccessToken, Pdf);
        Assert.Equal(VerificationErrorCodes.AlreadyVerified, await TestAccounts.ProblemCodeAsync(again));
        var delete = await SendAsync(HttpMethod.Delete, $"{Documents}/{detail.Documents[0].Id}", seller.AccessToken);
        Assert.Equal(VerificationErrorCodes.DocumentLocked, await TestAccounts.ProblemCodeAsync(delete));
        var twice = await SendAsync(HttpMethod.Post, $"{AdminVerifications}/{seller.User.Id}/approve", admin.Token);
        Assert.Equal(VerificationErrorCodes.NotPending, await TestAccounts.ProblemCodeAsync(twice));
    }

    [Fact]
    public async Task Reject_NeedsAReason_ThenAReuploadGoesBackToPending()
    {
        var user = await RegisterAsync();
        var admin = await TestAccounts.CreateAdminAsync(_client, factory);
        await UploadOkAsync(user.AccessToken);

        await AssertFieldErrorAsync(await SendAsync(HttpMethod.Post, $"{AdminVerifications}/{user.User.Id}/reject", admin.Token, new { reason = " " }), "reason");
        var rejected = await ReadAsync<AdminVerificationDetailDto>(await SendAsync(
            HttpMethod.Post, $"{AdminVerifications}/{user.User.Id}/reject", admin.Token, new { reason = "The page is unreadable." }));

        Assert.Equal(("Rejected", "The page is unreadable."), (rejected.Status, rejected.RejectionReason));
        var audit = await factory.WithDbResultAsync(db => db.Set<AdminAuditLog>().Where(a => a.TargetId == user.User.Id).Select(a => a.Action).ToListAsync());
        Assert.Contains(AdminActions.RejectVerification, audit);
        var email = await LastEmailAsync(user.User.Email);
        Assert.DoesNotContain("unreadable", email.TextBody);

        var mine = await ReadAsync<MyVerificationDto>(await SendAsync(HttpMethod.Get, Documents, user.AccessToken));
        Assert.Equal(("Rejected", "The page is unreadable."), (mine.Status, mine.RejectionReason));

        // A rejected document doesn't count toward the limit and can be deleted; a new upload is Pending again.
        var reuploaded = await UploadOkAsync(user.AccessToken, Png, "better.png", "image/png");
        Assert.Equal(("Pending", (string?)null), (reuploaded.Status, reuploaded.RejectionReason));
        var oldId = reuploaded.Documents.Single(d => d.Status == "Rejected").Id;
        var afterDelete = await ReadAsync<MyVerificationDto>(await SendAsync(HttpMethod.Delete, $"{Documents}/{oldId}", user.AccessToken));
        Assert.Equal("Pending", afterDelete.Status);
        Assert.Single(afterDelete.Documents);
    }

    [Fact]
    public async Task DeletingTheLastPendingDocument_LeavesTheQueue()
    {
        var user = await RegisterAsync();
        var id = (await UploadOkAsync(user.AccessToken)).Documents[0].Id;

        var result = await ReadAsync<MyVerificationDto>(await SendAsync(HttpMethod.Delete, $"{Documents}/{id}", user.AccessToken));

        Assert.Equal("None", result.Status);
        Assert.Empty(result.Documents);
        var exists = await factory.WithDbResultAsync(db => db.Set<VerificationDocument>().AnyAsync(d => d.Id == id));
        Assert.False(exists);
    }

    [Fact]
    public async Task UserWithoutACompanyProfile_CannotUpload()
    {
        var admin = await TestAccounts.CreateAdminAsync(_client, factory);

        var response = await UploadAsync(admin.Token, Pdf);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ProfileErrorCodes.CompanyProfileRequired, await TestAccounts.ProblemCodeAsync(response));
    }

    /// <summary>The user's row in the Pending queue (the test database is shared, so it may be on a later page).</summary>
    private async Task<AdminVerificationRowDto> FindInQueueAsync(string adminToken, Guid userId)
    {
        for (var page = 1; ; page++)
        {
            var queue = await ReadAsync<PagedResult<AdminVerificationRowDto>>(await SendAsync(HttpMethod.Get, $"{AdminVerifications}?status=Pending&pageSize=50&page={page}", adminToken));
            if (queue.Items.FirstOrDefault(r => r.UserId == userId) is { } row)
            {
                return row;
            }

            Assert.True(page * 50 < queue.TotalCount, "The user is not in the Pending queue.");
        }
    }

    private async Task<Api.Common.Email.EmailMessage> LastEmailAsync(string email)
    {
        // Skip the verification-code email from registration; the review email is the next one.
        Api.Common.Email.EmailMessage message;
        do
        {
            message = await factory.Emails.NextEmailAsync(email);
        }
        while (message.Subject.Contains("code", StringComparison.OrdinalIgnoreCase) || message.Subject.Contains("Verify", StringComparison.Ordinal));

        return message;
    }
}
