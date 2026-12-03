using System.Globalization;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Features.Deals;
using JodVyapar.Api.Features.Matching.Engine;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Matching;

/// <summary>
/// The public catalogue behind the landing page, the signed-in Home sections and the public browse: industries,
/// popular categories, trending and recent products, browse search and the product page. Only public products
/// (<see cref="CandidateQueries.PublicProducts"/>); the seller is always anonymous.
/// <para>
/// <c>viewerId</c> is null for a visitor. A visitor's responses are cached in memory for PublicCatalog:CacheSeconds,
/// keyed by endpoint and query. A signed-in viewer's responses leave out their own products and are never cached.
/// </para>
/// </summary>
public sealed class PublicCatalogService(
    AppDbContext db,
    CandidateQueries candidates,
    SearchService search,
    PublicListingService listings,
    IMemoryCache cache,
    IOptions<PublicCatalogOptions> options)
{
    public const int MaxPopularCategories = 8;
    public const int MaxProducts = 12;

    private PublicCatalogOptions Settings => options.Value;

    private DateTime ActivitySince => DateTime.UtcNow.AddDays(-Settings.ActivityDays);

    /// <summary>GET public/categories: active top-level categories in display order, with public product counts.</summary>
    public Task<IReadOnlyList<PublicCategoryDto>> CategoriesAsync(Guid? viewerId, CancellationToken cancellationToken) =>
        CachedAsync(viewerId, "categories", async () =>
        {
            var counts = await candidates.PublicProducts(viewerId)
                .GroupBy(p => p.Category.ParentId)
                .Select(g => new { ParentId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.ParentId ?? Guid.Empty, g => g.Count, cancellationToken);

            var industries = await db.Set<Category>().AsNoTracking()
                .Where(c => c.ParentId == null && c.IsActive)
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => new { c.Id, c.Name, c.Slug })
                .ToListAsync(cancellationToken);

            return (IReadOnlyList<PublicCategoryDto>)industries
                .Select(c => new PublicCategoryDto(c.Id, c.Name, c.Slug, counts.GetValueOrDefault(c.Id)))
                .ToList();
        });

    /// <summary>
    /// GET public/categories/popular: subcategories ranked by quote requests plus searches filtered to them in the last
    /// PublicCatalog:ActivityDays days; the rest are filled by public product count. Only subcategories with products.
    /// </summary>
    public Task<IReadOnlyList<PopularCategoryDto>> PopularCategoriesAsync(Guid? viewerId, CancellationToken cancellationToken) =>
        CachedAsync(viewerId, "categories:popular", async () =>
        {
            var counts = await candidates.PublicProducts(viewerId)
                .GroupBy(p => p.CategoryId)
                .Select(g => new { CategoryId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.CategoryId, g => g.Count, cancellationToken);

            var eligible = (await db.Set<Category>().AsNoTracking()
                    .Where(c => c.ParentId != null && c.IsActive && c.Parent!.IsActive)
                    .Select(c => new { c.Id, c.Name, c.Slug, ParentId = c.ParentId!.Value, ParentName = c.Parent!.Name, ParentSlug = c.Parent.Slug, ParentSort = c.Parent.SortOrder, c.SortOrder })
                    .ToListAsync(cancellationToken))
                .Where(c => counts.ContainsKey(c.Id))
                .ToDictionary(c => c.Id);

            var fallback = eligible.Values
                .OrderByDescending(c => counts[c.Id]).ThenBy(c => c.ParentSort).ThenBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => c.Id)
                .ToList();
            var activity = (await CategoryActivityAsync(cancellationToken)).Where(a => eligible.ContainsKey(a.Id));

            return (IReadOnlyList<PopularCategoryDto>)PublicRanking.WithFallback(activity, fallback, MaxPopularCategories)
                .Select(id => eligible[id])
                .Select(c => new PopularCategoryDto(c.Id, c.Name, c.Slug, c.ParentId, c.ParentName, c.ParentSlug, counts[c.Id]))
                .ToList();
        });

    /// <summary>GET public/products/trending: most quote requests in the last PublicCatalog:ActivityDays days, then the newest.</summary>
    public Task<IReadOnlyList<PublicProductCardDto>> TrendingAsync(Guid? viewerId, CancellationToken cancellationToken) =>
        CachedAsync(viewerId, "products:trending", async () =>
        {
            var since = ActivitySince;
            var publicIds = candidates.PublicProducts(viewerId).Select(p => p.Id);
            var requested = await db.Set<Deal>().AsNoTracking()
                .Where(d => d.CreatedAt >= since && publicIds.Contains(d.ProductId))
                .GroupBy(d => d.ProductId)
                .Select(g => new { Id = g.Key, Hits = g.Count(), Latest = g.Max(d => d.CreatedAt) })
                .OrderByDescending(g => g.Hits).ThenByDescending(g => g.Latest)
                .Take(MaxProducts)
                .ToListAsync(cancellationToken);

            var newest = await candidates.PublicProducts(viewerId)
                .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
                .Select(p => p.Id)
                .Take(MaxProducts)
                .ToListAsync(cancellationToken);

            var ids = PublicRanking.WithFallback(requested.Select(r => (r.Id, r.Hits)), newest, MaxProducts);
            var rows = await candidates.LoadProductsAsync(candidates.PublicProducts(viewerId).Where(p => ids.Contains(p.Id)), MaxProducts, cancellationToken);
            var byId = rows.ToDictionary(r => r.Id);
            return await ToCardsAsync(ids.Where(byId.ContainsKey).Select(id => byId[id]), cancellationToken);
        });

    /// <summary>GET public/products/recent: the newest public products.</summary>
    public Task<IReadOnlyList<PublicProductCardDto>> RecentAsync(Guid? viewerId, CancellationToken cancellationToken) =>
        CachedAsync(viewerId, "products:recent", async () =>
            await ToCardsAsync(await candidates.LoadProductsAsync(candidates.PublicProducts(viewerId), MaxProducts, cancellationToken), cancellationToken));

    /// <summary>GET public/products/{id}: the product page. Null when the product isn't public.</summary>
    public Task<ProductDetailDto?> ProductAsync(Guid? viewerId, Guid productId, CancellationToken cancellationToken) =>
        CachedAsync(viewerId, $"product:{productId:N}", () => listings.GetProductAsync(viewerId, productId, cancellationToken));

    /// <summary>
    /// GET public/search/products: the same filters as the buyer search, ordered by relevance (the rule engine's order)
    /// or newest, without scores, labels or reasons. An empty search lists the newest products. A search (not an empty
    /// browse) is logged as SearchPerformed on page 1, also when the answer came from the cache.
    /// </summary>
    public async Task<ServiceResult<PublicSearchResultDto>> SearchAsync(Guid? viewerId, SearchQuery query, CancellationToken cancellationToken)
    {
        var result = await CachedAsync(viewerId, SearchKey(query), () => RunSearchAsync(viewerId, query, cancellationToken), r => r.Value is not null);
        if (result.Value is { } page && !query.IsEmpty)
        {
            await search.LogSearchAsync(viewerId, query, page.TotalCount, cancellationToken);
        }

        return result;
    }

    private async Task<ServiceResult<PublicSearchResultDto>> RunSearchAsync(Guid? viewerId, SearchQuery query, CancellationToken cancellationToken)
    {
        if (query.IsEmpty)
        {
            var products = candidates.PublicProducts(viewerId);
            var total = await products.CountAsync(cancellationToken);
            var newest = await candidates.LoadProductsAsync(products, query.PageSize, cancellationToken, query.Skip);
            return ServiceResult<PublicSearchResultDto>.Ok(new PublicSearchResultDto(await ToCardsAsync(newest, cancellationToken), query.Page, query.PageSize, total));
        }

        var run = await search.RunAsync(viewerId, query, cancellationToken);
        if (run.Errors is { } errors)
        {
            return ServiceResult<PublicSearchResultDto>.Invalid(errors);
        }

        var (ranked, rows, hiddenByUnit) = run.Value!;
        var byId = rows.ToDictionary(r => r.Id);
        var slice = ranked.Skip(query.Skip).Take(query.PageSize).Select(m => byId[m.Candidate.ProductId]);
        var items = await ToCardsAsync(slice, cancellationToken);
        return ServiceResult<PublicSearchResultDto>.Ok(new PublicSearchResultDto(items, query.Page, query.PageSize, ranked.Count, hiddenByUnit));
    }

    /// <summary>Cards in the given order, each with its anonymous seller summary (rows whose seller isn't visible are dropped).</summary>
    private async Task<IReadOnlyList<PublicProductCardDto>> ToCardsAsync(IEnumerable<ProductRow> rows, CancellationToken cancellationToken)
    {
        var list = rows.ToList();
        var sellers = await candidates.LoadSellersAsync(list.Select(r => r.SellerUserId), cancellationToken);
        return list
            .Where(r => sellers.ContainsKey(r.SellerUserId))
            .Select(r => MatchMappers.ToPublicCard(r, sellers[r.SellerUserId]))
            .ToList();
    }

    /// <summary>
    /// Hits per subcategory in the activity window: quote requests (the deal's product category) plus searches whose
    /// category filter was that subcategory (from the SearchPerformed metadata, as the admin top lists read it).
    /// </summary>
    private async Task<List<(Guid Id, int Hits)>> CategoryActivityAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT x.Id, SUM(x.Hits) AS Hits
            FROM (
                SELECT c.Id, COUNT(*) AS Hits
                FROM dbo.ActivityEvents a
                JOIN dbo.Categories c ON c.Id = TRY_CAST(JSON_VALUE(a.Metadata, '$.categoryId') AS uniqueidentifier)
                WHERE a.EventType = 'SearchPerformed' AND a.CreatedAt >= @since AND ISJSON(a.Metadata) = 1 AND c.ParentId IS NOT NULL
                GROUP BY c.Id
                UNION ALL
                SELECT d.ProductCategoryId AS Id, COUNT(*) AS Hits
                FROM dbo.Deals d
                WHERE d.CreatedAt >= @since
                GROUP BY d.ProductCategoryId
            ) x
            GROUP BY x.Id
            """;
        var rows = await db.Database
            .SqlQueryRaw<HitRow>(sql, new SqlParameter("@since", System.Data.SqlDbType.DateTime2) { Value = ActivitySince })
            .ToListAsync(cancellationToken);
        return rows.Select(r => (r.Id, r.Hits)).ToList();
    }

    /// <summary>The query in a fixed order, so equal searches share a cache entry (text compared case-insensitively).</summary>
    private static string SearchKey(SearchQuery q) => string.Join(
        '|',
        "search",
        q.Q?.Trim().ToLowerInvariant(),
        q.CategoryId,
        q.StateId,
        q.CityId,
        q.PriceMin?.ToString(CultureInfo.InvariantCulture),
        q.PriceMax?.ToString(CultureInfo.InvariantCulture),
        q.PriceUnitId,
        q.ParsedSort == MatchSort.Newest ? "newest" : "best",
        q.Page,
        q.PageSize);

    /// <summary>
    /// A visitor's answer from the cache, or loaded and cached (when <paramref name="cacheable"/> allows, e.g. not a
    /// validation error). A signed-in viewer's answer is always loaded and never stored.
    /// </summary>
    private async Task<T> CachedAsync<T>(Guid? viewerId, string key, Func<Task<T>> load, Func<T, bool>? cacheable = null)
    {
        if (viewerId is not null || Settings.CacheSeconds <= 0)
        {
            return await load();
        }

        var cacheKey = $"public-catalog:{key}";
        if (cache.TryGetValue(cacheKey, out T? hit))
        {
            return hit!;
        }

        var value = await load();
        if (value is not null && (cacheable?.Invoke(value) ?? true))
        {
            cache.Set(cacheKey, value, TimeSpan.FromSeconds(Settings.CacheSeconds));
        }

        return value;
    }

    internal sealed class HitRow
    {
        public Guid Id { get; set; }
        public int Hits { get; set; }
    }
}
