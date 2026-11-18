using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Requirements;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Matching;

/// <summary>A product as loaded for scoring and for its result card.</summary>
public sealed record ProductRow(
    Guid Id,
    Guid SellerUserId,
    string Title,
    string? Description,
    Guid CategoryId,
    Guid ParentCategoryId,
    string ParentCategoryName,
    string CategoryName,
    decimal PriceMin,
    decimal? PriceMax,
    Guid UnitId,
    string UnitSymbol,
    decimal MinOrderQty,
    Guid StateId,
    string StateName,
    Guid CityId,
    string CityName,
    string? Keywords,
    Guid? FirstImageId,
    DateTime CreatedAt);

/// <summary>A requirement as loaded for scoring and for its result card.</summary>
public sealed record RequirementRow(
    Guid Id,
    Guid BuyerUserId,
    string Title,
    string? Description,
    Guid CategoryId,
    Guid ParentCategoryId,
    string ParentCategoryName,
    string CategoryName,
    decimal? BudgetMin,
    decimal? BudgetMax,
    decimal Quantity,
    Guid UnitId,
    string UnitSymbol,
    Guid StateId,
    string StateName,
    Guid CityId,
    string CityName,
    string? Keywords,
    DateOnly? NeededBy,
    DateTime CreatedAt);

/// <summary>
/// Candidate selection in SQL. Every query starts from the hard filters (Active, unexpired, not the
/// viewer's own, owner verified and not disabled); callers then narrow by category, text, location or
/// price, and <see cref="LoadProductsAsync"/> / <see cref="LoadRequirementsAsync"/> take the newest
/// Matching:MaxCandidates for scoring in memory.
/// </summary>
public sealed class CandidateQueries(AppDbContext db)
{
    /// <summary>Users whose listings and profile may be shown: not disabled (soft-deleted), email verified, company profile filled in.</summary>
    public IQueryable<ApplicationUser> VisibleOwners =>
        db.Users.Where(u => !u.IsDeleted && u.EmailConfirmed && u.CompanyProfile != null);

    /// <summary>Products anyone may see. Pass the viewer to also leave out their own.</summary>
    public IQueryable<Product> PublicProducts(Guid? excludeOwnerId = null)
    {
        var owners = VisibleOwners;
        var products = db.Set<Product>().AsNoTracking()
            .Where(p => p.Status == ProductStatus.Active && owners.Any(u => u.Id == p.SellerUserId));
        return excludeOwnerId is { } viewer ? products.Where(p => p.SellerUserId != viewer) : products;
    }

    /// <summary>Requirements anyone may see (Active and not past ExpiresAt, even before the hourly job runs).</summary>
    public IQueryable<Requirement> PublicRequirements(Guid? excludeOwnerId = null)
    {
        var owners = VisibleOwners;
        var now = DateTime.UtcNow;
        var requirements = db.Set<Requirement>().AsNoTracking()
            .Where(r => r.Status == RequirementStatus.Active && r.ExpiresAt > now && owners.Any(u => u.Id == r.BuyerUserId));
        return excludeOwnerId is { } viewer ? requirements.Where(r => r.BuyerUserId != viewer) : requirements;
    }

    /// <summary>
    /// Every term must appear in the title, description or keywords (LIKE '%term%'). This is the one
    /// place to switch to a SQL Server full-text index (CONTAINS) when LIKE gets too slow.
    /// </summary>
    public static IQueryable<Product> ApplyText(IQueryable<Product> products, IReadOnlyList<string> terms) =>
        terms.Aggregate(products, (query, term) => query.Where(p =>
            p.Title.Contains(term) || (p.Description != null && p.Description.Contains(term)) || (p.Keywords != null && p.Keywords.Contains(term))));

    /// <inheritdoc cref="ApplyText(IQueryable{Product}, IReadOnlyList{string})"/>
    public static IQueryable<Requirement> ApplyText(IQueryable<Requirement> requirements, IReadOnlyList<string> terms) =>
        terms.Aggregate(requirements, (query, term) => query.Where(r =>
            r.Title.Contains(term) || (r.Description != null && r.Description.Contains(term)) || (r.Keywords != null && r.Keywords.Contains(term))));

    public Task<List<ProductRow>> LoadProductsAsync(IQueryable<Product> products, int max, CancellationToken cancellationToken) =>
        products
            .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .Take(max)
            .Select(p => new ProductRow(
                p.Id,
                p.SellerUserId,
                p.Title,
                p.Description,
                p.CategoryId,
                p.Category.ParentId!.Value,
                p.Category.Parent!.Name,
                p.Category.Name,
                p.PriceMin,
                p.PriceMax,
                p.UnitId,
                p.Unit.Symbol,
                p.MinOrderQty,
                p.StateId,
                p.State.Name,
                p.CityId,
                p.City.Name,
                p.Keywords,
                p.Images.OrderBy(i => i.SortOrder).Select(i => (Guid?)i.Id).FirstOrDefault(),
                p.CreatedAt))
            .ToListAsync(cancellationToken);

    public Task<List<RequirementRow>> LoadRequirementsAsync(IQueryable<Requirement> requirements, int max, CancellationToken cancellationToken) =>
        requirements
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Take(max)
            .Select(r => new RequirementRow(
                r.Id,
                r.BuyerUserId,
                r.Title,
                r.Description,
                r.CategoryId,
                r.Category.ParentId!.Value,
                r.Category.Parent!.Name,
                r.Category.Name,
                r.BudgetMin,
                r.BudgetMax,
                r.Quantity,
                r.UnitId,
                r.Unit.Symbol,
                r.StateId,
                r.State.Name,
                r.CityId,
                r.City.Name,
                r.Keywords,
                r.NeededBy,
                r.CreatedAt))
            .ToListAsync(cancellationToken);

    /// <summary>Public owner summaries for the given users (only visible ones are returned).</summary>
    public async Task<Dictionary<Guid, OwnerSummaryDto>> LoadOwnersAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var owners = await VisibleOwners.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new OwnerSummaryDto(
                u.Id,
                u.FullName,
                u.CompanyProfile!.CompanyName,
                u.CompanyProfile.City.Name,
                u.CompanyProfile.State.Name,
                true,
                u.CompanyProfile.IsGstinVerified))
            .ToListAsync(cancellationToken);

        return owners.ToDictionary(o => o.UserId);
    }
}
