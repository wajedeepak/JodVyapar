using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Reference;

/// <summary>Reference-data checks for product listings that need the database.</summary>
public sealed class ListingReferenceChecker(AppDbContext db)
{
    /// <summary>
    /// Field errors (empty when all is well): active subcategory, city in state, active unit.
    /// <paramref name="currentCategoryId"/> is the product's saved category: an edit may keep it even after an
    /// admin deactivated it (existing products keep their category).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> CheckAsync(
        Guid categoryId, Guid unitId, Guid stateId, Guid cityId, CancellationToken cancellationToken, Guid? currentCategoryId = null)
    {
        var errors = new Dictionary<string, string>();

        var keepsSaved = categoryId == currentCategoryId;
        var isActiveSubcategory = await db.Set<Category>()
            .AnyAsync(c => c.Id == categoryId && c.ParentId != null && (keepsSaved || (c.IsActive && c.Parent!.IsActive)), cancellationToken);
        if (!isActiveSubcategory)
        {
            errors["categoryId"] = "Please choose a subcategory.";
        }

        if (!await db.Set<Unit>().AnyAsync(u => u.Id == unitId && u.IsActive, cancellationToken))
        {
            errors["unitId"] = "Please choose a unit.";
        }

        if (!await db.Set<City>().AnyAsync(c => c.Id == cityId && c.StateId == stateId, cancellationToken))
        {
            errors["cityId"] = "Please choose a city in the selected state.";
        }

        return errors;
    }

    /// <summary>The state and city on the user's company profile, or null if they have none.</summary>
    public async Task<(Guid StateId, Guid CityId)?> GetProfileLocationAsync(Guid userId, CancellationToken cancellationToken)
    {
        var location = await db.Set<CompanyProfile>()
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => new { p.StateId, p.CityId })
            .FirstOrDefaultAsync(cancellationToken);

        return location is null ? null : (location.StateId, location.CityId);
    }
}
