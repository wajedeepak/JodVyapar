using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Admin;

public sealed class AuditLogQuery : PageQuery
{
    public Guid? AdminId { get; init; }

    /// <summary>User, Product, Deal, Report or Category.</summary>
    public string? TargetType { get; init; }
}

public sealed class AuditLogQueryValidator : AbstractValidator<AuditLogQuery>
{
    public AuditLogQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.TargetType)
            .Must(t => t is null or AdminTargets.User or AdminTargets.Product or AdminTargets.Deal or AdminTargets.Report or AdminTargets.Category)
            .WithMessage("Target type must be User, Product, Deal, Report or Category.");
    }
}

public sealed record AuditLogEntryDto(Guid Id, Guid AdminUserId, string AdminName, string Action, string TargetType, Guid? TargetId, string? Details, DateTime CreatedAt);

/// <summary>Overview, metrics and the audit log: all reads. Admin role only.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
[Route(ApiRoutes.Prefix + "/admin")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminOverviewController(AdminMetricsService metrics, AppDbContext db) : ControllerBase
{
    /// <summary>Totals and period figures (with the previous period for comparison). Default: the last 30 days.</summary>
    [HttpGet("overview")]
    [ProducesResponseType<OverviewDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Overview([FromQuery] AdminPeriodQuery query, CancellationToken cancellationToken) =>
        Ok(await metrics.OverviewAsync(query.Resolve(), cancellationToken));

    [HttpGet("metrics/funnel")]
    [ProducesResponseType<FunnelDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Funnel([FromQuery] AdminPeriodQuery query, CancellationToken cancellationToken) =>
        Ok(await metrics.FunnelAsync(query.Resolve(), cancellationToken));

    [HttpGet("metrics/deals")]
    [ProducesResponseType<DealMetricsDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Deals([FromQuery] AdminPeriodQuery query, CancellationToken cancellationToken) =>
        Ok(await metrics.DealMetricsAsync(query.Resolve(), cancellationToken));

    [HttpGet("metrics/top")]
    [ProducesResponseType<TopListsDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Top([FromQuery] AdminPeriodQuery query, CancellationToken cancellationToken) =>
        Ok(await metrics.TopAsync(query.Resolve(), cancellationToken));

    [HttpGet("metrics/timeseries")]
    [ProducesResponseType<TimeSeriesDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> TimeSeries([FromQuery] TimeSeriesQuery query, CancellationToken cancellationToken) =>
        Ok(await metrics.TimeSeriesAsync(query.Metric, query.Interval, query.Resolve(), cancellationToken));

    /// <summary>Every admin action, newest first.</summary>
    [HttpGet("audit-log")]
    [ProducesResponseType<PagedResult<AuditLogEntryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AuditLog([FromQuery] AuditLogQuery query, CancellationToken cancellationToken)
    {
        var entries = db.Set<AdminAuditLog>().AsNoTracking();
        if (query.AdminId is { } adminId)
        {
            entries = entries.Where(e => e.AdminUserId == adminId);
        }

        if (query.TargetType is { } type)
        {
            entries = entries.Where(e => e.TargetType == type);
        }

        var total = await entries.CountAsync(cancellationToken);
        var items = await entries
            .OrderByDescending(e => e.CreatedAt).ThenBy(e => e.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(e => new AuditLogEntryDto(
                e.Id,
                e.AdminUserId,
                db.Users.IgnoreQueryFilters().Where(u => u.Id == e.AdminUserId).Select(u => u.FullName).FirstOrDefault() ?? "",
                e.Action,
                e.TargetType,
                e.TargetId,
                e.Details,
                e.CreatedAt))
            .ToListAsync(cancellationToken);
        return Ok(new PagedResult<AuditLogEntryDto>(items, query.Page, query.PageSize, total));
    }
}
