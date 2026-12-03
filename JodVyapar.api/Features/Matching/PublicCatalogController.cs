using JodVyapar.Api.Common;
using JodVyapar.Api.Common.RateLimiting;
using JodVyapar.Api.Features.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JodVyapar.Api.Features.Matching;

/// <summary>
/// The public catalogue: read-only, open to visitors (signed out) and to any signed-in user. Products are exactly
/// what a signed-in buyer sees, without match scores; the seller is "Seller in {City}, {State}" with badges, never
/// an identity. Visitors' responses are cached (PublicCatalog:CacheSeconds) and rate limited per IP
/// (RateLimiting:Public); signed-in callers get their own products left out, no cache and no IP limit.
/// </summary>
[ApiController]
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Public)]
[Route(ApiRoutes.Prefix + "/public")]
[Produces("application/json")]
public sealed class PublicCatalogController(PublicCatalogService catalog) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage =>
        ("Product not found.", "This product doesn't exist or is no longer available.");

    /// <summary>The signed-in user, or null for a visitor.</summary>
    private Guid? ViewerId => User.GetUserId();

    /// <summary>Top-level categories (industries) with public product counts, zero included.</summary>
    [HttpGet("categories")]
    [ProducesResponseType<IReadOnlyList<PublicCategoryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Categories(CancellationToken cancellationToken) =>
        Ok(await catalog.CategoriesAsync(ViewerId, cancellationToken));

    /// <summary>Up to 8 subcategories by recent quote requests and searches, filled up by product count.</summary>
    [HttpGet("categories/popular")]
    [ProducesResponseType<IReadOnlyList<PopularCategoryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> PopularCategories(CancellationToken cancellationToken) =>
        Ok(await catalog.PopularCategoriesAsync(ViewerId, cancellationToken));

    /// <summary>Up to 12 products by recent quote requests, filled up with the newest.</summary>
    [HttpGet("products/trending")]
    [ProducesResponseType<IReadOnlyList<PublicProductCardDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Trending(CancellationToken cancellationToken) =>
        Ok(await catalog.TrendingAsync(ViewerId, cancellationToken));

    /// <summary>The 12 newest products.</summary>
    [HttpGet("products/recent")]
    [ProducesResponseType<IReadOnlyList<PublicProductCardDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Recent(CancellationToken cancellationToken) =>
        Ok(await catalog.RecentAsync(ViewerId, cancellationToken));

    /// <summary>A product page with the anonymous seller. IsOwn is false for visitors.</summary>
    [HttpGet("products/{id:guid}")]
    [ProducesResponseType<ProductDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Product(Guid id, CancellationToken cancellationToken) =>
        await catalog.ProductAsync(ViewerId, id, cancellationToken) is { } product
            ? Ok(product)
            : Problem(statusCode: StatusCodes.Status404NotFound, title: NotFoundMessage.Title, detail: NotFoundMessage.Detail);

    /// <summary>Browse search: the buyer search's filters, sort relevance (default) or newest, no scores. Empty lists the newest.</summary>
    [HttpGet("search/products")]
    [ProducesResponseType<PublicSearchResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Search([FromQuery] SearchQuery query, CancellationToken cancellationToken) =>
        ToResponse(await catalog.SearchAsync(ViewerId, query, cancellationToken));
}
