using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JodVyapar.Api.Features.Reports;

// ===================== Entity =====================

public enum ReportTargetType
{
    Product,
    Deal,
}

public enum ReportReason
{
    ContactDetails,
    Misleading,
    Spam,
    Inappropriate,
    Other,
}

public enum ReportStatus
{
    Open,
    Dismissed,

    /// <summary>An admin acted on it (hid the product or suspended a user, through those endpoints).</summary>
    ActionTaken,
}

/// <summary>A user's report about a product or a deal, for admins to review. Rows are never edited by users.</summary>
public class Report
{
    public const int DetailsMaxLength = 500;

    public Guid Id { get; set; }
    public Guid ReporterUserId { get; set; }
    public ReportTargetType TargetType { get; set; }
    public Guid TargetId { get; set; }
    public ReportReason Reason { get; set; }
    public string? Details { get; set; }
    public ReportStatus Status { get; set; } = ReportStatus.Open;
    public DateTime CreatedAt { get; set; }

    public DateTime? ResolvedAt { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public string? ResolutionNote { get; set; }
}

internal sealed class ReportConfiguration : IEntityTypeConfiguration<Report>
{
    public void Configure(EntityTypeBuilder<Report> builder)
    {
        builder.ToTable("Reports");

        builder.Property(r => r.TargetType).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(r => r.Reason).HasConversion<string>().HasMaxLength(30).IsUnicode(false);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(r => r.Details).HasMaxLength(Report.DetailsMaxLength);
        builder.Property(r => r.ResolutionNote).HasMaxLength(500);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.ResolvedByUserId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.ReporterUserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(r => new { r.ReporterUserId, r.TargetType, r.TargetId }).IsUnique().HasFilter("[Status] = 'Open'")
            .HasDatabaseName("UX_Reports_Reporter_Target_Open");
        builder.HasIndex(r => new { r.Status, r.CreatedAt });
    }
}

// ===================== DTOs =====================

/// <summary>Body of POST /reports.</summary>
public sealed class ReportRequest
{
    private readonly string? _details;

    /// <summary>"Product" or "Deal".</summary>
    public string TargetType { get; init; } = "";

    public Guid TargetId { get; init; }

    /// <summary>ContactDetails, Misleading, Spam, Inappropriate or Other.</summary>
    public string Reason { get; init; } = "";

    public string? Details { get => _details; init => _details = TextInput.NullIfBlank(value); }

    public ReportTargetType? ParsedTargetType => Enum.TryParse<ReportTargetType>(TargetType, ignoreCase: true, out var t) ? t : null;
    public ReportReason? ParsedReason => Enum.TryParse<ReportReason>(Reason, ignoreCase: true, out var r) ? r : null;
}

public sealed class ReportRequestValidator : AbstractValidator<ReportRequest>
{
    public ReportRequestValidator()
    {
        RuleFor(r => r.TargetType).Must((r, _) => r.ParsedTargetType is not null).WithMessage("Target type must be Product or Deal.");
        RuleFor(r => r.TargetId).NotEmpty().WithMessage("Please say what you are reporting.");
        RuleFor(r => r.Reason).Must((r, _) => r.ParsedReason is not null).WithMessage("Please choose a reason.");
        RuleFor(r => r.Details)
            .MaximumLength(Report.DetailsMaxLength).WithMessage($"Details must be {Report.DetailsMaxLength} characters or fewer.");
    }
}

public sealed record ReportDto(Guid Id, string TargetType, Guid TargetId, string Reason, string Status, DateTime CreatedAt);

public static class ReportErrorCodes
{
    public const string AlreadyReported = "REPORT_EXISTS";
}

// ===================== Service =====================

/// <summary>
/// Creates reports. A deal can be reported by its members; a product by any Buyer who can see it (not
/// their own). Anyone else gets "not found". One open report per user and target.
/// </summary>
public sealed class ReportService(AppDbContext db, CandidateQueries candidates)
{
    public async Task<ServiceResult<ReportDto>> CreateAsync(Guid userId, bool isBuyer, ReportRequest request, CancellationToken cancellationToken)
    {
        var targetType = request.ParsedTargetType!.Value;
        var canReport = targetType == ReportTargetType.Deal
            ? await db.Set<Deal>().AnyAsync(d => d.Id == request.TargetId && (d.BuyerUserId == userId || d.SellerUserId == userId), cancellationToken)
            : isBuyer && await candidates.PublicProducts(userId).AnyAsync(p => p.Id == request.TargetId, cancellationToken);
        if (!canReport)
        {
            return ServiceResult<ReportDto>.NotFound();
        }

        if (await db.Set<Report>().AnyAsync(
                r => r.ReporterUserId == userId && r.TargetType == targetType && r.TargetId == request.TargetId && r.Status == ReportStatus.Open,
                cancellationToken))
        {
            return AlreadyReported();
        }

        var report = new Report
        {
            ReporterUserId = userId,
            TargetType = targetType,
            TargetId = request.TargetId,
            Reason = request.ParsedReason!.Value,
            Details = request.Details,
            CreatedAt = DateTime.UtcNow,
        };
        db.Add(report);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return AlreadyReported();
        }

        return ServiceResult<ReportDto>.Ok(new ReportDto(
            report.Id, report.TargetType.ToString(), report.TargetId, report.Reason.ToString(), report.Status.ToString(), report.CreatedAt));
    }

    private static ServiceResult<ReportDto> AlreadyReported() =>
        ServiceResult<ReportDto>.Fail(ServiceProblem.Conflict(
            ReportErrorCodes.AlreadyReported, "Already reported.", "You've already reported this. Our team will review it."));
}

// ===================== Controller =====================

[ApiController]
[Authorize]
[Route(ApiRoutes.Prefix + "/reports")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class ReportsController(ReportService reports) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage =>
        ("Not found.", "This product or deal doesn't exist, or you can't report it.");

    /// <summary>Reports a product (any Buyer who can see it) or a deal (its members). 409 if you already have an open report on it.</summary>
    [HttpPost]
    [ProducesResponseType<ReportDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(ReportRequest request, CancellationToken cancellationToken) =>
        ToResponse(
            await reports.CreateAsync(CurrentUserId, User.IsInRole(AppRoles.Buyer), request, cancellationToken),
            dto => StatusCode(StatusCodes.Status201Created, dto));
}
