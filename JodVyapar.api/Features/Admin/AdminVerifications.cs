using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Email;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Common.Storage;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Profiles;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Admin;

// ===================== DTOs =====================

/// <summary>GET /admin/verifications: users by verification status (default Pending), oldest upload first for Pending.</summary>
public sealed class AdminVerificationQuery : PageQuery
{
    /// <summary>Pending (default), Approved or Rejected.</summary>
    public string? Status { get; init; }

    public DocumentVerificationStatus ParsedStatus =>
        Enum.TryParse<DocumentVerificationStatus>(Status, ignoreCase: true, out var s) ? s : DocumentVerificationStatus.Pending;
}

public sealed class AdminVerificationQueryValidator : AbstractValidator<AdminVerificationQuery>
{
    public AdminVerificationQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.Status)
            .Must(s => s is null || (Enum.TryParse<DocumentVerificationStatus>(s, ignoreCase: true, out var v) && v != DocumentVerificationStatus.None && !int.TryParse(s, out _)))
            .WithMessage("Status must be Pending, Approved or Rejected.");
    }
}

public sealed record AdminVerificationRowDto(
    Guid UserId,
    string FullName,
    string Email,
    string CompanyName,
    string? BusinessType,
    string CityName,
    string StateName,
    string Status,
    int DocumentCount,
    DateTime? LastUploadedAt);

public sealed record AdminVerificationDetailDto(
    Guid UserId,
    string FullName,
    string Email,
    bool IsEmailVerified,
    string CompanyName,
    string? BusinessType,
    string Mobile,
    string? Gstin,
    string CityName,
    string StateName,
    DateTime MemberSince,
    string Status,
    string? RejectionReason,
    IReadOnlyList<VerificationDocumentDto> Documents);

// ===================== Service =====================

/// <summary>
/// The document verification queue. Approve and reject act on all of the user's Pending documents at once, set
/// the user's status, write the audit log in the same transaction and email the user (no document content).
/// </summary>
public sealed class AdminVerificationService(
    AppDbContext db,
    AdminAuditWriter audit,
    IPrivateFileStorage storage,
    EmailQueue emails,
    IOptions<AppOptions> app,
    ILogger<AdminVerificationService> logger)
{
    public async Task<PagedResult<AdminVerificationRowDto>> ListAsync(AdminVerificationQuery query, CancellationToken cancellationToken)
    {
        var status = query.ParsedStatus;
        var documents = db.Set<VerificationDocument>();
        var rows = db.Set<CompanyProfile>().AsNoTracking()
            .Where(p => p.DocumentVerificationStatus == status)
            .Select(p => new
            {
                p.UserId,
                p.User.FullName,
                Email = p.User.Email ?? "",
                p.CompanyName,
                p.BusinessType,
                CityName = p.City.Name,
                StateName = p.State.Name,
                DocumentCount = documents.Count(d => d.UserId == p.UserId),
                LastUploadedAt = documents.Where(d => d.UserId == p.UserId).Max(d => (DateTime?)d.CreatedAt),
            });

        // The queue is first come, first served; decided lists show the latest first.
        rows = status == DocumentVerificationStatus.Pending
            ? rows.OrderBy(r => r.LastUploadedAt).ThenBy(r => r.UserId)
            : rows.OrderByDescending(r => r.LastUploadedAt).ThenBy(r => r.UserId);

        var total = await rows.CountAsync(cancellationToken);
        var page = await rows.Skip(query.Skip).Take(query.PageSize).ToListAsync(cancellationToken);
        var items = page.Select(r => new AdminVerificationRowDto(
            r.UserId, r.FullName, r.Email, r.CompanyName, r.BusinessType?.ToString(), r.CityName, r.StateName,
            status.ToString(), r.DocumentCount, r.LastUploadedAt)).ToList();
        return new PagedResult<AdminVerificationRowDto>(items, query.Page, query.PageSize, total);
    }

    /// <summary>Users waiting for review (Admin Overview).</summary>
    public Task<int> PendingCountAsync(CancellationToken cancellationToken) =>
        db.Set<CompanyProfile>().CountAsync(p => p.DocumentVerificationStatus == DocumentVerificationStatus.Pending, cancellationToken);

    public async Task<AdminVerificationDetailDto?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Set<CompanyProfile>().AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new
            {
                p.UserId,
                p.User.FullName,
                Email = p.User.Email ?? "",
                p.User.EmailConfirmed,
                p.CompanyName,
                p.BusinessType,
                p.Mobile,
                p.Gstin,
                CityName = p.City.Name,
                StateName = p.State.Name,
                p.User.CreatedAt,
                p.DocumentVerificationStatus,
                p.DocumentRejectionReason,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return null;
        }

        var documents = await db.Set<VerificationDocument>().AsNoTracking()
            .Where(d => d.UserId == userId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync(cancellationToken);

        return new AdminVerificationDetailDto(
            user.UserId, user.FullName, user.Email, user.EmailConfirmed, user.CompanyName, user.BusinessType?.ToString(), user.Mobile,
            user.Gstin, user.CityName, user.StateName, user.CreatedAt, user.DocumentVerificationStatus.ToString(),
            user.DocumentRejectionReason, documents.Select(VerificationDocumentService.ToDto).ToList());
    }

    public Task<DocumentFile?> OpenAsync(Guid userId, Guid documentId, CancellationToken cancellationToken) =>
        VerificationDocumentService.OpenFileAsync(db, storage, d => d.Id == documentId && d.UserId == userId, cancellationToken);

    public Task<ServiceResult<AdminVerificationDetailDto>> ApproveAsync(Guid adminId, Guid userId, CancellationToken cancellationToken) =>
        DecideAsync(adminId, userId, approve: true, reason: null, cancellationToken);

    public Task<ServiceResult<AdminVerificationDetailDto>> RejectAsync(Guid adminId, Guid userId, string reason, CancellationToken cancellationToken) =>
        DecideAsync(adminId, userId, approve: false, reason, cancellationToken);

    private async Task<ServiceResult<AdminVerificationDetailDto>> DecideAsync(Guid adminId, Guid userId, bool approve, string? reason, CancellationToken cancellationToken)
    {
        var profile = await db.Set<CompanyProfile>().Include(p => p.User).FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (profile is null)
        {
            return ServiceResult<AdminVerificationDetailDto>.NotFound();
        }

        var pending = await db.Set<VerificationDocument>()
            .Where(d => d.UserId == userId && d.Status == VerificationDocumentStatus.Pending)
            .ToListAsync(cancellationToken);
        if (profile.DocumentVerificationStatus != DocumentVerificationStatus.Pending || pending.Count == 0)
        {
            return ServiceResult<AdminVerificationDetailDto>.Fail(ServiceProblem.Conflict(
                VerificationErrorCodes.NotPending, "Nothing to review.", "This user has no documents waiting for review. Reload to see the latest."));
        }

        var now = DateTime.UtcNow;
        foreach (var document in pending)
        {
            document.Status = approve ? VerificationDocumentStatus.Approved : VerificationDocumentStatus.Rejected;
            document.ReviewedByAdminId = adminId;
            document.ReviewedAt = now;
            document.RejectionReason = reason;
        }

        profile.DocumentVerificationStatus = approve ? DocumentVerificationStatus.Approved : DocumentVerificationStatus.Rejected;
        profile.DocumentRejectionReason = reason;
        audit.Add(adminId, approve ? AdminActions.ApproveVerification : AdminActions.RejectVerification, AdminTargets.User, userId,
            approve ? $"{pending.Count} document(s)" : $"{pending.Count} document(s): {reason}");
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Admin {AdminId} {Decision} the verification documents of user {UserId}", adminId, approve ? "approved" : "rejected", userId);
        if (profile.User.Email is { } email && !profile.User.IsDeleted)
        {
            emails.Enqueue(EmailTemplates.VerificationReviewed(email, profile.User.FullName, approve, app.Value.Link("/profile")));
        }

        return ServiceResult<AdminVerificationDetailDto>.Ok((await GetAsync(userId, cancellationToken))!);
    }
}

// ===================== Controller =====================

/// <summary>Document verification review. Admin role only; every decision is audit-logged.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
[Route(ApiRoutes.Prefix + "/admin/verifications")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminVerificationsController(AdminVerificationService verifications) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage => ("Not found.", "This user or document doesn't exist.");

    [HttpGet]
    [ProducesResponseType<PagedResult<AdminVerificationRowDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] AdminVerificationQuery query, CancellationToken cancellationToken) =>
        Ok(await verifications.ListAsync(query, cancellationToken));

    [HttpGet("{userId:guid}")]
    [ProducesResponseType<AdminVerificationDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid userId, CancellationToken cancellationToken) =>
        await verifications.GetAsync(userId, cancellationToken) is { } detail ? Ok(detail) : ToResponse(ServiceResult<NoValue>.NotFound());

    /// <summary>One of the user's documents, inline (never cached).</summary>
    [HttpGet("{userId:guid}/documents/{id:guid}/file")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download(Guid userId, Guid id, CancellationToken cancellationToken) =>
        await verifications.OpenAsync(userId, id, cancellationToken) is { } file
            ? DocumentFileResults.Stream(this, file)
            : ToResponse(ServiceResult<NoValue>.NotFound());

    [HttpPost("{userId:guid}/approve")]
    [ProducesResponseType<AdminVerificationDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Approve(Guid userId, CancellationToken cancellationToken) =>
        ToResponse(await verifications.ApproveAsync(CurrentUserId, userId, cancellationToken));

    [HttpPost("{userId:guid}/reject")]
    [ProducesResponseType<AdminVerificationDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reject(Guid userId, ReasonRequest request, CancellationToken cancellationToken) =>
        ToResponse(await verifications.RejectAsync(CurrentUserId, userId, request.Reason, cancellationToken));
}
