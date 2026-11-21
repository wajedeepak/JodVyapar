using JodVyapar.Api.Common;
using JodVyapar.Api.Features.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JodVyapar.Api.Features.Matching;

/// <summary>
/// Buyer product search and the product page opened from it. Search needs the held Buyer role (never
/// the UI mode). Responses never identify the seller: identities are revealed only after a deal.
/// </summary>
[ApiController]
[Authorize]
[Route(ApiRoutes.Prefix)]
[Produces("application/json")]
public sealed class MatchingController(SearchService search, PublicListingService listings) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage =>
        ("Product not found.", "This product doesn't exist or is no longer available.");

    /// <summary>Products for a buyer, scored. An empty search (no text, no filters) returns no results.</summary>
    [HttpGet("search/products")]
    [Authorize(Policy = AuthPolicies.RequireBuyer)]
    [ProducesResponseType<SearchResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SearchProducts([FromQuery] SearchQuery query, CancellationToken cancellationToken) =>
        ToResponse(await search.SearchProductsAsync(CurrentUserId, query, cancellationToken));

    /// <summary>A product page: Active, with a verified seller. The seller is anonymous (location, badges, member since).</summary>
    [HttpGet("products/{id:guid}/public")]
    [ProducesResponseType<ProductDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PublicProduct(Guid id, CancellationToken cancellationToken) =>
        await listings.GetProductAsync(CurrentUserId, id, cancellationToken) is { } product ? Ok(product) : ProductNotFound();

    /// <summary>Records that the buyer opened a product from search results (MatchOpened). 404 when the product isn't public.</summary>
    [HttpPost("activity/match-opened")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MatchOpened(MatchOpenedRequest request, CancellationToken cancellationToken) =>
        await listings.LogMatchOpenedAsync(CurrentUserId, request, cancellationToken) ? NoContent() : ProductNotFound();

    private ObjectResult ProductNotFound() =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: NotFoundMessage.Title, detail: NotFoundMessage.Detail);
}
