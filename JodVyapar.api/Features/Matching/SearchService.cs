using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Matching;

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

        var (category, errors) = await ResolveFiltersAsync(search, cancellationToken);
        if (errors.Count > 0)
        {
            return ServiceResult<SearchResultDto>.Invalid(errors);
        }

        var terms = MatchTerms.SearchTerms(search.Q);
        var products = CandidateQueries.ApplyText(candidates.PublicProducts(buyerId), terms);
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

        // Price range overlaps the wanted range (a product without a maximum has a single price).
        if (search.PriceMax is { } priceMax)
        {
            products = products.Where(p => p.PriceMin <= priceMax);
        }

        if (search.PriceMin is { } priceMin)
        {
            products = products.Where(p => (p.PriceMax ?? p.PriceMin) >= priceMin);
        }

        var rows = await candidates.LoadProductsAsync(products, MaxCandidates, cancellationToken);
        var ranked = ranker.Rank(MatchMappers.ToQuery(search, terms, category), rows.Select(MatchMappers.ToCandidate), search.ParsedSort);
        var result = await PageAsync(ranked, rows, search.Page, search.PageSize, cancellationToken);

        await LogSearchAsync(buyerId, search, terms, ranked.Count, cancellationToken);
        await LogShownAsync(buyerId, result.Items.Select(i => i.Match), cancellationToken);
        return ServiceResult<SearchResultDto>.Ok(result);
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

    /// <summary>Checks the search filters against reference data. The category may be a parent or a subcategory.</summary>
    private async Task<((Guid? CategoryId, Guid ParentId)? Category, Dictionary<string, string> Errors)> ResolveFiltersAsync(SearchQuery search, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string>();
        (Guid? CategoryId, Guid ParentId)? category = null;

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

        return (category, errors);
    }

    /// <summary>SearchPerformed, once per search (page 1 only, so "Load more" doesn't count again). No personal text beyond the capped query.</summary>
    private Task LogSearchAsync(Guid buyerId, SearchQuery search, IReadOnlyList<string> terms, int resultCount, CancellationToken cancellationToken)
    {
        if (search.Page != 1)
        {
            return Task.CompletedTask;
        }

        var text = search.Q is { Length: > SearchQuery.MaxQueryLength } q ? q[..SearchQuery.MaxQueryLength] : search.Q;
        return activityLogger.LogAsync(
            ActivityEventTypes.SearchPerformed,
            buyerId,
            ActivityTargetTypes.User,
            buyerId,
            cancellationToken,
            new { text = terms.Count > 0, filters = search.HasFilters, sort = search.ParsedSort.ToString().ToLowerInvariant(), results = resultCount, q = text });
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
