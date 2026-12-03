using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.RateLimiting;
using JodVyapar.Api.Features.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JodVyapar.Api.Features.Deals;

/// <summary>
/// Deals for their two members. Requesting a quote needs the held Buyer role; every other endpoint checks
/// deal membership (anyone else gets 404). Identities appear only on Finalized deals.
/// </summary>
[ApiController]
[Authorize]
[Route(ApiRoutes.Prefix + "/deals")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class DealsController(DealService deals, DealSummaryService summaries, IAuthorizationService authorization) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage =>
        ("Deal not found.", "This deal doesn't exist or you're not part of it.");

    /// <summary>
    /// Requests a quote: creates the deal and its first offer (201), or returns the buyer's open deal for this
    /// product (200, existing = true). Without a target price the price is "open" and the seller names one.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = AuthPolicies.RequireBuyer)]
    [EnableRateLimiting(RateLimitPolicies.DealWrites)]
    [ProducesResponseType<QuoteRequestResultDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<QuoteRequestResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RequestQuote(QuoteRequest request, CancellationToken cancellationToken) =>
        ToResponse(
            await deals.RequestQuoteAsync(CurrentUserId, request, cancellationToken),
            result => result.Existing ? Ok(result) : CreatedAtAction(nameof(Get), new { id = result.Deal.Id }, result));

    /// <summary>The user's deals in one bucket: needsMyAction (default), waitingOnThem, finalized or closed. Newest activity first.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<DealSummaryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] DealListQuery query, CancellationToken cancellationToken) =>
        Ok(await deals.ListAsync(CurrentUserId, query, cancellationToken));

    /// <summary>How many open deals are waiting for the user's move (the Deals tab badge).</summary>
    [HttpGet("attention-count")]
    [ProducesResponseType<AttentionCountDto>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AttentionCount(CancellationToken cancellationToken) =>
        Ok(await deals.AttentionCountAsync(CurrentUserId, cancellationToken));

    /// <summary>One deal with its full offer history, whose turn it is and the actions open to the user.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<DealDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        await deals.GetAsync(CurrentUserId, id, cancellationToken) is { } deal ? Ok(deal) : NotFoundProblem();

    /// <summary>A counter-offer (quantity, price, quality, note). The party whose turn it is, while counters are left.</summary>
    [HttpPost("{id:guid}/counter")]
    [EnableRateLimiting(RateLimitPolicies.DealWrites)]
    [ProducesResponseType<DealDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Counter(Guid id, CounterRequest request, CancellationToken cancellationToken) =>
        ToResponse(await deals.CounterAsync(CurrentUserId, id, request, cancellationToken));

    /// <summary>Accepts the other party's latest offer: the deal is finalized and both see each other's details.</summary>
    [HttpPost("{id:guid}/accept")]
    [EnableRateLimiting(RateLimitPolicies.DealWrites)]
    [ProducesResponseType<DealDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Accept(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await deals.AcceptAsync(CurrentUserId, id, cancellationToken));

    /// <summary>Declines the other party's latest offer and closes the deal.</summary>
    [HttpPost("{id:guid}/decline")]
    [EnableRateLimiting(RateLimitPolicies.DealWrites)]
    [ProducesResponseType<DealDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Decline(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await deals.DeclineAsync(CurrentUserId, id, cancellationToken));

    /// <summary>Cancels the deal while the other party has yet to reply to your latest offer.</summary>
    [HttpPost("{id:guid}/cancel")]
    [EnableRateLimiting(RateLimitPolicies.DealWrites)]
    [ProducesResponseType<DealDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await deals.CancelAsync(CurrentUserId, id, cancellationToken));

    /// <summary>
    /// Reports what happened after finalization: Completed, or FellThrough with a reason. Either party, any number
    /// of times (last write wins). 409 DEAL_NOT_FINALIZED on any other deal.
    /// </summary>
    [HttpPost("{id:guid}/outcome")]
    [EnableRateLimiting(RateLimitPolicies.DealWrites)]
    [ProducesResponseType<DealDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetOutcome(Guid id, DealOutcomeRequest request, CancellationToken cancellationToken) =>
        ToResponse(await deals.SetOutcomeAsync(CurrentUserId, id, request, cancellationToken));

    /// <summary>
    /// The PDF summary of a Finalized deal: agreed terms and both parties' full details. Members of the deal and
    /// admins only; 404 for everyone else and for deals that aren't finalized. Generated on request, never stored.
    /// </summary>
    [HttpGet("{id:guid}/summary.pdf")]
    [Produces("application/pdf")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SummaryPdf(Guid id, CancellationToken cancellationToken)
    {
        var isAdmin = (await authorization.AuthorizeAsync(User, AuthPolicies.RequireAdmin)).Succeeded;
        var (access, summary) = await summaries.GetAsync(id, isAdmin ? null : CurrentUserId, cancellationToken);
        if (access != DealSummaryAccess.Ok)
        {
            return NotFoundProblem();
        }

        var pdf = DealSummaryPdf.Render(summary!, DateTime.UtcNow);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(pdf, "application/pdf", DealSummaryPdf.FileName(summary!.DealNumber));
    }

    private ObjectResult NotFoundProblem() =>
        Problem(statusCode: StatusCodes.Status404NotFound, title: NotFoundMessage.Title, detail: NotFoundMessage.Detail);
}
