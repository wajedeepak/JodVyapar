using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Features.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JodVyapar.Api.Features.Matching;

/// <summary>
/// Search, matches and the read-only listing pages. Access is by held role (never the UI mode): only
/// Buyers search products, only Sellers search requirements. Results never contain contact details.
/// </summary>
[ApiController]
[Authorize]
[Route(ApiRoutes.Prefix)]
[Produces("application/json")]
public sealed class MatchingController(
    SearchService search,
    PublicListingService listings,
    IAuthorizationService authorization) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage =>
        ("Listing not found.", "This listing doesn't exist or is no longer available.");

    /// <summary>Products for a buyer, scored. No text and no filters: matches for the buyer's own requirements.</summary>
    [HttpGet("search/products")]
    [Authorize(Policy = AuthPolicies.RequireBuyer)]
    [ProducesResponseType<SearchResultDto<ProductCardDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SearchProducts([FromQuery] SearchQuery query, CancellationToken cancellationToken) =>
        ToResponse(await search.SearchProductsAsync(CurrentUserId, query, cancellationToken));

    /// <summary>Buyer requirements for a seller, scored. No text and no filters: matches for the seller's own products.</summary>
    [HttpGet("search/requirements")]
    [Authorize(Policy = AuthPolicies.RequireSeller)]
    [ProducesResponseType<SearchResultDto<RequirementCardDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SearchRequirements([FromQuery] SearchQuery query, CancellationToken cancellationToken) =>
        ToResponse(await search.SearchRequirementsAsync(CurrentUserId, query, cancellationToken));

    /// <summary>Requirements that match one of the signed-in seller's products. 404 for anyone else's product.</summary>
    [HttpGet("products/{id:guid}/matches")]
    [Authorize(Policy = AuthPolicies.RequireSeller)]
    [ProducesResponseType<SearchResultDto<RequirementCardDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ProductMatches(Guid id, [FromQuery] PublicListQuery paging, CancellationToken cancellationToken) =>
        ToResponse(await search.MatchesForProductAsync(CurrentUserId, id, paging, cancellationToken));

    /// <summary>Products that match one of the signed-in buyer's requirements. 404 for anyone else's requirement.</summary>
    [HttpGet("requirements/{id:guid}/matches")]
    [Authorize(Policy = AuthPolicies.RequireBuyer)]
    [ProducesResponseType<SearchResultDto<ProductCardDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RequirementMatches(Guid id, [FromQuery] PublicListQuery paging, CancellationToken cancellationToken) =>
        ToResponse(await search.MatchesForRequirementAsync(CurrentUserId, id, paging, cancellationToken));

    /// <summary>
    /// Up to 5 best matches across the user's own Active listings (Home). <c>as</c> picks the side the UI is
    /// showing; it must be a role the user holds (403 otherwise), so it never grants anything.
    /// </summary>
    [HttpGet("matches/top")]
    [ProducesResponseType<TopMatchesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> TopMatches([FromQuery] TopMatchesQuery query, CancellationToken cancellationToken)
    {
        var policy = query.As == AppRoles.Buyer ? AuthPolicies.RequireBuyer : AuthPolicies.RequireSeller;
        if (!(await authorization.AuthorizeAsync(User, policy)).Succeeded)
        {
            return Forbid();
        }

        return Ok(await search.TopMatchesAsync(CurrentUserId, query.As!, cancellationToken));
    }

    /// <summary>A public product page: Active, with a verified seller. No contact details.</summary>
    [HttpGet("products/{id:guid}/public")]
    [ProducesResponseType<ProductDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PublicProduct(Guid id, CancellationToken cancellationToken) =>
        await listings.GetProductAsync(id, cancellationToken) is { } product ? Ok(product) : ListingNotFound();

    /// <summary>A public requirement page: Active and unexpired, with a verified buyer. No contact details.</summary>
    [HttpGet("requirements/{id:guid}/public")]
    [ProducesResponseType<RequirementDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PublicRequirement(Guid id, CancellationToken cancellationToken) =>
        await listings.GetRequirementAsync(id, cancellationToken) is { } requirement ? Ok(requirement) : ListingNotFound();

    /// <summary>Records that the user opened a result (MatchOpened). 404 when the listing isn't public.</summary>
    [HttpPost("activity/match-opened")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MatchOpened(MatchOpenedRequest request, CancellationToken cancellationToken) =>
        await listings.LogMatchOpenedAsync(CurrentUserId, request, cancellationToken) ? NoContent() : ListingNotFound();

    private ObjectResult ListingNotFound() =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: NotFoundMessage.Title, detail: NotFoundMessage.Detail);
}
