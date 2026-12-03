using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Reports;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Admin;

// ===================== DTOs =====================

public sealed class AdminReportQuery : PageQuery
{
    /// <summary>Open (default when omitted: all), Dismissed or ActionTaken.</summary>
    public string? Status { get; init; }

    /// <summary>Product or Deal.</summary>
    public string? TargetType { get; init; }

    public ReportStatus? ParsedStatus => Enum.TryParse<ReportStatus>(Status, ignoreCase: true, out var s) ? s : null;
    public ReportTargetType? ParsedTargetType => Enum.TryParse<ReportTargetType>(TargetType, ignoreCase: true, out var t) ? t : null;
}

public sealed class AdminReportQueryValidator : AbstractValidator<AdminReportQuery>
{
    public AdminReportQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.Status).Must((q, _) => q.ParsedStatus is not null).WithMessage("Status must be Open, Dismissed or ActionTaken.")
            .When(q => !string.IsNullOrWhiteSpace(q.Status));
        RuleFor(q => q.TargetType).Must((q, _) => q.ParsedTargetType is not null).WithMessage("Target type must be Product or Deal.")
            .When(q => !string.IsNullOrWhiteSpace(q.TargetType));
    }
}

/// <summary>Body of POST admin/reports/{id}/resolve. Resolving never acts by itself: hide or suspend first.</summary>
public sealed class ResolveReportRequest
{
    private readonly string? _note;

    /// <summary>Dismissed or ActionTaken.</summary>
    public string Outcome { get; init; } = "";

    public string? Note { get => _note; init => _note = TextInput.NullIfBlank(value); }

    public ReportStatus? ParsedOutcome =>
        Enum.TryParse<ReportStatus>(Outcome, ignoreCase: true, out var o) && o != ReportStatus.Open ? o : null;
}

public sealed class ResolveReportRequestValidator : AbstractValidator<ResolveReportRequest>
{
    public ResolveReportRequestValidator()
    {
        RuleFor(r => r.Outcome).Must((r, _) => r.ParsedOutcome is not null).WithMessage("Outcome must be Dismissed or ActionTaken.");
        RuleFor(r => r.Note).MaximumLength(500).WithMessage("The note must be 500 characters or fewer.");
    }
}

public sealed record AdminReportRowDto(
    Guid Id,
    string TargetType,
    Guid TargetId,
    string TargetLabel,
    string Reason,
    string? Details,
    string Status,
    AdminSellerRefDto Reporter,
    DateTime CreatedAt);

/// <summary>What a report is about: the product (with its seller) or the deal (with both parties).</summary>
public sealed record AdminReportTargetDto(
    string TargetType,
    Guid TargetId,
    bool Exists,
    string Label,
    string? Status,
    bool IsHidden,
    AdminSellerRefDto? Seller,
    AdminSellerRefDto? Buyer);

public sealed record AdminReportDetailDto(
    Guid Id,
    string Reason,
    string? Details,
    string Status,
    AdminSellerRefDto Reporter,
    DateTime CreatedAt,
    DateTime? ResolvedAt,
    string? ResolvedByName,
    string? ResolutionNote,
    AdminReportTargetDto Target,
    int OtherOpenReportsOnTarget);

// ===================== Service =====================

/// <summary>The report queue. Resolving records the outcome; hiding or suspending is done through those endpoints.</summary>
public sealed class AdminReportService(AppDbContext db, AdminAuditWriter audit)
{
    public async Task<PagedResult<AdminReportRowDto>> ListAsync(AdminReportQuery query, CancellationToken cancellationToken)
    {
        var reports = db.Set<Report>().AsNoTracking();
        if (query.ParsedStatus is { } status)
        {
            reports = reports.Where(r => r.Status == status);
        }

        if (query.ParsedTargetType is { } type)
        {
            reports = reports.Where(r => r.TargetType == type);
        }

        var total = await reports.CountAsync(cancellationToken);
        var page = await reports
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .ToListAsync(cancellationToken);

        var people = await PeopleAsync(page.Select(r => r.ReporterUserId), cancellationToken);
        var labels = await LabelsAsync(page, cancellationToken);
        var items = page.Select(r => new AdminReportRowDto(
            r.Id, r.TargetType.ToString(), r.TargetId, labels.GetValueOrDefault(r.TargetId, "(no longer exists)"), r.Reason.ToString(), r.Details,
            r.Status.ToString(), people.GetValueOrDefault(r.ReporterUserId) ?? Unknown(r.ReporterUserId), r.CreatedAt)).ToList();
        return new PagedResult<AdminReportRowDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<AdminReportDetailDto?> GetAsync(Guid reportId, CancellationToken cancellationToken)
    {
        var report = await db.Set<Report>().AsNoTracking().FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);
        if (report is null)
        {
            return null;
        }

        AdminReportTargetDto target;
        var ids = new List<Guid> { report.ReporterUserId };
        if (report.ResolvedByUserId is { } resolver)
        {
            ids.Add(resolver);
        }

        if (report.TargetType == ReportTargetType.Product)
        {
            var product = await db.Set<Product>().AsNoTracking().IgnoreQueryFilters()
                .Where(p => p.Id == report.TargetId)
                .Select(p => new { p.Title, p.Status, p.IsDeleted, p.HiddenAt, p.SellerUserId })
                .FirstOrDefaultAsync(cancellationToken);
            if (product is not null)
            {
                ids.Add(product.SellerUserId);
            }

            var people = await PeopleAsync(ids, cancellationToken);
            target = product is null
                ? new AdminReportTargetDto("Product", report.TargetId, false, "(no longer exists)", null, false, null, null)
                : new AdminReportTargetDto(
                    "Product", report.TargetId, !product.IsDeleted, product.Title,
                    product.IsDeleted ? "Deleted" : product.HiddenAt is not null ? AdminProductStatuses.Hidden : product.Status.ToString(),
                    product.HiddenAt is not null, people.GetValueOrDefault(product.SellerUserId), null);
            return Detail(report, people, target, await OthersAsync(report, cancellationToken));
        }
        else
        {
            var deal = await db.Set<Deal>().AsNoTracking()
                .Where(d => d.Id == report.TargetId)
                .Select(d => new { d.DealNumber, d.ProductTitle, d.Status, d.BuyerUserId, d.SellerUserId })
                .FirstOrDefaultAsync(cancellationToken);
            if (deal is not null)
            {
                ids.AddRange([deal.BuyerUserId, deal.SellerUserId]);
            }

            var people = await PeopleAsync(ids, cancellationToken);
            target = deal is null
                ? new AdminReportTargetDto("Deal", report.TargetId, false, "(no longer exists)", null, false, null, null)
                : new AdminReportTargetDto(
                    "Deal", report.TargetId, true, $"{deal.DealNumber} · {deal.ProductTitle}", deal.Status.ToString(), false,
                    people.GetValueOrDefault(deal.SellerUserId), people.GetValueOrDefault(deal.BuyerUserId));
            return Detail(report, people, target, await OthersAsync(report, cancellationToken));
        }
    }

    public async Task<ServiceResult<AdminReportDetailDto>> ResolveAsync(Guid adminId, Guid reportId, ResolveReportRequest request, CancellationToken cancellationToken)
    {
        var report = await db.Set<Report>().FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);
        if (report is null)
        {
            return ServiceResult<AdminReportDetailDto>.NotFound();
        }

        if (report.Status != ReportStatus.Open)
        {
            return ServiceResult<AdminReportDetailDto>.Fail(ServiceProblem.Conflict(
                AdminErrorCodes.ReportResolved, "Already resolved.", "This report has already been resolved."));
        }

        report.Status = request.ParsedOutcome!.Value;
        report.ResolvedAt = DateTime.UtcNow;
        report.ResolvedByUserId = adminId;
        report.ResolutionNote = request.Note;
        audit.Add(adminId, AdminActions.ResolveReport, AdminTargets.Report, reportId, $"{report.Status}{(request.Note is { } note ? ": " + note : "")}");
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<AdminReportDetailDto>.Ok((await GetAsync(reportId, cancellationToken))!);
    }

    private static AdminReportDetailDto Detail(Report r, Dictionary<Guid, AdminSellerRefDto> people, AdminReportTargetDto target, int others) => new(
        r.Id, r.Reason.ToString(), r.Details, r.Status.ToString(), people.GetValueOrDefault(r.ReporterUserId) ?? Unknown(r.ReporterUserId),
        r.CreatedAt, r.ResolvedAt, r.ResolvedByUserId is { } by ? people.GetValueOrDefault(by)?.FullName : null, r.ResolutionNote, target, others);

    private Task<int> OthersAsync(Report report, CancellationToken cancellationToken) =>
        db.Set<Report>().CountAsync(
            r => r.Id != report.Id && r.TargetType == report.TargetType && r.TargetId == report.TargetId && r.Status == ReportStatus.Open,
            cancellationToken);

    private async Task<Dictionary<Guid, string>> LabelsAsync(IReadOnlyList<Report> reports, CancellationToken cancellationToken)
    {
        var productIds = reports.Where(r => r.TargetType == ReportTargetType.Product).Select(r => r.TargetId).Distinct().ToList();
        var dealIds = reports.Where(r => r.TargetType == ReportTargetType.Deal).Select(r => r.TargetId).Distinct().ToList();
        var products = await db.Set<Product>().AsNoTracking().IgnoreQueryFilters()
            .Where(p => productIds.Contains(p.Id)).Select(p => new { p.Id, Label = p.Title }).ToListAsync(cancellationToken);
        var deals = await db.Set<Deal>().AsNoTracking()
            .Where(d => dealIds.Contains(d.Id)).Select(d => new { d.Id, Label = d.DealNumber + " · " + d.ProductTitle }).ToListAsync(cancellationToken);
        return products.Concat(deals).ToDictionary(x => x.Id, x => x.Label);
    }

    private async Task<Dictionary<Guid, AdminSellerRefDto>> PeopleAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        return await db.Users.AsNoTracking().IgnoreQueryFilters()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new AdminSellerRefDto(u.Id, u.FullName, u.CompanyProfile != null ? u.CompanyProfile.CompanyName : null))
            .ToDictionaryAsync(p => p.Id, cancellationToken);
    }

    private static AdminSellerRefDto Unknown(Guid id) => new(id, "", null);
}

// ===================== Controller =====================

[ApiController]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
[Route(ApiRoutes.Prefix + "/admin/reports")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminReportsController(AdminReportService reports) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage => ("Report not found.", "This report doesn't exist.");

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] AdminReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.ListAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        await reports.GetAsync(id, cancellationToken) is { } report ? Ok(report) : ToResponse(ServiceResult<AdminReportDetailDto>.NotFound());

    /// <summary>Records the outcome (Dismissed or ActionTaken) and a note. It never hides or suspends anything by itself.</summary>
    [HttpPost("{id:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid id, ResolveReportRequest request, CancellationToken cancellationToken) =>
        ToResponse(await reports.ResolveAsync(CurrentUserId, id, request, cancellationToken));
}
