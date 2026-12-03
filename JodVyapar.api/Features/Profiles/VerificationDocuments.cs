using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Common.Storage;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JodVyapar.Api.Features.Profiles;

// ===================== Entity =====================

public enum VerificationDocumentStatus
{
    Pending,
    Approved,
    Rejected,
}

/// <summary>
/// A document a user uploaded to verify their business without a GSTIN. The file is in private storage
/// (<see cref="IPrivateFileStorage"/>), never on a public route. No UpdatedAt or soft delete: a review sets
/// the Reviewed* fields once, and deleting a Pending or Rejected document removes the row and the file.
/// </summary>
public class VerificationDocument
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    /// <summary>A key from <see cref="VerificationDocumentTypes"/>.</summary>
    public required string DocumentType { get; set; }

    public required string StoragePath { get; set; }
    public required string OriginalFileName { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }

    public VerificationDocumentStatus Status { get; set; } = VerificationDocumentStatus.Pending;
    public Guid? ReviewedByAdminId { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime CreatedAt { get; set; }
}

internal sealed class VerificationDocumentConfiguration : IEntityTypeConfiguration<VerificationDocument>
{
    public void Configure(EntityTypeBuilder<VerificationDocument> builder)
    {
        builder.ToTable("VerificationDocuments");
        builder.Property(d => d.DocumentType).HasMaxLength(30).IsUnicode(false);
        builder.Property(d => d.StoragePath).HasMaxLength(300);
        builder.Property(d => d.OriginalFileName).HasMaxLength(VerificationRules.FileNameMaxLength);
        builder.Property(d => d.ContentType).HasMaxLength(50).IsUnicode(false);
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(10).IsUnicode(false);
        builder.Property(d => d.RejectionReason).HasMaxLength(VerificationRules.ReasonMaxLength);
        builder.HasIndex(d => new { d.UserId, d.Status });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.ReviewedByAdminId).OnDelete(DeleteBehavior.NoAction);
    }
}

// ===================== Rules and reference list =====================

/// <summary>
/// The documents we accept. Identity documents (Aadhaar, PAN card) are deliberately not on the list: we don't
/// want to hold them. Keys are stored; labels are shown.
/// </summary>
public static class VerificationDocumentTypes
{
    public const string LandRecord = "LandRecord";
    public const string FpoCertificate = "FpoCertificate";
    public const string TraderLicence = "TraderLicence";
    public const string UdyamRegistration = "UdyamRegistration";
    public const string BankPassbook = "BankPassbook";
    public const string OtherBusinessProof = "OtherBusinessProof";

    public static readonly IReadOnlyList<DocumentTypeDto> All =
    [
        new(LandRecord, "Land record"),
        new(FpoCertificate, "FPO or cooperative certificate"),
        new(TraderLicence, "Mandi or trader licence"),
        new(UdyamRegistration, "Udyam registration"),
        new(BankPassbook, "Bank passbook first page"),
        new(OtherBusinessProof, "Other business proof"),
    ];

    /// <summary>The canonical key (case-insensitive match), or null.</summary>
    public static string? Find(string? key) =>
        All.FirstOrDefault(t => string.Equals(t.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase))?.Key;

    public static string Label(string key) => All.FirstOrDefault(t => t.Key == key)?.Label ?? key;
}

public static class VerificationRules
{
    /// <summary>Pending plus Approved documents per user. Rejected ones don't count (the user can delete them).</summary>
    public const int MaxActiveDocuments = 3;

    public const int ReasonMaxLength = 200;
    public const int FileNameMaxLength = 255;

    public const string Hint = "Don't upload Aadhaar. Use one of the documents listed.";

    /// <summary>A display-only copy of the uploaded name: no folders, no control characters, capped.</summary>
    public static string SafeFileName(string? name)
    {
        var clean = new string(Path.GetFileName(name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length == 0)
        {
            clean = "document";
        }

        return clean.Length > FileNameMaxLength ? clean[^FileNameMaxLength..] : clean;
    }
}

/// <summary>Machine-readable "code" values of the verification endpoints.</summary>
public static class VerificationErrorCodes
{
    public const string AlreadyVerified = "ALREADY_VERIFIED";
    public const string DocumentLimit = "DOCUMENT_LIMIT";
    public const string DocumentLocked = "DOCUMENT_LOCKED";
    public const string NotPending = "VERIFICATION_NOT_PENDING";
}

// ===================== DTOs =====================

public sealed record DocumentTypeDto(string Key, string Label);

/// <summary>One of the user's documents. Never includes the storage path.</summary>
public sealed record VerificationDocumentDto(
    Guid Id,
    string DocumentType,
    string DocumentTypeLabel,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    string Status,
    string? RejectionReason,
    DateTime? ReviewedAt,
    DateTime CreatedAt);

/// <summary>GET /profile/me/documents: the user's verification status, their documents and the accepted types.</summary>
public sealed record MyVerificationDto(
    string Status,
    string? RejectionReason,
    IReadOnlyList<VerificationDocumentDto> Documents,
    IReadOnlyList<DocumentTypeDto> DocumentTypes,
    int MaxDocuments,
    int MaxMegabytes,
    string Hint);

/// <summary>Multipart body of POST /profile/me/documents (one file per call).</summary>
public sealed class UploadVerificationDocumentRequest
{
    public IFormFile? File { get; init; }

    /// <summary>A key from GET /profile/me/documents (documentTypes).</summary>
    public string? DocumentType { get; init; }
}

public sealed class UploadVerificationDocumentRequestValidator : AbstractValidator<UploadVerificationDocumentRequest>
{
    public UploadVerificationDocumentRequestValidator()
    {
        RuleFor(r => r.DocumentType)
            .Must(t => VerificationDocumentTypes.Find(t) is not null)
            .WithMessage("Please choose a document type from the list.");

        RuleFor(r => r.File)
            .NotNull().WithMessage("Please choose a file.")
            .CustomAsync(async (file, context, cancellationToken) =>
            {
                if (file is not null && (await DocumentFileInspector.InspectAsync(file, cancellationToken)).Error is { } error)
                {
                    context.AddFailure(error);
                }
            });
    }
}

// ===================== Service =====================

/// <summary>A user's own verification documents. Other users' documents are "not found".</summary>
public sealed class VerificationDocumentService(AppDbContext db, IPrivateFileStorage storage, ILogger<VerificationDocumentService> logger)
{
    public static VerificationDocumentDto ToDto(VerificationDocument d) => new(
        d.Id, d.DocumentType, VerificationDocumentTypes.Label(d.DocumentType), d.OriginalFileName, d.ContentType, d.SizeBytes,
        d.Status.ToString(), d.RejectionReason, d.ReviewedAt, d.CreatedAt);

    public async Task<MyVerificationDto> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var profile = await db.Set<CompanyProfile>().AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new { p.DocumentVerificationStatus, p.DocumentRejectionReason })
            .FirstOrDefaultAsync(cancellationToken);
        var documents = await db.Set<VerificationDocument>().AsNoTracking()
            .Where(d => d.UserId == userId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync(cancellationToken);

        var status = profile?.DocumentVerificationStatus ?? DocumentVerificationStatus.None;
        return new MyVerificationDto(
            status.ToString(),
            status == DocumentVerificationStatus.Rejected ? profile?.DocumentRejectionReason : null,
            documents.Select(ToDto).ToList(),
            VerificationDocumentTypes.All,
            VerificationRules.MaxActiveDocuments,
            DocumentFileInspector.MaxMegabytes,
            VerificationRules.Hint);
    }

    /// <summary>
    /// Stores the file under a random name in private storage and sets the user's status to Pending (also after a
    /// rejection). Refused once Approved, past the document limit, or without a company profile.
    /// </summary>
    public async Task<ServiceResult<MyVerificationDto>> UploadAsync(Guid userId, UploadVerificationDocumentRequest request, CancellationToken cancellationToken)
    {
        var file = request.File!;
        var (format, error) = await DocumentFileInspector.InspectAsync(file, cancellationToken);
        if (format is null)
        {
            return ServiceResult<MyVerificationDto>.Invalid("file", error!);
        }

        // The row lock makes concurrent uploads queue up, so they can't get past the limit together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var profile = await db.Set<CompanyProfile>()
            .FromSqlInterpolated($"SELECT * FROM dbo.CompanyProfiles WITH (UPDLOCK, ROWLOCK) WHERE UserId = {userId}")
            .FirstOrDefaultAsync(cancellationToken);
        if (profile is null)
        {
            return ServiceResult<MyVerificationDto>.Fail(ServiceProblem.Conflict(
                ProfileErrorCodes.CompanyProfileRequired, "Company details needed.", "Please add your company details to your profile first."));
        }

        if (profile.DocumentVerificationStatus == DocumentVerificationStatus.Approved)
        {
            return ServiceResult<MyVerificationDto>.Fail(ServiceProblem.Conflict(
                VerificationErrorCodes.AlreadyVerified, "Already verified.", "Your documents are already verified. There's nothing more to upload."));
        }

        var active = await db.Set<VerificationDocument>()
            .CountAsync(d => d.UserId == userId && d.Status != VerificationDocumentStatus.Rejected, cancellationToken);
        if (active >= VerificationRules.MaxActiveDocuments)
        {
            return ServiceResult<MyVerificationDto>.Fail(ServiceProblem.Conflict(
                VerificationErrorCodes.DocumentLimit, "Too many documents.",
                $"You can have up to {VerificationRules.MaxActiveDocuments} documents waiting for review. Remove one to add another."));
        }

        var storagePath = $"verification/{userId:N}/{Guid.NewGuid():N}.{format.Extension}";
        await using (var content = file.OpenReadStream())
        {
            await storage.SaveAsync(storagePath, content, cancellationToken);
        }

        try
        {
            db.Add(new VerificationDocument
            {
                UserId = userId,
                DocumentType = VerificationDocumentTypes.Find(request.DocumentType)!,
                StoragePath = storagePath,
                OriginalFileName = VerificationRules.SafeFileName(file.FileName),
                ContentType = format.ContentType,
                SizeBytes = file.Length,
                Status = VerificationDocumentStatus.Pending,
                CreatedAt = DateTime.UtcNow,
            });
            profile.DocumentVerificationStatus = DocumentVerificationStatus.Pending;
            profile.DocumentRejectionReason = null;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await TryDeleteFileAsync(storagePath);
            throw;
        }

        logger.LogInformation("User {UserId} uploaded a verification document", userId);
        return ServiceResult<MyVerificationDto>.Ok(await GetAsync(userId, cancellationToken));
    }

    /// <summary>
    /// Removes a Pending or Rejected document (row and file). When no Pending document is left, a Pending status
    /// goes back to None, so the admin queue never shows a user with nothing to review.
    /// </summary>
    public async Task<ServiceResult<MyVerificationDto>> DeleteAsync(Guid userId, Guid documentId, CancellationToken cancellationToken)
    {
        var document = await db.Set<VerificationDocument>().FirstOrDefaultAsync(d => d.Id == documentId && d.UserId == userId, cancellationToken);
        if (document is null)
        {
            return ServiceResult<MyVerificationDto>.NotFound();
        }

        if (document.Status == VerificationDocumentStatus.Approved)
        {
            return ServiceResult<MyVerificationDto>.Fail(ServiceProblem.Conflict(
                VerificationErrorCodes.DocumentLocked, "Document verified.", "An approved document can't be removed."));
        }

        db.Remove(document);
        var profile = await db.Set<CompanyProfile>().FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is { DocumentVerificationStatus: DocumentVerificationStatus.Pending }
            && !await db.Set<VerificationDocument>().AnyAsync(d => d.UserId == userId && d.Id != documentId && d.Status == VerificationDocumentStatus.Pending, cancellationToken))
        {
            profile.DocumentVerificationStatus = DocumentVerificationStatus.None;
        }

        await db.SaveChangesAsync(cancellationToken);
        await TryDeleteFileAsync(document.StoragePath);
        return ServiceResult<MyVerificationDto>.Ok(await GetAsync(userId, cancellationToken));
    }

    /// <summary>The file of one of the user's documents, or null. The caller disposes the stream.</summary>
    public Task<DocumentFile?> OpenAsync(Guid userId, Guid documentId, CancellationToken cancellationToken) =>
        OpenFileAsync(db, storage, d => d.Id == documentId && d.UserId == userId, cancellationToken);

    /// <summary>Shared with the admin endpoint: loads the row by <paramref name="match"/> and opens its file.</summary>
    public static async Task<DocumentFile?> OpenFileAsync(
        AppDbContext db,
        IPrivateFileStorage storage,
        System.Linq.Expressions.Expression<Func<VerificationDocument, bool>> match,
        CancellationToken cancellationToken)
    {
        var document = await db.Set<VerificationDocument>().AsNoTracking()
            .Where(match)
            .Select(d => new { d.StoragePath, d.ContentType, d.OriginalFileName })
            .FirstOrDefaultAsync(cancellationToken);
        var content = document is null ? null : await storage.OpenReadAsync(document.StoragePath, cancellationToken);
        return content is null ? null : new DocumentFile(content, document!.ContentType, document.OriginalFileName);
    }

    private async Task TryDeleteFileAsync(string storagePath)
    {
        try
        {
            await storage.DeleteAsync(storagePath, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't delete the private file {StoragePath}", storagePath);
        }
    }
}

/// <summary>A document's bytes, for streaming to its owner or an admin.</summary>
public sealed record DocumentFile(Stream Content, string ContentType, string FileName);

// ===================== Controller =====================

/// <summary>The signed-in user's own verification documents. Any signed-in user; documents of others are 404.</summary>
[ApiController]
[Authorize]
[Route(ApiRoutes.Prefix + "/profile/me/documents")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class VerificationDocumentsController(VerificationDocumentService documents) : ListingControllerBase
{
    /// <summary>1 MB above the document limit for the multipart overhead, so the friendly size error still shows.</summary>
    private const long MaxUploadRequestBytes = DocumentFileInspector.MaxBytes + (1024 * 1024);

    protected override (string Title, string Detail) NotFoundMessage => ("Document not found.", "This document doesn't exist.");

    [HttpGet]
    [ProducesResponseType<MyVerificationDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(await documents.GetAsync(CurrentUserId, cancellationToken));

    /// <summary>Uploads one document (PDF, JPG or PNG, max 5 MB) with its documentType. Sets the status to Pending.</summary>
    [HttpPost]
    [RequestSizeLimit(MaxUploadRequestBytes)]
    [ProducesResponseType<MyVerificationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Upload([FromForm] UploadVerificationDocumentRequest request, CancellationToken cancellationToken) =>
        ToResponse(await documents.UploadAsync(CurrentUserId, request, cancellationToken));

    /// <summary>Removes a Pending or Rejected document.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType<MyVerificationDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await documents.DeleteAsync(CurrentUserId, id, cancellationToken));

    /// <summary>The document's file, for its owner only (never cached).</summary>
    [HttpGet("{id:guid}/file")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download(Guid id, CancellationToken cancellationToken) =>
        await documents.OpenAsync(CurrentUserId, id, cancellationToken) is { } file
            ? DocumentFileResults.Stream(this, file)
            : ToResponse(ServiceResult<NoValue>.NotFound());
}

public static class DocumentFileResults
{
    /// <summary>Streams a private document inline, uncached and sniff-proof.</summary>
    public static IActionResult Stream(ControllerBase controller, DocumentFile file)
    {
        var headers = controller.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = "private, no-store";
        var disposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
        disposition.SetHttpFileName(file.FileName);
        headers.ContentDisposition = disposition.ToString();
        return controller.File(file.Content, file.ContentType);
    }
}
