using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Features.Reports;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Admin;

// ===================== DTOs =====================

public static class AdminProductStatuses
{
    public const string Active = "Active";
    public const string Paused = "Paused";
    public const string Hidden = "Hidden";

    public static readonly IReadOnlyList<string> All = [Active, Paused, Hidden];
}

public sealed class AdminProductQuery : PageQuery
{
    private readonly string? _q;

    /// <summary>Matches the title, or the seller's name or company (contains).</summary>
    public string? Q { get => _q; init => _q = TextInput.NullIfBlank(value); }

    /// <summary>A parent category or a subcategory.</summary>
    public Guid? CategoryId { get; init; }

    public Guid? StateId { get; init; }

    /// <summary>Active, Paused or Hidden (hidden by an admin, whatever the seller's status).</summary>
    public string? Status { get; init; }

    public Guid? SellerId { get; init; }
}

public sealed class AdminProductQueryValidator : AbstractValidator<AdminProductQuery>
{
    public AdminProductQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.Q).MaximumLength(100).WithMessage("Search text must be 100 characters or fewer.");
        RuleFor(q => q.Status).Must(s => s is null || AdminProductStatuses.All.Contains(s)).WithMessage("Status must be Active, Paused or Hidden.");
    }
}

public sealed record AdminSellerRefDto(Guid Id, string FullName, string? CompanyName);

public sealed record AdminProductRowDto(
    Guid Id,
    string Title,
    string CategoryName,
    decimal PriceMin,
    decimal? PriceMax,
    string UnitSymbol,
    decimal MinOrderQty,
    string CityName,
    string StateName,
    string Status,
    bool IsHidden,
    string? ImageUrl,
    AdminSellerRefDto Seller,
    int QuoteRequests,
    DateTime CreatedAt);

public sealed record AdminProductDetailDto(
    Guid Id,
    string Title,
    string? Description,
    string CategoryName,
    bool IsCategoryActive,
    decimal PriceMin,
    decimal? PriceMax,
    string UnitSymbol,
    decimal MinOrderQty,
    string CityName,
    string StateName,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<ProductImageDto> Images,
    string Status,
    bool IsHidden,
    DateTime? HiddenAt,
    string? HiddenReason,
    string? HiddenByName,
    AdminPartyDto Seller,
    int QuoteRequests,
    int OpenDeals,
    int FinalizedDeals,
    IReadOnlyList<AdminUserReportDto> Reports,
    DateTime CreatedAt,
    DateTime UpdatedAt);

// ===================== Service =====================

/// <summary>
/// Product moderation. Hiding is reversible and separate from the seller's own status: a hidden product leaves
/// search, product pages and new quote requests; the seller still sees it with the reason; open deals continue
/// on their snapshot. Deleted products are not listed. Every action is audit-logged.
/// </summary>
public sealed class AdminProductService(AppDbContext db, AdminAuditWriter audit, DealMapper deals)
{
    public async Task<PagedResult<AdminProductRowDto>> ListAsync(AdminProductQuery query, CancellationToken cancellationToken)
    {
        var products = db.Set<Product>().AsNoTracking();
        if (query.Q is { } q)
        {
            var sellers = db.Users.Where(u => u.FullName.Contains(q) || (u.CompanyProfile != null && u.CompanyProfile.CompanyName.Contains(q))).Select(u => u.Id);
            products = products.Where(p => p.Title.Contains(q) || sellers.Contains(p.SellerUserId));
        }

        if (query.CategoryId is { } categoryId)
        {
            products = products.Where(p => p.CategoryId == categoryId || p.Category.ParentId == categoryId);
        }

        if (query.StateId is { } stateId)
        {
            products = products.Where(p => p.StateId == stateId);
        }

        if (query.SellerId is { } sellerId)
        {
            products = products.Where(p => p.SellerUserId == sellerId);
        }

        products = query.Status switch
        {
            AdminProductStatuses.Hidden => products.Where(p => p.HiddenAt != null),
            AdminProductStatuses.Active => products.Where(p => p.HiddenAt == null && p.Status == ProductStatus.Active),
            AdminProductStatuses.Paused => products.Where(p => p.HiddenAt == null && p.Status == ProductStatus.Paused),
            _ => products,
        };

        var total = await products.CountAsync(cancellationToken);
        var page = await products
            .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Select(p => new
            {
                p.Id,
                p.Title,
                CategoryName = p.Category.Parent!.Name + " › " + p.Category.Name,
                p.PriceMin,
                p.PriceMax,
                UnitSymbol = p.Unit.Symbol,
                p.MinOrderQty,
                CityName = p.City.Name,
                StateName = p.State.Name,
                p.Status,
                p.HiddenAt,
                ImageId = p.Images.OrderBy(i => i.SortOrder).Select(i => (Guid?)i.Id).FirstOrDefault(),
                p.SellerUserId,
                p.CreatedAt,
                QuoteRequests = db.Set<Deal>().Count(d => d.ProductId == p.Id),
            })
            .ToListAsync(cancellationToken);

        var sellerIds = page.Select(p => p.SellerUserId).Distinct().ToList();
        var sellerRefs = await db.Users.AsNoTracking().IgnoreQueryFilters()
            .Where(u => sellerIds.Contains(u.Id))
            .Select(u => new AdminSellerRefDto(u.Id, u.FullName, u.CompanyProfile != null ? u.CompanyProfile.CompanyName : null))
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        var items = page.Select(p => new AdminProductRowDto(
            p.Id, p.Title, p.CategoryName, p.PriceMin, p.PriceMax, p.UnitSymbol, p.MinOrderQty, p.CityName, p.StateName,
            StatusOf(p.Status, p.HiddenAt), p.HiddenAt != null, p.ImageId is { } image ? MediaUrls.ProductImage(image) : null,
            sellerRefs.GetValueOrDefault(p.SellerUserId) ?? new AdminSellerRefDto(p.SellerUserId, "", null), p.QuoteRequests, p.CreatedAt)).ToList();
        return new PagedResult<AdminProductRowDto>(items, query.Page, query.PageSize, total);
    }

    public async Task<AdminProductDetailDto?> GetAsync(Guid productId, CancellationToken cancellationToken)
    {
        var p = await db.Set<Product>().AsNoTracking()
            .Where(x => x.Id == productId)
            .Select(x => new
            {
                x.Id,
                x.Title,
                x.Description,
                CategoryName = x.Category.Parent!.Name + " › " + x.Category.Name,
                IsCategoryActive = x.Category.IsActive && x.Category.Parent!.IsActive,
                x.PriceMin,
                x.PriceMax,
                UnitSymbol = x.Unit.Symbol,
                x.MinOrderQty,
                CityName = x.City.Name,
                StateName = x.State.Name,
                x.Keywords,
                Images = x.Images.OrderBy(i => i.SortOrder).Select(i => new ProductImageDto(i.Id, MediaUrls.ProductImage(i.Id), i.SortOrder)).ToList(),
                x.Status,
                x.HiddenAt,
                x.HiddenReason,
                x.HiddenByUserId,
                x.SellerUserId,
                x.CreatedAt,
                x.UpdatedAt,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (p is null)
        {
            return null;
        }

        var parties = await deals.LoadPartiesAsync(p.HiddenByUserId is { } hiddenBy ? [p.SellerUserId, hiddenBy] : [p.SellerUserId], cancellationToken);
        var seller = parties[p.SellerUserId];
        var productDeals = db.Set<Deal>().AsNoTracking().Where(d => d.ProductId == productId);
        var dealIds = productDeals.Select(d => d.Id);
        var reports = await db.Set<Report>().AsNoTracking()
            .Where(r => (r.TargetType == ReportTargetType.Product && r.TargetId == productId) || (r.TargetType == ReportTargetType.Deal && dealIds.Contains(r.TargetId)))
            .OrderByDescending(r => r.CreatedAt)
            .Take(50)
            .Select(r => new AdminUserReportDto(r.Id, r.TargetType.ToString(), r.TargetId, r.Reason.ToString(), r.Status.ToString(), r.CreatedAt))
            .ToListAsync(cancellationToken);

        return new AdminProductDetailDto(
            p.Id, p.Title, p.Description, p.CategoryName, p.IsCategoryActive, p.PriceMin, p.PriceMax, p.UnitSymbol, p.MinOrderQty,
            p.CityName, p.StateName, KeywordNormalizer.FromStored(p.Keywords), p.Images, StatusOf(p.Status, p.HiddenAt), p.HiddenAt != null,
            p.HiddenAt, p.HiddenReason, p.HiddenByUserId is { } by && parties.TryGetValue(by, out var admin) ? admin.FullName : null,
            AdminDeals.Party(seller, DealMapper.SellerRole),
            await productDeals.CountAsync(cancellationToken),
            await productDeals.CountAsync(d => d.Status == DealStatus.Open, cancellationToken),
            await productDeals.CountAsync(d => d.Status == DealStatus.Finalized, cancellationToken),
            reports, p.CreatedAt, p.UpdatedAt);
    }

    public async Task<ServiceResult<AdminProductDetailDto>> HideAsync(Guid adminId, Guid productId, string reason, CancellationToken cancellationToken)
    {
        var product = await db.Set<Product>().FirstOrDefaultAsync(p => p.Id == productId, cancellationToken);
        if (product is null)
        {
            return ServiceResult<AdminProductDetailDto>.NotFound();
        }

        product.HiddenAt = DateTime.UtcNow;
        product.HiddenReason = reason;
        product.HiddenByUserId = adminId;
        audit.Add(adminId, AdminActions.HideProduct, AdminTargets.Product, productId, reason);
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<AdminProductDetailDto>.Ok((await GetAsync(productId, cancellationToken))!);
    }

    public async Task<ServiceResult<AdminProductDetailDto>> RestoreAsync(Guid adminId, Guid productId, CancellationToken cancellationToken)
    {
        var product = await db.Set<Product>().FirstOrDefaultAsync(p => p.Id == productId, cancellationToken);
        if (product is null)
        {
            return ServiceResult<AdminProductDetailDto>.NotFound();
        }

        if (product.HiddenAt is not null)
        {
            product.HiddenAt = null;
            product.HiddenReason = null;
            product.HiddenByUserId = null;
            audit.Add(adminId, AdminActions.RestoreProduct, AdminTargets.Product, productId);
            await db.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult<AdminProductDetailDto>.Ok((await GetAsync(productId, cancellationToken))!);
    }

    private static string StatusOf(ProductStatus status, DateTime? hiddenAt) => hiddenAt is not null ? AdminProductStatuses.Hidden : status.ToString();
}

// ===================== Controller =====================

[ApiController]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
[Route(ApiRoutes.Prefix + "/admin/products")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminProductsController(AdminProductService products) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage => ("Product not found.", "This product doesn't exist or was deleted.");

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] AdminProductQuery query, CancellationToken cancellationToken) =>
        Ok(await products.ListAsync(query, cancellationToken));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        await products.GetAsync(id, cancellationToken) is { } product ? Ok(product) : ToResponse(ServiceResult<AdminProductDetailDto>.NotFound());

    /// <summary>Hides the product from buyers (search, product page, new quote requests). The seller sees the reason.</summary>
    [HttpPost("{id:guid}/hide")]
    public async Task<IActionResult> Hide(Guid id, ReasonRequest request, CancellationToken cancellationToken) =>
        ToResponse(await products.HideAsync(CurrentUserId, id, request.Reason, cancellationToken));

    [HttpPost("{id:guid}/restore")]
    public async Task<IActionResult> Restore(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await products.RestoreAsync(CurrentUserId, id, cancellationToken));
}
