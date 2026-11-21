using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Deals;

// ===================== DTOs =====================

/// <summary>GET /admin/deals filters. Dates are on CreatedAt (UTC days, inclusive); category may be a parent or a subcategory.</summary>
public sealed class AdminDealQuery : PageQuery
{
    public string? Status { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public Guid? CategoryId { get; init; }

    /// <summary>Delivery state.</summary>
    public Guid? StateId { get; init; }

    public DealStatus? ParsedStatus => Enum.TryParse<DealStatus>(Status, ignoreCase: true, out var s) ? s : null;
}

public sealed class AdminDealQueryValidator : AbstractValidator<AdminDealQuery>
{
    public AdminDealQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.Status).Must((q, _) => q.ParsedStatus is not null)
            .WithMessage("Status must be Open, Finalized, Declined, Cancelled or Expired.")
            .When(q => !string.IsNullOrWhiteSpace(q.Status));
        RuleFor(q => q.To).Must((q, to) => to >= q.From).WithMessage("The end date can't be before the start date.")
            .When(q => q.From is not null && q.To is not null);
    }
}

/// <summary>A deal party with everything an admin may see.</summary>
public sealed record AdminPartyDto(
    Guid UserId,
    string Role,
    string FullName,
    string CompanyName,
    string Mobile,
    string Email,
    string? Gstin,
    string CityName,
    string StateName,
    bool IsEmailVerified,
    bool IsGstinVerified,
    DateTime MemberSince);

public sealed record AdminOfferDto(
    Guid Id,
    int Sequence,
    string OfferedBy,
    Guid OfferedByUserId,
    decimal Quantity,
    decimal? PricePerUnit,
    string Quality,
    string? Note,
    bool IsBelowMoq,
    string Status,
    DateTime ExpiresAt,
    DateTime CreatedAt);

public sealed record AdminDealListItemDto(
    Guid Id,
    string DealNumber,
    string Status,
    DealProductDto Product,
    AdminPartyDto Buyer,
    AdminPartyDto Seller,
    DealTermsDto CurrentTerms,
    DealTermsDto? Agreed,
    string DeliveryStateName,
    string DeliveryCityName,
    int CounterCount,
    DateTime CreatedAt,
    DateTime LastActivityAt,
    DateTime? FinalizedAt,
    DateTime? ClosedAt);

public sealed record AdminDealDetailDto(
    Guid Id,
    string DealNumber,
    string Status,
    DealProductDto Product,
    AdminPartyDto Buyer,
    AdminPartyDto Seller,
    DealTermsDto CurrentTerms,
    DealTermsDto? Agreed,
    string DeliveryStateName,
    string DeliveryCityName,
    DateOnly? NeededBy,
    int CounterCount,
    Guid? TurnUserId,
    IReadOnlyList<AdminOfferDto> Offers,
    DateTime CreatedAt,
    DateTime LastActivityAt,
    DateTime? FinalizedAt,
    DateTime? ClosedAt);

/// <summary>GET /admin/deals/{id}/summary: a finalized deal in one record (for the Admin screens and downloads later).</summary>
public sealed record AdminDealSummaryDto(
    string DealNumber,
    DateTime RequestedAt,
    DateTime FinalizedAt,
    DealProductDto Product,
    decimal AgreedQuantity,
    string UnitSymbol,
    decimal AgreedPrice,
    string AgreedQuality,
    decimal TotalValue,
    string Currency,
    AdminPartyDto Buyer,
    AdminPartyDto Seller,
    int Rounds,
    string DeliveryStateName,
    string DeliveryCityName);

// ===================== Service =====================

/// <summary>Read-only views of every deal, with full identities, for admins.</summary>
public sealed class AdminDealService(AppDbContext db, DealMapper mapper)
{
    public async Task<PagedResult<AdminDealListItemDto>> ListAsync(AdminDealQuery query, CancellationToken cancellationToken)
    {
        var deals = db.Set<Deal>().AsNoTracking();
        if (query.ParsedStatus is { } status)
        {
            deals = deals.Where(d => d.Status == status);
        }

        if (query.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            deals = deals.Where(d => d.CreatedAt >= start);
        }

        if (query.To is { } to)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            deals = deals.Where(d => d.CreatedAt < end);
        }

        if (query.CategoryId is { } categoryId)
        {
            var categories = db.Set<Category>().Where(c => c.Id == categoryId || c.ParentId == categoryId).Select(c => c.Id);
            deals = deals.Where(d => categories.Contains(d.ProductCategoryId));
        }

        if (query.StateId is { } stateId)
        {
            deals = deals.Where(d => d.DeliveryStateId == stateId);
        }

        var total = await deals.CountAsync(cancellationToken);
        var page = await deals
            .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Include(d => d.Offers).Include(d => d.DeliveryState).Include(d => d.DeliveryCity)
            .ToListAsync(cancellationToken);

        var parties = await mapper.LoadPartiesAsync(page.SelectMany(d => new[] { d.BuyerUserId, d.SellerUserId }), cancellationToken);
        var items = page.Select(d => new AdminDealListItemDto(
            d.Id,
            d.DealNumber,
            d.Status.ToString(),
            DealMapper.Product(d),
            Party(parties[d.BuyerUserId], DealMapper.BuyerRole),
            Party(parties[d.SellerUserId], DealMapper.SellerRole),
            DealMapper.Terms(DealMapper.LatestOffer(d)),
            DealMapper.Agreed(d),
            d.DeliveryState.Name,
            d.DeliveryCity.Name,
            d.CounterCount,
            d.CreatedAt,
            d.LastActivityAt,
            d.FinalizedAt,
            d.ClosedAt)).ToList();
        return new PagedResult<AdminDealListItemDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<AdminDealDetailDto?> GetAsync(Guid dealId, CancellationToken cancellationToken)
    {
        if (await LoadAsync(dealId, cancellationToken) is not var (d, buyer, seller))
        {
            return null;
        }

        return new AdminDealDetailDto(
            d.Id,
            d.DealNumber,
            d.Status.ToString(),
            DealMapper.Product(d),
            buyer,
            seller,
            DealMapper.Terms(DealMapper.LatestOffer(d)),
            DealMapper.Agreed(d),
            d.DeliveryState.Name,
            d.DeliveryCity.Name,
            d.NeededBy,
            d.CounterCount,
            d.TurnUserId,
            d.Offers.OrderBy(o => o.Sequence).Select(o => new AdminOfferDto(
                o.Id, o.Sequence, DealMapper.RoleOf(d, o.OfferedByUserId), o.OfferedByUserId, o.Quantity, o.PricePerUnit,
                o.Quality, o.Note, o.IsBelowMoq, o.Status.ToString(), o.ExpiresAt, o.CreatedAt)).ToList(),
            d.CreatedAt,
            d.LastActivityAt,
            d.FinalizedAt,
            d.ClosedAt);
    }

    /// <summary>Finalized deals only (409 otherwise).</summary>
    public async Task<ServiceResult<AdminDealSummaryDto>> SummaryAsync(Guid dealId, CancellationToken cancellationToken)
    {
        if (await LoadAsync(dealId, cancellationToken) is not var (d, buyer, seller))
        {
            return ServiceResult<AdminDealSummaryDto>.NotFound();
        }

        if (d is not { Status: DealStatus.Finalized, AgreedQuantity: { } quantity, AgreedPrice: { } price, AgreedQuality: { } quality, FinalizedAt: { } finalizedAt })
        {
            return ServiceResult<AdminDealSummaryDto>.Fail(ServiceProblem.Conflict(
                DealErrorCodes.NotFinalized, "This deal isn't finalized.", "A summary is only available for finalized deals."));
        }

        return ServiceResult<AdminDealSummaryDto>.Ok(new AdminDealSummaryDto(
            d.DealNumber,
            d.CreatedAt,
            finalizedAt,
            DealMapper.Product(d),
            quantity,
            d.UnitSymbol,
            price,
            quality,
            DealMapper.Total(quantity, price)!.Value,
            "INR",
            buyer,
            seller,
            d.Offers.Count,
            d.DeliveryState.Name,
            d.DeliveryCity.Name));
    }

    private async Task<(Deal Deal, AdminPartyDto Buyer, AdminPartyDto Seller)?> LoadAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var deal = await db.Set<Deal>().AsNoTracking()
            .Include(d => d.Offers).Include(d => d.DeliveryState).Include(d => d.DeliveryCity)
            .FirstOrDefaultAsync(d => d.Id == dealId, cancellationToken);
        if (deal is null)
        {
            return null;
        }

        var parties = await mapper.LoadPartiesAsync([deal.BuyerUserId, deal.SellerUserId], cancellationToken);
        return (deal, Party(parties[deal.BuyerUserId], DealMapper.BuyerRole), Party(parties[deal.SellerUserId], DealMapper.SellerRole));
    }

    private static AdminPartyDto Party(DealParty p, string role) => new(
        p.UserId, role, p.FullName, p.CompanyName, p.Mobile, p.Email, p.Gstin, p.CityName, p.StateName,
        p.IsEmailVerified, p.IsGstinVerified, p.MemberSince);
}

// ===================== Controller =====================

/// <summary>Admin views of every deal, with full identities. Admin role only; screens come in the Admin task.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
[Route(ApiRoutes.Prefix + "/admin/deals")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminDealsController(AdminDealService deals) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage => ("Deal not found.", "This deal doesn't exist.");

    [HttpGet]
    [ProducesResponseType<PagedResult<AdminDealListItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] AdminDealQuery query, CancellationToken cancellationToken) =>
        Ok(await deals.ListAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<AdminDealDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        await deals.GetAsync(id, cancellationToken) is { } deal
            ? Ok(deal)
            : Problem(statusCode: StatusCodes.Status404NotFound, title: NotFoundMessage.Title, detail: NotFoundMessage.Detail);

    [HttpGet("{id:guid}/summary")]
    [ProducesResponseType<AdminDealSummaryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Summary(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await deals.SummaryAsync(id, cancellationToken));
}
