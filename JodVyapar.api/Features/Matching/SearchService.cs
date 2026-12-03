using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Matching;

/// <summary>A ranked search before paging: the ranked matches, their rows and how many products the price unit hid.</summary>
public sealed record SearchRun(IReadOnlyList<RankedMatch> Ranked, IReadOnlyList<ProductRow> Rows, int HiddenByUnit);

/// <summary>
/// Buyer product search. Flow: hard filters and narrowing in SQL (CandidateQueries), newest
/// Matching:MaxCandidates loaded, scored in memory (MatchRanker), then paged.
/// </summary>
public sealed class SearchService(
    AppDbContext db,
    CandidateQueries candidates,
    MatchRanker ranker,
    IOptions<MatchingOptions> options,
    IActivityLogger activityLogger)
{
    private int MaxCandidates => options.Value.MaxCandidates;

    /// <summary>GET /search/products. An empty search (no text, no filters) returns no results.</summary>
    public async Task<ServiceResult<SearchResultDto>> SearchProductsAsync(Guid buyerId, SearchQuery search, CancellationToken cancellationToken)
    {
        if (search.IsEmpty)
        {
            return ServiceResult<SearchResultDto>.Ok(new SearchResultDto([], search.Page, search.PageSize, 0));
        }

        var run = await RunAsync(buyerId, search, cancellationToken);
        if (run.Errors is { } errors)
        {
            return ServiceResult<SearchResultDto>.Invalid(errors);
        }

        var (ranked, rows, hiddenByUnit) = run.Value!;
        var result = await PageAsync(ranked, rows, search.Page, search.PageSize, cancellationToken) with { HiddenByUnitCount = hiddenByUnit };

        await LogSearchAsync(buyerId, search, ranked.Count, cancellationToken);
        await LogShownAsync(buyerId, result.Items.Select(i => i.Match), cancellationToken);
        return ServiceResult<SearchResultDto>.Ok(result);
    }

    /// <summary>
    /// The shared core of the buyer search and the public browse: validates the filters against reference data,
    /// applies the hard filters in SQL (leaving out <paramref name="viewerId"/>'s own products when given), loads the
    /// newest Matching:MaxCandidates and ranks them. Nothing is logged here.
    /// </summary>
    public async Task<ServiceResult<SearchRun>> RunAsync(Guid? viewerId, SearchQuery search, CancellationToken cancellationToken)
    {
        var (category, priceUnit, errors) = await ResolveFiltersAsync(search, cancellationToken);
        if (errors.Count > 0)
        {
            return ServiceResult<SearchRun>.Invalid(errors);
        }

        var terms = MatchTerms.SearchTerms(search.Q);
        var products = CandidateQueries.ApplyText(candidates.PublicProducts(viewerId), terms);
        if (category is { CategoryId: { } subcategory })
        {
            products = products.Where(p => p.CategoryId == subcategory);
        }
        else if (category is { ParentId: var parent })
        {
            products = products.Where(p => p.Category.ParentId == parent);
        }

        if (search.StateId is { } stateId)
        {
            products = products.Where(p => p.StateId == stateId);
        }

        if (search.CityId is { } cityId)
        {
            products = products.Where(p => p.CityId == cityId);
        }

        var hiddenByUnit = 0;
        if (priceUnit is { } unit)
        {
            // Only products whose unit converts to the chosen one. The rest are counted so the page can say so.
            var compatible = CompatibleWith(products, unit);
            hiddenByUnit = await products.CountAsync(cancellationToken) - await compatible.CountAsync(cancellationToken);
            products = ApplyPriceFilter(compatible, search, unit.Factor);
        }
        else
        {
            products = ApplyPriceFilter(products, search, null);
        }

        var rows = await candidates.LoadProductsAsync(products, MaxCandidates, cancellationToken);
        var ranked = ranker.Rank(MatchMappers.ToQuery(search, terms, category, priceUnit), rows.Select(MatchMappers.ToCandidate), search.ParsedSort);
        return ServiceResult<SearchRun>.Ok(new SearchRun(ranked, rows, hiddenByUnit));
    }

    private async Task<SearchResultDto> PageAsync(IReadOnlyList<RankedMatch> ranked, IReadOnlyList<ProductRow> rows, int page, int pageSize, CancellationToken cancellationToken)
    {
        var byId = rows.ToDictionary(r => r.Id);
        var slice = ranked.Skip((page - 1) * pageSize).Take(pageSize).Select(m => (Match: m, Row: byId[m.Candidate.ProductId])).ToList();
        var sellers = await candidates.LoadSellersAsync(slice.Select(s => s.Row.SellerUserId), cancellationToken);

        var items = slice
            .Where(s => sellers.ContainsKey(s.Row.SellerUserId))
            .Select(s => MatchMappers.ToCard(s.Row, sellers[s.Row.SellerUserId], s.Match.Result))
            .ToList();
        return new SearchResultDto(items, page, pageSize, ranked.Count);
    }

    private static IQueryable<Product> CompatibleWith(IQueryable<Product> products, UnitScale unit) =>
        unit.Group is { } group
            ? products.Where(p => p.UnitId == unit.UnitId || p.Unit.UnitGroup == group)
            : products.Where(p => p.UnitId == unit.UnitId);

    /// <summary>
    /// Price range overlaps the wanted range (a product without a maximum has a single price). With a price unit,
    /// both sides are compared per base unit by cross-multiplying (product price × filter factor against filter
    /// bound × product factor), so nothing is divided. The filter factor goes into the SQL as a literal
    /// (EF.Constant): as a parameter EF would type it like the price column, decimal(12,2), and round 0.09290304
    /// (square foot) to 0.09.
    /// </summary>
    private static IQueryable<Product> ApplyPriceFilter(IQueryable<Product> products, SearchQuery search, decimal? filterFactor)
    {
        if (filterFactor is not { } factor)
        {
            if (search.PriceMax is { } max)
            {
                products = products.Where(p => p.PriceMin <= max);
            }

            if (search.PriceMin is { } min)
            {
                products = products.Where(p => (p.PriceMax ?? p.PriceMin) >= min);
            }

            return products;
        }

        if (search.PriceMax is { } priceMax)
        {
            products = products.Where(p => p.PriceMin * EF.Constant(factor) <= priceMax * p.Unit.ToBaseFactor);
        }

        if (search.PriceMin is { } priceMin)
        {
            products = products.Where(p => (p.PriceMax ?? p.PriceMin) * EF.Constant(factor) >= priceMin * p.Unit.ToBaseFactor);
        }

        return products;
    }

    /// <summary>Checks the search filters against reference data. The category may be a parent or a subcategory.</summary>
    private async Task<((Guid? CategoryId, Guid ParentId)? Category, UnitScale? PriceUnit, Dictionary<string, string> Errors)> ResolveFiltersAsync(SearchQuery search, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string>();
        (Guid? CategoryId, Guid ParentId)? category = null;
        UnitScale? priceUnit = null;

        if (search.PriceUnitId is { } unitId)
        {
            var unit = await db.Set<Unit>().AsNoTracking()
                .Where(u => u.Id == unitId && u.IsActive)
                .Select(u => new { u.Id, u.UnitGroup, u.ToBaseFactor })
                .FirstOrDefaultAsync(cancellationToken);
            if (unit is null)
            {
                errors["priceUnitId"] = "Please choose a unit.";
            }
            else
            {
                priceUnit = new UnitScale(unit.Id, unit.UnitGroup, unit.ToBaseFactor);
            }
        }

        if (search.CategoryId is { } categoryId)
        {
            var found = await db.Set<Category>().AsNoTracking()
                .Where(c => c.Id == categoryId && c.IsActive && (c.ParentId == null || c.Parent!.IsActive))
                .Select(c => new { c.Id, c.ParentId })
                .FirstOrDefaultAsync(cancellationToken);

            if (found is null)
            {
                errors["categoryId"] = "Please choose a category.";
            }
            else
            {
                category = found.ParentId is { } parentId ? (found.Id, parentId) : (null, found.Id);
            }
        }

        if (search.StateId is { } stateId && !await db.Set<State>().AnyAsync(s => s.Id == stateId, cancellationToken))
        {
            errors["stateId"] = "Please choose a state.";
        }
        else if (search.CityId is { } cityId && !await db.Set<City>().AnyAsync(c => c.Id == cityId && c.StateId == search.StateId, cancellationToken))
        {
            errors["cityId"] = "Please choose a city in the selected state.";
        }

        return (category, priceUnit, errors);
    }

    /// <summary>
    /// SearchPerformed, once per search (page 1 only, so "Load more" doesn't count again). No personal text beyond the
    /// capped query. <paramref name="actorUserId"/> is null for a visitor's browse search (target "Search", empty id).
    /// </summary>
    public Task LogSearchAsync(Guid? actorUserId, SearchQuery search, int resultCount, CancellationToken cancellationToken)
    {
        if (search.Page != 1)
        {
            return Task.CompletedTask;
        }

        var text = search.Q is { Length: > SearchQuery.MaxQueryLength } q ? q[..SearchQuery.MaxQueryLength] : search.Q;
        return activityLogger.LogAsync(
            ActivityEventTypes.SearchPerformed,
            actorUserId,
            actorUserId is null ? ActivityTargetTypes.Search : ActivityTargetTypes.User,
            actorUserId ?? Guid.Empty,
            cancellationToken,
            new
            {
                text = MatchTerms.SearchTerms(search.Q).Count > 0,
                filters = search.HasFilters,
                sort = search.ParsedSort.ToString().ToLowerInvariant(),
                results = resultCount,
                categoryId = search.CategoryId,
                q = text,
            });
    }

    /// <summary>MatchesShown, once per results page that shows at least one match.</summary>
    private Task LogShownAsync(Guid buyerId, IEnumerable<MatchInfoDto> matches, CancellationToken cancellationToken)
    {
        var scores = matches.Select(m => m.Score).ToList();
        return scores.Count == 0
            ? Task.CompletedTask
            : activityLogger.LogAsync(
                ActivityEventTypes.MatchesShown,
                buyerId,
                ActivityTargetTypes.User,
                buyerId,
                cancellationToken,
                new { count = scores.Count, topScore = scores.Max() });
    }
}
