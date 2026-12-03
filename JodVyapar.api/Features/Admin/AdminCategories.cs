using System.Text.RegularExpressions;
using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Admin;

// ===================== DTOs =====================

public sealed class CategoryRequest
{
    public const int NameMaxLength = 100;

    private readonly string _name = "";

    public string Name { get => _name; init => _name = Regex.Replace(value ?? "", @"\s+", " ").Trim(); }

    /// <summary>Null for a top-level category. Only used when creating (a category can't change parent).</summary>
    public Guid? ParentId { get; init; }
}

public sealed class CategoryRequestValidator : AbstractValidator<CategoryRequest>
{
    public CategoryRequestValidator() =>
        RuleFor(r => r.Name)
            .NotEmpty().WithMessage("Please enter a name.")
            .MaximumLength(CategoryRequest.NameMaxLength).WithMessage($"The name must be {CategoryRequest.NameMaxLength} characters or fewer.");
}

/// <summary>Body of POST admin/categories/reorder: every sibling under <see cref="ParentId"/>, in the new order.</summary>
public sealed class ReorderCategoriesRequest
{
    public Guid? ParentId { get; init; }
    public IReadOnlyList<Guid> OrderedIds { get; init; } = [];
}

public sealed class ReorderCategoriesRequestValidator : AbstractValidator<ReorderCategoriesRequest>
{
    public ReorderCategoriesRequestValidator() =>
        RuleFor(r => r.OrderedIds)
            .NotEmpty().WithMessage("Please send the categories in their new order.")
            .Must(ids => ids.Distinct().Count() == ids.Count).WithMessage("Each category can appear only once.");
}

/// <summary>A category with its product counts (not deleted / active and visible). Children are subcategories.</summary>
public sealed record AdminCategoryDto(
    Guid Id,
    Guid? ParentId,
    string Name,
    string Slug,
    int SortOrder,
    bool IsActive,
    int ProductCount,
    int ActiveProductCount,
    IReadOnlyList<AdminCategoryDto> Children);

// ===================== Service =====================

/// <summary>
/// The two-level category tree. There is no delete, only deactivate (reversible): deactivated categories leave
/// the public tree, product forms and search filters, but existing products keep them. Names are unique among
/// siblings; a subcategory's parent must be an existing top-level category. Every change is audit-logged.
/// </summary>
public sealed class AdminCategoryService(AppDbContext db, AdminAuditWriter audit)
{
    public async Task<IReadOnlyList<AdminCategoryDto>> TreeAsync(CancellationToken cancellationToken)
    {
        var categories = await db.Set<Category>().AsNoTracking()
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new
            {
                c.Id,
                c.ParentId,
                c.Name,
                c.Slug,
                c.SortOrder,
                c.IsActive,
                Products = db.Set<Product>().Count(p => p.CategoryId == c.Id),
                Active = db.Set<Product>().Count(p => p.CategoryId == c.Id && p.Status == ProductStatus.Active && p.HiddenAt == null),
            })
            .ToListAsync(cancellationToken);

        var children = categories.Where(c => c.ParentId is not null).ToLookup(c => c.ParentId!.Value);
        return categories
            .Where(c => c.ParentId is null)
            .Select(parent =>
            {
                var subs = children[parent.Id]
                    .Select(c => new AdminCategoryDto(c.Id, c.ParentId, c.Name, c.Slug, c.SortOrder, c.IsActive, c.Products, c.Active, []))
                    .ToList();
                return new AdminCategoryDto(
                    parent.Id, null, parent.Name, parent.Slug, parent.SortOrder, parent.IsActive,
                    subs.Sum(s => s.ProductCount), subs.Sum(s => s.ActiveProductCount), subs);
            })
            .ToList();
    }

    public async Task<ServiceResult<AdminCategoryDto>> CreateAsync(Guid adminId, CategoryRequest request, CancellationToken cancellationToken)
    {
        if (request.ParentId is { } parentId
            && !await db.Set<Category>().AnyAsync(c => c.Id == parentId && c.ParentId == null, cancellationToken))
        {
            return ServiceResult<AdminCategoryDto>.Fail(ServiceProblem.Conflict(
                AdminErrorCodes.CategoryParentInvalid, "Parent not found.", "Please choose an existing top-level category as the parent."));
        }

        if (await NameTakenAsync(request.ParentId, request.Name, null, cancellationToken))
        {
            return NameTaken(request.Name);
        }

        var siblings = db.Set<Category>().Where(c => c.ParentId == request.ParentId);
        var category = new Category
        {
            ParentId = request.ParentId,
            Name = request.Name,
            Slug = await UniqueSlugAsync(request.Name, request.ParentId, cancellationToken),
            SortOrder = (await siblings.MaxAsync(c => (int?)c.SortOrder, cancellationToken) ?? 0) + 1,
            IsActive = true,
        };
        db.Add(category);
        audit.Add(adminId, AdminActions.CreateCategory, AdminTargets.Category, category.Id, request.Name);
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<AdminCategoryDto>.Ok(await DtoAsync(category.Id, cancellationToken));
    }

    public async Task<ServiceResult<AdminCategoryDto>> RenameAsync(Guid adminId, Guid categoryId, CategoryRequest request, CancellationToken cancellationToken)
    {
        var category = await db.Set<Category>().FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken);
        if (category is null)
        {
            return ServiceResult<AdminCategoryDto>.NotFound();
        }

        if (await NameTakenAsync(category.ParentId, request.Name, categoryId, cancellationToken))
        {
            return NameTaken(request.Name);
        }

        if (category.Name != request.Name)
        {
            audit.Add(adminId, AdminActions.UpdateCategory, AdminTargets.Category, categoryId, $"{category.Name} -> {request.Name}");
            category.Name = request.Name;
            await db.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult<AdminCategoryDto>.Ok(await DtoAsync(categoryId, cancellationToken));
    }

    public async Task<ServiceResult<AdminCategoryDto>> SetActiveAsync(Guid adminId, Guid categoryId, bool active, CancellationToken cancellationToken)
    {
        var category = await db.Set<Category>().FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken);
        if (category is null)
        {
            return ServiceResult<AdminCategoryDto>.NotFound();
        }

        if (category.IsActive != active)
        {
            category.IsActive = active;
            audit.Add(adminId, active ? AdminActions.ActivateCategory : AdminActions.DeactivateCategory, AdminTargets.Category, categoryId, category.Name);
            await db.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult<AdminCategoryDto>.Ok(await DtoAsync(categoryId, cancellationToken));
    }

    /// <summary>Sets SortOrder 1, 2, 3, ... in the given order. The ids must be exactly the siblings under ParentId.</summary>
    public async Task<ServiceResult<IReadOnlyList<AdminCategoryDto>>> ReorderAsync(Guid adminId, ReorderCategoriesRequest request, CancellationToken cancellationToken)
    {
        var siblings = await db.Set<Category>().Where(c => c.ParentId == request.ParentId).ToListAsync(cancellationToken);
        if (siblings.Count != request.OrderedIds.Count || siblings.Any(s => !request.OrderedIds.Contains(s.Id)))
        {
            return ServiceResult<IReadOnlyList<AdminCategoryDto>>.Invalid("orderedIds", "Please send every category under this parent exactly once.");
        }

        var byId = siblings.ToDictionary(s => s.Id);
        for (var i = 0; i < request.OrderedIds.Count; i++)
        {
            byId[request.OrderedIds[i]].SortOrder = i + 1;
        }

        audit.Add(adminId, AdminActions.ReorderCategories, AdminTargets.Category, request.ParentId,
            string.Join(", ", request.OrderedIds.Select(id => byId[id].Name)));
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<IReadOnlyList<AdminCategoryDto>>.Ok(await TreeAsync(cancellationToken));
    }

    private Task<bool> NameTakenAsync(Guid? parentId, string name, Guid? exceptId, CancellationToken cancellationToken) =>
        db.Set<Category>().AnyAsync(c => c.ParentId == parentId && c.Name == name && c.Id != exceptId, cancellationToken);

    private static ServiceResult<AdminCategoryDto> NameTaken(string name) =>
        ServiceResult<AdminCategoryDto>.Fail(ServiceProblem.Conflict(
            AdminErrorCodes.CategoryNameTaken, "Name already used.", $"There is already a category called \"{name}\" here."));

    private async Task<AdminCategoryDto> DtoAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        var tree = await TreeAsync(cancellationToken);
        return tree.Concat(tree.SelectMany(t => t.Children)).First(c => c.Id == categoryId);
    }

    /// <summary>"Yarn &amp; Fibre" under "textiles" becomes "yarn-fibre", or "textiles-yarn-fibre", or "-2", "-3" when taken.</summary>
    private async Task<string> UniqueSlugAsync(string name, Guid? parentId, CancellationToken cancellationToken)
    {
        var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0)
        {
            slug = "category";
        }

        var candidates = new List<string> { slug };
        if (parentId is { } parent && await db.Set<Category>().Where(c => c.Id == parent).Select(c => c.Slug).FirstOrDefaultAsync(cancellationToken) is { } parentSlug)
        {
            candidates.Add($"{parentSlug}-{slug}");
        }

        foreach (var candidate in candidates)
        {
            if (!await db.Set<Category>().AnyAsync(c => c.Slug == candidate, cancellationToken))
            {
                return candidate[..Math.Min(candidate.Length, 120)];
            }
        }

        for (var n = 2; ; n++)
        {
            var numbered = $"{slug}-{n}";
            if (!await db.Set<Category>().AnyAsync(c => c.Slug == numbered, cancellationToken))
            {
                return numbered[..Math.Min(numbered.Length, 120)];
            }
        }
    }
}

// ===================== Controller =====================

[ApiController]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
[Route(ApiRoutes.Prefix + "/admin/categories")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminCategoriesController(AdminCategoryService categories) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage => ("Category not found.", "This category doesn't exist.");

    /// <summary>The whole tree, including inactive categories, with product counts.</summary>
    [HttpGet]
    public async Task<IActionResult> Tree(CancellationToken cancellationToken) => Ok(await categories.TreeAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> Create(CategoryRequest request, CancellationToken cancellationToken) =>
        ToResponse(await categories.CreateAsync(CurrentUserId, request, cancellationToken), dto => StatusCode(StatusCodes.Status201Created, dto));

    /// <summary>Renames the category (its parent never changes).</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Rename(Guid id, CategoryRequest request, CancellationToken cancellationToken) =>
        ToResponse(await categories.RenameAsync(CurrentUserId, id, request, cancellationToken));

    [HttpPost("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await categories.SetActiveAsync(CurrentUserId, id, true, cancellationToken));

    /// <summary>Hides the category from forms, the public tree and search filters. Existing products keep it.</summary>
    [HttpPost("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await categories.SetActiveAsync(CurrentUserId, id, false, cancellationToken));

    [HttpPost("reorder")]
    public async Task<IActionResult> Reorder(ReorderCategoriesRequest request, CancellationToken cancellationToken) =>
        ToResponse(await categories.ReorderAsync(CurrentUserId, request, cancellationToken));
}
