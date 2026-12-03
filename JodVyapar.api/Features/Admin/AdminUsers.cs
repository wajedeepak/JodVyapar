using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Activity;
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

public sealed class AdminUserQuery : PageQuery
{
    private readonly string? _q;

    /// <summary>Matches name, email or company (contains).</summary>
    public string? Q { get => _q; init => _q = TextInput.NullIfBlank(value); }

    /// <summary>Buyer, Seller or Admin (held role).</summary>
    public string? Role { get; init; }

    public Guid? StateId { get; init; }
    public bool? Verified { get; init; }
    public bool? Suspended { get; init; }
}

public sealed class AdminUserQueryValidator : AbstractValidator<AdminUserQuery>
{
    public AdminUserQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.Q).MaximumLength(100).WithMessage("Search text must be 100 characters or fewer.");
        RuleFor(q => q.Role).Must(r => r is null || AppRoles.All.Contains(r)).WithMessage("Role must be Buyer, Seller or Admin.");
    }
}

/// <summary>Body of POST admin/users/{id}/suspend and admin/products/{id}/hide.</summary>
public sealed class ReasonRequest
{
    public const int MaxLength = 200;

    private readonly string _reason = "";

    public string Reason { get => _reason; init => _reason = value?.Trim() ?? ""; }
}

public sealed class ReasonRequestValidator : AbstractValidator<ReasonRequest>
{
    public ReasonRequestValidator() =>
        RuleFor(r => r.Reason)
            .NotEmpty().WithMessage("Please give a reason.")
            .MaximumLength(ReasonRequest.MaxLength).WithMessage($"The reason must be {ReasonRequest.MaxLength} characters or fewer.");
}

public sealed record AdminUserRowDto(
    Guid Id,
    string FullName,
    string Email,
    string? CompanyName,
    string? CityName,
    string? StateName,
    IReadOnlyList<string> Roles,
    bool IsEmailVerified,
    bool IsSuspended,
    DateTime CreatedAt);

public sealed record AdminUserCountsDto(
    int Products,
    int ActiveProducts,
    int HiddenProducts,
    int DealsAsBuyer,
    int DealsAsSeller,
    int OpenDeals,
    int FinalizedDeals,
    int Searches,
    int QuoteRequests,
    DateTime? LastActivityAt);

/// <summary>A report about this user's product, or a deal they're in.</summary>
public sealed record AdminUserReportDto(Guid Id, string TargetType, Guid TargetId, string Reason, string Status, DateTime CreatedAt);

public sealed record AdminUserDetailDto(
    Guid Id,
    string FullName,
    string Email,
    bool IsEmailVerified,
    IReadOnlyList<string> Roles,
    string? CompanyName,
    string? Mobile,
    string? Gstin,
    bool IsGstinVerified,
    string? CityName,
    string? StateName,
    string? About,
    bool IsSuspended,
    DateTime? SuspendedAt,
    string? SuspendedReason,
    bool IsDeleted,
    DateTime CreatedAt,
    AdminUserCountsDto Counts,
    IReadOnlyList<AdminUserReportDto> Reports);

// ===================== Service =====================

/// <summary>
/// User management. Suspending is reversible: it blocks sign-in and existing tokens (SuspensionCheck), takes
/// the user's products out of search (CandidateQueries) and cancels their open deals, telling the other party
/// without identities. Admins can't suspend themselves or other admins. Every action is audit-logged.
/// </summary>
public sealed class AdminUserService(
    AppDbContext db,
    AdminAuditWriter audit,
    SuspensionCheck suspensions,
    DealNotifier notifier,
    IActivityLogger activityLogger,
    ILogger<AdminUserService> logger)
{
    public const string DealCloseReason = "Closed by JodVyapar.";

    public async Task<PagedResult<AdminUserRowDto>> ListAsync(AdminUserQuery query, CancellationToken cancellationToken)
    {
        var users = db.Users.AsNoTracking().IgnoreQueryFilters();
        if (query.Q is { } q)
        {
            users = users.Where(u => u.FullName.Contains(q) || u.Email!.Contains(q) || (u.CompanyProfile != null && u.CompanyProfile.CompanyName.Contains(q)));
        }

        if (query.Role is { } role)
        {
            var normalized = role.ToUpperInvariant();
            users = users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.NormalizedName == normalized)));
        }

        if (query.StateId is { } stateId)
        {
            users = users.Where(u => u.CompanyProfile != null && u.CompanyProfile.StateId == stateId);
        }

        if (query.Verified is { } verified)
        {
            users = users.Where(u => u.EmailConfirmed == verified);
        }

        if (query.Suspended is { } suspended)
        {
            users = users.Where(u => u.IsSuspended == suspended);
        }

        var total = await users.CountAsync(cancellationToken);
        var page = await users
            .OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(u => new
            {
                u.Id,
                u.FullName,
                Email = u.Email ?? "",
                CompanyName = u.CompanyProfile != null ? u.CompanyProfile.CompanyName : null,
                CityName = u.CompanyProfile != null ? u.CompanyProfile.City.Name : null,
                StateName = u.CompanyProfile != null ? u.CompanyProfile.State.Name : null,
                u.EmailConfirmed,
                u.IsSuspended,
                u.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        var roles = await RolesAsync(page.Select(u => u.Id), cancellationToken);
        var items = page.Select(u => new AdminUserRowDto(
            u.Id, u.FullName, u.Email, u.CompanyName, u.CityName, u.StateName, roles.GetValueOrDefault(u.Id, []),
            u.EmailConfirmed, u.IsSuspended, u.CreatedAt)).ToList();
        return new PagedResult<AdminUserRowDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<AdminUserDetailDto?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().IgnoreQueryFilters()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.Id,
                u.FullName,
                Email = u.Email ?? "",
                u.EmailConfirmed,
                u.IsSuspended,
                u.SuspendedAt,
                u.SuspendedReason,
                u.IsDeleted,
                u.CreatedAt,
                Company = u.CompanyProfile == null ? null : new
                {
                    u.CompanyProfile.CompanyName,
                    u.CompanyProfile.Mobile,
                    u.CompanyProfile.Gstin,
                    u.CompanyProfile.IsGstinVerified,
                    CityName = u.CompanyProfile.City.Name,
                    StateName = u.CompanyProfile.State.Name,
                    u.CompanyProfile.About,
                },
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return null;
        }

        var products = db.Set<Product>().AsNoTracking().Where(p => p.SellerUserId == userId);
        var deals = db.Set<Deal>().AsNoTracking().Where(d => d.BuyerUserId == userId || d.SellerUserId == userId);
        var searches = db.Set<ActivityEvent>().AsNoTracking().Where(e => e.ActorUserId == userId);
        var counts = new AdminUserCountsDto(
            await products.CountAsync(cancellationToken),
            await products.CountAsync(p => p.Status == ProductStatus.Active && p.HiddenAt == null, cancellationToken),
            await products.CountAsync(p => p.HiddenAt != null, cancellationToken),
            await deals.CountAsync(d => d.BuyerUserId == userId, cancellationToken),
            await deals.CountAsync(d => d.SellerUserId == userId, cancellationToken),
            await deals.CountAsync(d => d.Status == DealStatus.Open, cancellationToken),
            await deals.CountAsync(d => d.Status == DealStatus.Finalized, cancellationToken),
            await searches.CountAsync(e => e.EventType == ActivityEventTypes.SearchPerformed, cancellationToken),
            await deals.CountAsync(d => d.BuyerUserId == userId, cancellationToken),
            await searches.MaxAsync(e => (DateTime?)e.CreatedAt, cancellationToken));

        var productIds = products.Select(p => p.Id);
        var dealIds = deals.Select(d => d.Id);
        var reports = await db.Set<Report>().AsNoTracking()
            .Where(r => (r.TargetType == ReportTargetType.Product && productIds.Contains(r.TargetId))
                || (r.TargetType == ReportTargetType.Deal && dealIds.Contains(r.TargetId)))
            .OrderByDescending(r => r.CreatedAt)
            .Take(50)
            .Select(r => new AdminUserReportDto(r.Id, r.TargetType.ToString(), r.TargetId, r.Reason.ToString(), r.Status.ToString(), r.CreatedAt))
            .ToListAsync(cancellationToken);

        var roles = (await RolesAsync([userId], cancellationToken)).GetValueOrDefault(userId, []);
        var c = user.Company;
        return new AdminUserDetailDto(
            user.Id, user.FullName, user.Email, user.EmailConfirmed, roles, c?.CompanyName, c?.Mobile, c?.Gstin, c?.IsGstinVerified ?? false,
            c?.CityName, c?.StateName, c?.About, user.IsSuspended, user.SuspendedAt, user.SuspendedReason, user.IsDeleted, user.CreatedAt,
            counts, reports);
    }

    public async Task<ServiceResult<AdminUserDetailDto>> SuspendAsync(Guid adminId, Guid userId, string reason, CancellationToken cancellationToken)
    {
        var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return ServiceResult<AdminUserDetailDto>.NotFound();
        }

        if (userId == adminId || await IsAdminAsync(userId, cancellationToken))
        {
            return ServiceResult<AdminUserDetailDto>.Fail(ServiceProblem.Conflict(
                AdminErrorCodes.CannotSuspendAdmin, "Admins can't be suspended.", "Admin accounts, including your own, can't be suspended here."));
        }

        var now = DateTime.UtcNow;
        user.IsSuspended = true;
        user.SuspendedAt = now;
        user.SuspendedReason = reason;

        // Their open deals can't continue: cancel them, recording that JodVyapar closed them.
        var openDeals = await db.Set<Deal>()
            .Where(d => d.Status == DealStatus.Open && (d.BuyerUserId == userId || d.SellerUserId == userId))
            .Include(d => d.Offers)
            .ToListAsync(cancellationToken);
        foreach (var deal in openDeals)
        {
            foreach (var offer in deal.Offers.Where(o => o.Status == OfferStatus.Pending))
            {
                offer.Status = OfferStatus.Withdrawn;
            }

            deal.Status = DealStatus.Cancelled;
            deal.TurnUserId = null;
            deal.ClosedAt = now;
            deal.LastActivityAt = now;
            deal.CloseReason = DealCloseReason;
            deal.Version++;
        }

        audit.Add(adminId, AdminActions.SuspendUser, AdminTargets.User, userId, $"{reason} (open deals cancelled: {openDeals.Count})");
        await db.SaveChangesAsync(cancellationToken);
        suspensions.Forget(userId);
        logger.LogInformation("Admin {AdminId} suspended user {UserId}; {Count} open deal(s) cancelled", adminId, userId, openDeals.Count);

        foreach (var deal in openDeals)
        {
            await activityLogger.LogAsync(
                ActivityEventTypes.DealCancelled, adminId, ActivityTargetTypes.Deal, deal.Id, cancellationToken,
                new { dealId = deal.Id, round = deal.Offers.Max(o => o.Sequence) });
            await notifier.ClosedByJodVyaparAsync(deal, deal.OtherParty(userId), cancellationToken);
        }

        return ServiceResult<AdminUserDetailDto>.Ok((await GetAsync(userId, cancellationToken))!);
    }

    public async Task<ServiceResult<AdminUserDetailDto>> ReactivateAsync(Guid adminId, Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return ServiceResult<AdminUserDetailDto>.NotFound();
        }

        if (user.IsSuspended)
        {
            user.IsSuspended = false;
            user.SuspendedAt = null;
            user.SuspendedReason = null;
            audit.Add(adminId, AdminActions.ReactivateUser, AdminTargets.User, userId);
            await db.SaveChangesAsync(cancellationToken);
            suspensions.Forget(userId);
            logger.LogInformation("Admin {AdminId} reactivated user {UserId}", adminId, userId);
        }

        return ServiceResult<AdminUserDetailDto>.Ok((await GetAsync(userId, cancellationToken))!);
    }

    private Task<bool> IsAdminAsync(Guid userId, CancellationToken cancellationToken) =>
        db.UserRoles.AnyAsync(ur => ur.UserId == userId && db.Roles.Any(r => r.Id == ur.RoleId && r.NormalizedName == "ADMIN"), cancellationToken);

    private async Task<Dictionary<Guid, IReadOnlyList<string>>> RolesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.ToList();
        var rows = await db.UserRoles.AsNoTracking()
            .Where(ur => ids.Contains(ur.UserId))
            .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, r.Name })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.UserId).ToDictionary(g => g.Key, g => AppRoles.Ordered(g.Select(r => r.Name!)));
    }
}

// ===================== Controller =====================

[ApiController]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
[Route(ApiRoutes.Prefix + "/admin/users")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminUsersController(AdminUserService users) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage => ("User not found.", "This user doesn't exist.");

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] AdminUserQuery query, CancellationToken cancellationToken) =>
        Ok(await users.ListAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        await users.GetAsync(id, cancellationToken) is { } user ? Ok(user) : ToResponse(ServiceResult<AdminUserDetailDto>.NotFound());

    /// <summary>Suspends the user (not admins) and cancels their open deals. Reversible with reactivate.</summary>
    [HttpPost("{id:guid}/suspend")]
    public async Task<IActionResult> Suspend(Guid id, ReasonRequest request, CancellationToken cancellationToken) =>
        ToResponse(await users.SuspendAsync(CurrentUserId, id, request.Reason, cancellationToken));

    [HttpPost("{id:guid}/reactivate")]
    public async Task<IActionResult> Reactivate(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await users.ReactivateAsync(CurrentUserId, id, cancellationToken));
}
