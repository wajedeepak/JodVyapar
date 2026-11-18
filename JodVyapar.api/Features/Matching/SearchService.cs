using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Features.Requirements;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Matching;

/// <summary>
/// Search and matches in both directions. Flow: hard filters and narrowing in SQL (CandidateQueries),
/// newest Matching:MaxCandidates loaded, scored in memory (MatchRanker), then paged.
/// </summary>
public sealed class SearchService(
    AppDbContext db,
    CandidateQueries candidates,
    MatchRanker ranker,
    IOptions<MatchingOptions> options,
    IActivityLogger activityLogger)
{
    /// <summary>"Matches for you" uses at most this many of the user's newest Active listings.</summary>
    public const int MaxOwnListings = 20;

    public const int TopMatchCount = 5;

    private const string ProductsKind = "products";
    private const string RequirementsKind = "requirements";

    private int MaxCandidates => options.Value.MaxCandidates;

    // ===================== Buyer: products =====================

    /// <summary>GET /search/products. With no text and no filters: matches for the buyer's own requirements.</summary>
    public async Task<ServiceResult<SearchResultDto<ProductCardDto>>> SearchProductsAsync(Guid buyerId, SearchQuery search, CancellationToken cancellationToken)
    {
        var terms = MatchTerms.SearchTerms(search.Q);
        if (terms.Count == 0 && !search.HasFilters)
        {
            var forYou = await ProductsForYourRequirementsAsync(buyerId, search.Page, search.PageSize, search.ParsedSort, cancellationToken);
            await LogShownAsync(buyerId, ActivityTargetTypes.User, buyerId, ProductsKind, forYou.Source, forYou.Items.Select(i => i.Match), cancellationToken);
            return ServiceResult<SearchResultDto<ProductCardDto>>.Ok(forYou);
        }

        var (category, errors) = await ResolveFiltersAsync(search, cancellationToken);
        if (errors.Count > 0)
        {
            return ServiceResult<SearchResultDto<ProductCardDto>>.Invalid(errors);
        }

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
        var query = MatchMappers.ToQuery(search, MatchSide.Buyer, terms, category);
        var ranked = ranker.Rank(query, rows.Select(MatchMappers.ToCandidate), search.ParsedSort);
        var result = await ProductPageAsync(ranked, rows, search.Page, search.PageSize, _ => null, ResultSources.Search, hasOwnListings: true, forListing: null, cancellationToken);

        await LogSearchAsync(buyerId, ProductsKind, search, terms, ranked.Count, cancellationToken);
        await LogShownAsync(buyerId, ActivityTargetTypes.User, buyerId, ProductsKind, result.Source, result.Items.Select(i => i.Match), cancellationToken);
        return ServiceResult<SearchResultDto<ProductCardDto>>.Ok(result);
    }

    /// <summary>GET /requirements/{id}/matches: products for one of the buyer's own requirements.</summary>
    public async Task<ServiceResult<SearchResultDto<ProductCardDto>>> MatchesForRequirementAsync(Guid buyerId, Guid requirementId, PageQuery paging, CancellationToken cancellationToken)
    {
        var own = (await candidates.LoadRequirementsAsync(
            db.Set<Requirement>().AsNoTracking().Where(r => r.Id == requirementId && r.BuyerUserId == buyerId), 1, cancellationToken)).FirstOrDefault();
        if (own is null)
        {
            return ServiceResult<SearchResultDto<ProductCardDto>>.NotFound();
        }

        var rows = await candidates.LoadProductsAsync(
            candidates.PublicProducts(buyerId).Where(p => p.Category.ParentId == own.ParentCategoryId), MaxCandidates, cancellationToken);
        var ranked = ranker.Rank(MatchMappers.ToQuery(own), rows.Select(MatchMappers.ToCandidate), MatchSort.Best);
        var result = await ProductPageAsync(ranked, rows, paging.Page, paging.PageSize, _ => null, ResultSources.Listing, hasOwnListings: true, new ListingRefDto(own.Id, own.Title), cancellationToken);

        await LogShownAsync(buyerId, ActivityTargetTypes.Requirement, own.Id, ProductsKind, result.Source, result.Items.Select(i => i.Match), cancellationToken);
        return ServiceResult<SearchResultDto<ProductCardDto>>.Ok(result);
    }

    private async Task<SearchResultDto<ProductCardDto>> ProductsForYourRequirementsAsync(Guid buyerId, int page, int pageSize, MatchSort sort, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var mine = await candidates.LoadRequirementsAsync(
            db.Set<Requirement>().AsNoTracking().Where(r => r.BuyerUserId == buyerId && r.Status == RequirementStatus.Active && r.ExpiresAt > now),
            MaxOwnListings,
            cancellationToken);
        if (mine.Count == 0)
        {
            return new SearchResultDto<ProductCardDto>([], page, pageSize, 0, ResultSources.YourListings, HasOwnListings: false, For: null);
        }

        var parents = mine.Select(r => r.ParentCategoryId).Distinct().ToList();
        var rows = await candidates.LoadProductsAsync(
            candidates.PublicProducts(buyerId).Where(p => parents.Contains(p.Category.ParentId!.Value)), MaxCandidates, cancellationToken);
        var ranked = ranker.RankAcross(mine.Select(MatchMappers.ToQuery).ToList(), rows.Select(MatchMappers.ToCandidate), sort);

        return await ProductPageAsync(
            ranked, rows, page, pageSize, m => new ListingRefDto(mine[m.QueryIndex].Id, mine[m.QueryIndex].Title), ResultSources.YourListings, hasOwnListings: true, forListing: null, cancellationToken);
    }

    private async Task<SearchResultDto<ProductCardDto>> ProductPageAsync(
        IReadOnlyList<RankedMatch> ranked,
        IReadOnlyList<ProductRow> rows,
        int page,
        int pageSize,
        Func<RankedMatch, ListingRefDto?> matchedFor,
        string source,
        bool hasOwnListings,
        ListingRefDto? forListing,
        CancellationToken cancellationToken)
    {
        var byId = rows.ToDictionary(r => r.Id);
        var slice = ranked.Skip((page - 1) * pageSize).Take(pageSize).Select(m => (Match: m, Row: byId[m.Candidate.ListingId])).ToList();
        var owners = await candidates.LoadOwnersAsync(slice.Select(s => s.Row.SellerUserId), cancellationToken);

        var items = slice
            .Where(s => owners.ContainsKey(s.Row.SellerUserId))
            .Select(s => MatchMappers.ToCard(s.Row, owners[s.Row.SellerUserId], s.Match.Result, matchedFor(s.Match)))
            .ToList();
        return new SearchResultDto<ProductCardDto>(items, page, pageSize, ranked.Count, source, hasOwnListings, forListing);
    }

    // ===================== Seller: requirements =====================

    /// <summary>GET /search/requirements. With no text and no filters: matches for the seller's own products.</summary>
    public async Task<ServiceResult<SearchResultDto<RequirementCardDto>>> SearchRequirementsAsync(Guid sellerId, SearchQuery search, CancellationToken cancellationToken)
    {
        var terms = MatchTerms.SearchTerms(search.Q);
        if (terms.Count == 0 && !search.HasFilters)
        {
            var forYou = await RequirementsForYourProductsAsync(sellerId, search.Page, search.PageSize, search.ParsedSort, cancellationToken);
            await LogShownAsync(sellerId, ActivityTargetTypes.User, sellerId, RequirementsKind, forYou.Source, forYou.Items.Select(i => i.Match), cancellationToken);
            return ServiceResult<SearchResultDto<RequirementCardDto>>.Ok(forYou);
        }

        var (category, errors) = await ResolveFiltersAsync(search, cancellationToken);
        if (errors.Count > 0)
        {
            return ServiceResult<SearchResultDto<RequirementCardDto>>.Invalid(errors);
        }

        var requirements = CandidateQueries.ApplyText(candidates.PublicRequirements(sellerId), terms);
        if (category is { CategoryId: { } subcategory })
        {
            requirements = requirements.Where(r => r.CategoryId == subcategory);
        }
        else if (category is { ParentId: var parent })
        {
            requirements = requirements.Where(r => r.Category.ParentId == parent);
        }

        if (search.StateId is { } stateId)
        {
            requirements = requirements.Where(r => r.StateId == stateId);
        }

        if (search.CityId is { } cityId)
        {
            requirements = requirements.Where(r => r.CityId == cityId);
        }

        // Budget overlaps the range of interest. Requirements without any budget are left out by a price filter.
        if (search.PriceMin is not null || search.PriceMax is not null)
        {
            requirements = requirements.Where(r => r.BudgetMin != null || r.BudgetMax != null);
        }

        if (search.PriceMax is { } priceMax)
        {
            requirements = requirements.Where(r => (r.BudgetMin ?? 0) <= priceMax);
        }

        if (search.PriceMin is { } priceMin)
        {
            requirements = requirements.Where(r => r.BudgetMax == null || r.BudgetMax >= priceMin);
        }

        var rows = await candidates.LoadRequirementsAsync(requirements, MaxCandidates, cancellationToken);
        var query = MatchMappers.ToQuery(search, MatchSide.Seller, terms, category);
        var ranked = ranker.Rank(query, rows.Select(MatchMappers.ToCandidate), search.ParsedSort);
        var result = await RequirementPageAsync(ranked, rows, search.Page, search.PageSize, _ => null, ResultSources.Search, hasOwnListings: true, forListing: null, cancellationToken);

        await LogSearchAsync(sellerId, RequirementsKind, search, terms, ranked.Count, cancellationToken);
        await LogShownAsync(sellerId, ActivityTargetTypes.User, sellerId, RequirementsKind, result.Source, result.Items.Select(i => i.Match), cancellationToken);
        return ServiceResult<SearchResultDto<RequirementCardDto>>.Ok(result);
    }

    /// <summary>GET /products/{id}/matches: requirements for one of the seller's own products.</summary>
    public async Task<ServiceResult<SearchResultDto<RequirementCardDto>>> MatchesForProductAsync(Guid sellerId, Guid productId, PageQuery paging, CancellationToken cancellationToken)
    {
        var own = (await candidates.LoadProductsAsync(
            db.Set<Product>().AsNoTracking().Where(p => p.Id == productId && p.SellerUserId == sellerId), 1, cancellationToken)).FirstOrDefault();
        if (own is null)
        {
            return ServiceResult<SearchResultDto<RequirementCardDto>>.NotFound();
        }

        var rows = await candidates.LoadRequirementsAsync(
            candidates.PublicRequirements(sellerId).Where(r => r.Category.ParentId == own.ParentCategoryId), MaxCandidates, cancellationToken);
        var ranked = ranker.Rank(MatchMappers.ToQuery(own), rows.Select(MatchMappers.ToCandidate), MatchSort.Best);
        var result = await RequirementPageAsync(ranked, rows, paging.Page, paging.PageSize, _ => null, ResultSources.Listing, hasOwnListings: true, new ListingRefDto(own.Id, own.Title), cancellationToken);

        await LogShownAsync(sellerId, ActivityTargetTypes.Product, own.Id, RequirementsKind, result.Source, result.Items.Select(i => i.Match), cancellationToken);
        return ServiceResult<SearchResultDto<RequirementCardDto>>.Ok(result);
    }

    private async Task<SearchResultDto<RequirementCardDto>> RequirementsForYourProductsAsync(Guid sellerId, int page, int pageSize, MatchSort sort, CancellationToken cancellationToken)
    {
        var mine = await candidates.LoadProductsAsync(
            db.Set<Product>().AsNoTracking().Where(p => p.SellerUserId == sellerId && p.Status == ProductStatus.Active),
            MaxOwnListings,
            cancellationToken);
        if (mine.Count == 0)
        {
            return new SearchResultDto<RequirementCardDto>([], page, pageSize, 0, ResultSources.YourListings, HasOwnListings: false, For: null);
        }

        var parents = mine.Select(p => p.ParentCategoryId).Distinct().ToList();
        var rows = await candidates.LoadRequirementsAsync(
            candidates.PublicRequirements(sellerId).Where(r => parents.Contains(r.Category.ParentId!.Value)), MaxCandidates, cancellationToken);
        var ranked = ranker.RankAcross(mine.Select(MatchMappers.ToQuery).ToList(), rows.Select(MatchMappers.ToCandidate), sort);

        return await RequirementPageAsync(
            ranked, rows, page, pageSize, m => new ListingRefDto(mine[m.QueryIndex].Id, mine[m.QueryIndex].Title), ResultSources.YourListings, hasOwnListings: true, forListing: null, cancellationToken);
    }

    private async Task<SearchResultDto<RequirementCardDto>> RequirementPageAsync(
        IReadOnlyList<RankedMatch> ranked,
        IReadOnlyList<RequirementRow> rows,
        int page,
        int pageSize,
        Func<RankedMatch, ListingRefDto?> matchedFor,
        string source,
        bool hasOwnListings,
        ListingRefDto? forListing,
        CancellationToken cancellationToken)
    {
        var byId = rows.ToDictionary(r => r.Id);
        var slice = ranked.Skip((page - 1) * pageSize).Take(pageSize).Select(m => (Match: m, Row: byId[m.Candidate.ListingId])).ToList();
        var owners = await candidates.LoadOwnersAsync(slice.Select(s => s.Row.BuyerUserId), cancellationToken);

        var items = slice
            .Where(s => owners.ContainsKey(s.Row.BuyerUserId))
            .Select(s => MatchMappers.ToCard(s.Row, owners[s.Row.BuyerUserId], s.Match.Result, matchedFor(s.Match)))
            .ToList();
        return new SearchResultDto<RequirementCardDto>(items, page, pageSize, ranked.Count, source, hasOwnListings, forListing);
    }

    // ===================== Home =====================

    /// <summary>GET /matches/top: up to 5 best matches across the user's own Active listings, for the given side.</summary>
    public async Task<TopMatchesDto> TopMatchesAsync(Guid userId, string side, CancellationToken cancellationToken)
    {
        if (side == AppRoles.Buyer)
        {
            var products = await ProductsForYourRequirementsAsync(userId, 1, TopMatchCount, MatchSort.Best, cancellationToken);
            await LogShownAsync(userId, ActivityTargetTypes.User, userId, ProductsKind, "top", products.Items.Select(i => i.Match), cancellationToken);
            return new TopMatchesDto(side, products.HasOwnListings, products.Items, []);
        }

        var requirements = await RequirementsForYourProductsAsync(userId, 1, TopMatchCount, MatchSort.Best, cancellationToken);
        await LogShownAsync(userId, ActivityTargetTypes.User, userId, RequirementsKind, "top", requirements.Items.Select(i => i.Match), cancellationToken);
        return new TopMatchesDto(side, requirements.HasOwnListings, [], requirements.Items);
    }

    // ===================== Shared =====================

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
    private Task LogSearchAsync(Guid userId, string kind, SearchQuery search, IReadOnlyList<string> terms, int resultCount, CancellationToken cancellationToken)
    {
        if (search.Page != 1)
        {
            return Task.CompletedTask;
        }

        var text = search.Q is { Length: > SearchQuery.MaxQueryLength } q ? q[..SearchQuery.MaxQueryLength] : search.Q;
        return activityLogger.LogAsync(
            ActivityEventTypes.SearchPerformed,
            userId,
            ActivityTargetTypes.User,
            userId,
            cancellationToken,
            new { type = kind, text = terms.Count > 0, filters = search.HasFilters, sort = search.ParsedSort.ToString().ToLowerInvariant(), results = resultCount, q = text });
    }

    /// <summary>MatchesShown, once per results page that shows at least one match.</summary>
    private Task LogShownAsync(Guid userId, string targetType, Guid targetId, string kind, string source, IEnumerable<MatchInfoDto> matches, CancellationToken cancellationToken)
    {
        var scores = matches.Select(m => m.Score).ToList();
        return scores.Count == 0
            ? Task.CompletedTask
            : activityLogger.LogAsync(
                ActivityEventTypes.MatchesShown,
                userId,
                targetType,
                targetId,
                cancellationToken,
                new { type = kind, source, count = scores.Count, topScore = scores.Max() });
    }
}
