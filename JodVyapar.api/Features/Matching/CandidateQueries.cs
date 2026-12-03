using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Identity;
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
    string UnitSymbol,
    Guid UnitId,
    string? UnitGroup,
    decimal UnitFactor,
    decimal MinOrderQty,
    Guid StateId,
    string StateName,
    Guid CityId,
    string CityName,
    string? Keywords,
    Guid? FirstImageId,
    DateTime CreatedAt);

/// <summary>
/// Candidate selection in SQL. Every query starts from the hard filters (Active, not the viewer's own,
/// seller verified and not disabled); callers then narrow by category, text, location or price, and
/// <see cref="LoadProductsAsync"/> takes the newest Matching:MaxCandidates for scoring in memory.
/// </summary>
public sealed class CandidateQueries(AppDbContext db)
{
    /// <summary>Sellers whose products may be shown: not deleted or suspended, email verified, company profile filled in.</summary>
    public IQueryable<ApplicationUser> VisibleSellers =>
        db.Users.Where(u => !u.IsDeleted && !u.IsSuspended && u.EmailConfirmed && u.CompanyProfile != null);

    /// <summary>Products anyone may see (Active, not hidden by an admin, visible seller). Pass the viewer to also leave out their own.</summary>
    public IQueryable<Product> PublicProducts(Guid? excludeOwnerId = null)
    {
        var sellers = VisibleSellers;
        var products = db.Set<Product>().AsNoTracking()
            .Where(p => p.Status == ProductStatus.Active && p.HiddenAt == null && sellers.Any(u => u.Id == p.SellerUserId));
        return excludeOwnerId is { } viewer ? products.Where(p => p.SellerUserId != viewer) : products;
    }

    /// <summary>
    /// Every term must appear in the title, description or keywords (LIKE '%term%'). This is the one
    /// place to switch to a SQL Server full-text index (CONTAINS) when LIKE gets too slow.
    /// </summary>
    public static IQueryable<Product> ApplyText(IQueryable<Product> products, IReadOnlyList<string> terms) =>
        terms.Aggregate(products, (query, term) => query.Where(p =>
            p.Title.Contains(term) || (p.Description != null && p.Description.Contains(term)) || (p.Keywords != null && p.Keywords.Contains(term))));

    /// <summary>Newest first; <paramref name="skip"/> pages through them (the public browse without a search).</summary>
    public Task<List<ProductRow>> LoadProductsAsync(IQueryable<Product> products, int max, CancellationToken cancellationToken, int skip = 0) =>
        products
            .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .Skip(skip)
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
                p.Unit.Symbol,
                p.UnitId,
                p.Unit.UnitGroup,
                p.Unit.ToBaseFactor,
                p.MinOrderQty,
                p.StateId,
                p.State.Name,
                p.CityId,
                p.City.Name,
                p.Keywords,
                p.Images.OrderBy(i => i.SortOrder).Select(i => (Guid?)i.Id).FirstOrDefault(),
                p.CreatedAt))
            .ToListAsync(cancellationToken);

    /// <summary>Anonymous seller summaries keyed by seller id (only visible sellers are returned). The id never leaves the API.</summary>
    public async Task<Dictionary<Guid, SellerSummaryDto>> LoadSellersAsync(IEnumerable<Guid> sellerIds, CancellationToken cancellationToken)
    {
        var ids = sellerIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var sellers = await VisibleSellers.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                Summary = new SellerSummaryDto(
                    u.CompanyProfile!.City.Name,
                    u.CompanyProfile.State.Name,
                    true,
                    u.CompanyProfile.IsGstinVerified,
                    u.CreatedAt,
                    u.CompanyProfile.Gstin != null,
                    u.CompanyProfile.DocumentVerificationStatus == DocumentVerificationStatus.Approved),
            })
            .ToListAsync(cancellationToken);

        return sellers.ToDictionary(s => s.Id, s => s.Summary);
    }
}
