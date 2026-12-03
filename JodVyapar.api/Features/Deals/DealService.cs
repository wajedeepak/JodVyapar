using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Matching;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Deals;

/// <summary>
/// Quote requests and the negotiation that follows, for the two members of a deal (anyone else gets
/// "not found"). Rules live in <see cref="DealRules"/>; this class loads, checks, saves, logs and notifies.
/// </summary>
public sealed class DealService(
    AppDbContext db,
    CandidateQueries candidates,
    DealExpiryService expiry,
    DealNotifier notifier,
    DealMapper mapper,
    IActivityLogger activityLogger,
    IOptions<DealOptions> options)
{
    private DealOptions Options => options.Value;

    // ===================== Request a quote =====================

    /// <summary>POST /deals. Returns the existing open deal for this buyer and product instead of a second one.</summary>
    public async Task<ServiceResult<QuoteRequestResultDto>> RequestQuoteAsync(Guid buyerId, QuoteRequest request, CancellationToken cancellationToken)
    {
        var product = await candidates.PublicProducts()
            .Where(p => p.Id == request.ProductId)
            .Select(p => new
            {
                p.Id,
                p.SellerUserId,
                p.Title,
                p.CategoryId,
                CategoryName = p.Category.Parent!.Name + " › " + p.Category.Name,
                p.UnitId,
                p.Unit.Symbol,
                p.PriceMin,
                p.PriceMax,
                p.MinOrderQty,
                ImageId = p.Images.OrderBy(i => i.SortOrder).Select(i => (Guid?)i.Id).FirstOrDefault(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (product is null)
        {
            return ServiceResult<QuoteRequestResultDto>.NotFound();
        }

        if (product.SellerUserId == buyerId)
        {
            return ServiceResult<QuoteRequestResultDto>.Invalid("productId", "You can't request a quote on your own product.");
        }

        if (await OpenDealIdAsync(buyerId, product.Id, cancellationToken) is { } openId)
        {
            return ServiceResult<QuoteRequestResultDto>.Ok(new QuoteRequestResultDto(true, (await DetailAsync(buyerId, openId, cancellationToken))!));
        }

        var since = DateTime.UtcNow.AddDays(-1);
        if (await db.Set<Deal>().CountAsync(d => d.BuyerUserId == buyerId && d.CreatedAt > since, cancellationToken) >= Options.MaxQuoteRequestsPerDay)
        {
            return ServiceResult<QuoteRequestResultDto>.Fail(new ServiceProblem(
                StatusCodes.Status429TooManyRequests,
                DealErrorCodes.TooManyRequests,
                "Too many quote requests.",
                $"You can send up to {Options.MaxQuoteRequestsPerDay} quote requests a day. Please try again tomorrow."));
        }

        if (!await db.Set<City>().AnyAsync(c => c.Id == request.DeliveryCityId && c.StateId == request.DeliveryStateId, cancellationToken))
        {
            return ServiceResult<QuoteRequestResultDto>.Invalid("deliveryCityId", "Please choose a city in the selected state.");
        }

        if (await ContactInfoFieldAsync(buyerId, request.Quality, request.Note, cancellationToken) is { } field)
        {
            return ServiceResult<QuoteRequestResultDto>.Invalid(field, ContactInfoFilter.Message);
        }

        var now = DateTime.UtcNow;
        var deal = new Deal
        {
            ProductId = product.Id,
            BuyerUserId = buyerId,
            SellerUserId = product.SellerUserId,
            Status = DealStatus.Open,
            TurnUserId = product.SellerUserId,
            DeliveryStateId = request.DeliveryStateId!.Value,
            DeliveryCityId = request.DeliveryCityId!.Value,
            NeededBy = request.NeededBy,
            ProductTitle = product.Title,
            ProductCategoryId = product.CategoryId,
            ProductCategoryName = product.CategoryName,
            UnitId = product.UnitId,
            UnitSymbol = product.Symbol,
            ProductPriceMin = product.PriceMin,
            ProductPriceMax = product.PriceMax,
            ProductMinOrderQty = product.MinOrderQty,
            ProductImageId = product.ImageId,
            LastActivityAt = now,
        };
        deal.Offers.Add(NewOffer(deal, buyerId, 1, request.Quantity!.Value, request.TargetPrice, request.Quality, request.Note, now));
        db.Add(deal);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } && IsOpenDealRace(ex))
        {
            // Two requests at once: the unique "one open deal per buyer and product" index kept the first.
            db.ChangeTracker.Clear();
            var existingId = (await OpenDealIdAsync(buyerId, product.Id, cancellationToken))!.Value;
            return ServiceResult<QuoteRequestResultDto>.Ok(new QuoteRequestResultDto(true, (await DetailAsync(buyerId, existingId, cancellationToken))!));
        }

        await LogAsync(ActivityEventTypes.QuoteRequested, buyerId, deal, 1, cancellationToken);
        await notifier.QuoteRequestedAsync(deal, cancellationToken);
        return ServiceResult<QuoteRequestResultDto>.Ok(new QuoteRequestResultDto(false, (await DetailAsync(buyerId, deal.Id, cancellationToken))!));
    }

    // ===================== Read =====================

    /// <summary>GET /deals. Due offers are expired first, so the buckets are always right.</summary>
    public async Task<PagedResult<DealSummaryDto>> ListAsync(Guid userId, DealListQuery query, CancellationToken cancellationToken)
    {
        await expiry.ExpireDueAsync(userId, cancellationToken);

        var deals = Bucket(Members(userId), userId, query.Bucket);
        var total = await deals.CountAsync(cancellationToken);
        var page = await deals
            .OrderByDescending(d => d.LastActivityAt).ThenBy(d => d.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Include(d => d.Offers)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var parties = await mapper.LoadPartiesAsync(page.Select(d => d.OtherParty(userId)), cancellationToken);
        var items = page.Select(d => mapper.ToSummary(d, userId, parties[d.OtherParty(userId)])).ToList();
        return new PagedResult<DealSummaryDto>(items, query.Page, query.PageSize, total);
    }

    /// <summary>GET /deals/{id}. Null for non-members.</summary>
    public async Task<DealDetailDto?> GetAsync(Guid userId, Guid dealId, CancellationToken cancellationToken)
    {
        await expiry.ExpireDueAsync(userId, cancellationToken, dealId);
        return await DetailAsync(userId, dealId, cancellationToken);
    }

    /// <summary>GET /deals/attention-count: open deals where it is the user's move.</summary>
    public async Task<AttentionCountDto> AttentionCountAsync(Guid userId, CancellationToken cancellationToken)
    {
        await expiry.ExpireDueAsync(userId, cancellationToken);
        return new AttentionCountDto(await Bucket(Members(userId), userId, DealBuckets.NeedsMyAction).CountAsync(cancellationToken));
    }

    // ===================== Actions =====================

    public Task<ServiceResult<DealDetailDto>> CounterAsync(Guid userId, Guid dealId, CounterRequest request, CancellationToken cancellationToken) =>
        ActAsync(userId, dealId, DealActions.Counter, cancellationToken, async (deal, offer, now) =>
        {
            if (await ContactInfoFieldAsync(userId, request.Quality, request.Note, cancellationToken) is { } field)
            {
                return ServiceResult<DealDetailDto>.Invalid(field, ContactInfoFilter.Message);
            }

            offer.Status = OfferStatus.Superseded;
            deal.CounterCount++;
            deal.TurnUserId = deal.OtherParty(userId);
            deal.Offers.Add(NewOffer(deal, userId, offer.Sequence + 1, request.Quantity!.Value, request.Price, request.Quality, request.Note, now));
            return null;
        },
        async (deal, round) =>
        {
            await LogAsync(ActivityEventTypes.OfferMade, userId, deal, round, cancellationToken);
            await notifier.CounterOfferAsync(deal, deal.TurnUserId!.Value, cancellationToken);
        });

    public Task<ServiceResult<DealDetailDto>> AcceptAsync(Guid userId, Guid dealId, CancellationToken cancellationToken) =>
        ActAsync(userId, dealId, DealActions.Accept, cancellationToken, (deal, offer, now) =>
        {
            offer.Status = OfferStatus.Accepted;
            deal.Status = DealStatus.Finalized;
            deal.TurnUserId = null;
            deal.AgreedQuantity = offer.Quantity;
            deal.AgreedPrice = offer.PricePerUnit;
            deal.AgreedQuality = offer.Quality;
            deal.FinalizedAt = now;
            return Task.FromResult<ServiceResult<DealDetailDto>?>(null);
        },
        async (deal, round) =>
        {
            await LogAsync(ActivityEventTypes.OfferAccepted, userId, deal, round, cancellationToken);
            await LogAsync(ActivityEventTypes.DealFinalized, userId, deal, round, cancellationToken);
            await notifier.FinalizedAsync(deal, cancellationToken);
        });

    public Task<ServiceResult<DealDetailDto>> DeclineAsync(Guid userId, Guid dealId, CancellationToken cancellationToken) =>
        ActAsync(userId, dealId, DealActions.Decline, cancellationToken, (deal, offer, now) =>
        {
            offer.Status = OfferStatus.Declined;
            Close(deal, DealStatus.Declined, now);
            return Task.FromResult<ServiceResult<DealDetailDto>?>(null);
        },
        async (deal, round) =>
        {
            await LogAsync(ActivityEventTypes.DealDeclined, userId, deal, round, cancellationToken);
            await notifier.DeclinedAsync(deal, cancellationToken);
        });

    public Task<ServiceResult<DealDetailDto>> CancelAsync(Guid userId, Guid dealId, CancellationToken cancellationToken) =>
        ActAsync(userId, dealId, DealActions.Cancel, cancellationToken, (deal, offer, now) =>
        {
            offer.Status = OfferStatus.Withdrawn;
            Close(deal, DealStatus.Cancelled, now);
            return Task.FromResult<ServiceResult<DealDetailDto>?>(null);
        },
        async (deal, round) =>
        {
            await LogAsync(ActivityEventTypes.DealCancelled, userId, deal, round, cancellationToken);
            await notifier.CancelledAsync(deal, cancellationToken);
        });

    /// <summary>
    /// POST /deals/{id}/outcome: either party of a Finalized deal reports what happened (409 DEAL_NOT_FINALIZED
    /// otherwise). Last write wins, so the Version token is left alone; every change is logged as OutcomeSet with
    /// the previous and new value. Setting the same outcome and reason again changes and logs nothing.
    /// </summary>
    public async Task<ServiceResult<DealDetailDto>> SetOutcomeAsync(Guid userId, Guid dealId, DealOutcomeRequest request, CancellationToken cancellationToken)
    {
        var deal = await Members(userId).FirstOrDefaultAsync(d => d.Id == dealId, cancellationToken);
        if (deal is null)
        {
            return ServiceResult<DealDetailDto>.NotFound();
        }

        if (deal.Status != DealStatus.Finalized)
        {
            return ServiceResult<DealDetailDto>.Fail(ServiceProblem.Conflict(
                DealErrorCodes.NotFinalized, "This deal isn't finalized.", "You can only report the outcome of a finalized deal."));
        }

        if (await ContactInfoFieldAsync(userId, ("reason", request.Reason), cancellationToken) is { } field)
        {
            return ServiceResult<DealDetailDto>.Invalid(field, ContactInfoFilter.Message);
        }

        var outcome = request.ParsedOutcome!.Value;
        var previous = deal.Outcome;
        if (previous != outcome || !string.Equals(deal.OutcomeReason, request.Reason, StringComparison.Ordinal))
        {
            deal.Outcome = outcome;
            deal.OutcomeReason = request.Reason;
            deal.OutcomeSetByUserId = userId;
            deal.OutcomeSetAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await activityLogger.LogAsync(
                ActivityEventTypes.OutcomeSet, userId, ActivityTargetTypes.Deal, deal.Id, cancellationToken,
                new { dealId = deal.Id, previous = previous.ToString(), outcome = outcome.ToString() });
        }

        return ServiceResult<DealDetailDto>.Ok((await DetailAsync(userId, dealId, cancellationToken))!);
    }

    /// <summary>
    /// Loads the deal (404 for non-members), checks the action against <see cref="DealRules"/> (409 with a
    /// code otherwise), applies it, saves with the concurrency token, then logs and notifies.
    /// </summary>
    private async Task<ServiceResult<DealDetailDto>> ActAsync(
        Guid userId,
        Guid dealId,
        string action,
        CancellationToken cancellationToken,
        Func<Deal, DealOffer, DateTime, Task<ServiceResult<DealDetailDto>?>> apply,
        Func<Deal, int, Task> afterSave)
    {
        var deal = await Members(userId).Include(d => d.Offers).FirstOrDefaultAsync(d => d.Id == dealId, cancellationToken);
        if (deal is null)
        {
            return ServiceResult<DealDetailDto>.NotFound();
        }

        var now = DateTime.UtcNow;
        if (DealRules.Refusal(deal, userId, action, Options, now) is { } code)
        {
            if (code == DealErrorCodes.OfferExpired)
            {
                db.ChangeTracker.Clear();
                await expiry.ExpireDueAsync(userId, cancellationToken, dealId);
            }

            return ServiceResult<DealDetailDto>.Fail(ServiceProblem.Conflict(code, "This action isn't available.", RefusalMessage(code, action)));
        }

        var offer = DealRules.PendingOffer(deal)!;
        if (await apply(deal, offer, now) is { } invalid)
        {
            return invalid;
        }

        deal.LastActivityAt = now;
        deal.Version++;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<DealDetailDto>.Fail(ServiceProblem.Conflict(
                DealErrorCodes.Changed, "This deal just changed.", RefusalMessage(DealErrorCodes.Changed, action)));
        }

        await afterSave(deal, deal.Offers.Max(o => o.Sequence));
        return ServiceResult<DealDetailDto>.Ok((await DetailAsync(userId, dealId, cancellationToken))!);
    }

    private static string RefusalMessage(string code, string action) => code switch
    {
        DealErrorCodes.Closed => "This deal is closed.",
        DealErrorCodes.OfferExpired => "The latest offer has expired, so the deal is now closed.",
        DealErrorCodes.CounterLimit => "No counter-offers are left on this deal. You can accept or decline.",
        DealErrorCodes.PriceRequired => "There's no price to accept yet. Counter with your price, or decline.",
        DealErrorCodes.Changed => "The other party just changed this deal. Reload to see the latest.",
        DealErrorCodes.NotYourTurn when action == DealActions.Cancel => "It's your turn: accept, counter or decline instead.",
        _ => "It's the other party's turn. Wait for their reply.",
    };

    // ===================== Helpers =====================

    private static bool IsOpenDealRace(DbUpdateException ex) =>
        ex.InnerException?.Message.Contains("UX_Deals_ProductId_BuyerUserId_Open", StringComparison.Ordinal) == true;

    private IQueryable<Deal> Members(Guid userId) =>
        db.Set<Deal>().Where(d => d.BuyerUserId == userId || d.SellerUserId == userId);

    private static IQueryable<Deal> Bucket(IQueryable<Deal> deals, Guid userId, string bucket) => bucket switch
    {
        DealBuckets.WaitingOnThem => deals.Where(d => d.Status == DealStatus.Open && d.TurnUserId != userId),
        DealBuckets.Finalized => deals.Where(d => d.Status == DealStatus.Finalized),
        DealBuckets.Closed => deals.Where(d => d.Status == DealStatus.Declined || d.Status == DealStatus.Cancelled || d.Status == DealStatus.Expired),
        _ => deals.Where(d => d.Status == DealStatus.Open && d.TurnUserId == userId),
    };

    private Task<Guid?> OpenDealIdAsync(Guid buyerId, Guid productId, CancellationToken cancellationToken) =>
        db.Set<Deal>()
            .Where(d => d.BuyerUserId == buyerId && d.ProductId == productId && d.Status == DealStatus.Open)
            .Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private async Task<DealDetailDto?> DetailAsync(Guid userId, Guid dealId, CancellationToken cancellationToken)
    {
        var deal = await Members(userId).AsNoTracking()
            .Include(d => d.Offers)
            .Include(d => d.DeliveryState)
            .Include(d => d.DeliveryCity)
            .FirstOrDefaultAsync(d => d.Id == dealId, cancellationToken);
        if (deal is null)
        {
            return null;
        }

        var other = deal.OtherParty(userId);
        var parties = await mapper.LoadPartiesAsync([other], cancellationToken);
        return mapper.ToDetail(deal, userId, parties[other], DateTime.UtcNow);
    }

    private DealOffer NewOffer(Deal deal, Guid userId, int sequence, decimal quantity, decimal? price, string quality, string? note, DateTime now) => new()
    {
        Deal = deal,
        OfferedByUserId = userId,
        Sequence = sequence,
        Quantity = quantity,
        PricePerUnit = price,
        Quality = quality,
        Note = note,
        IsBelowMoq = quantity < deal.ProductMinOrderQty,
        Status = OfferStatus.Pending,
        ExpiresAt = now.AddHours(Options.OfferLifetimeHours),
        CreatedAt = now,
    };

    private static void Close(Deal deal, DealStatus status, DateTime now)
    {
        deal.Status = status;
        deal.TurnUserId = null;
        deal.ClosedAt = now;
    }

    /// <summary>Quality and note must not carry contact details (including the author's own company name).</summary>
    private Task<string?> ContactInfoFieldAsync(Guid userId, string quality, string? note, CancellationToken cancellationToken) =>
        ContactInfoFieldAsync(userId, cancellationToken, ("quality", quality), ("note", note));

    private Task<string?> ContactInfoFieldAsync(Guid userId, (string Field, string? Value) text, CancellationToken cancellationToken) =>
        ContactInfoFieldAsync(userId, cancellationToken, text);

    private async Task<string?> ContactInfoFieldAsync(Guid userId, CancellationToken cancellationToken, params (string Field, string? Value)[] fields)
    {
        var companyName = await db.Set<CompanyProfile>().AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => p.CompanyName)
            .FirstOrDefaultAsync(cancellationToken);
        return ContactInfoFilter.FirstOffendingField(companyName, fields);
    }

    private Task LogAsync(string eventType, Guid actorId, Deal deal, int round, CancellationToken cancellationToken) =>
        activityLogger.LogAsync(eventType, actorId, ActivityTargetTypes.Deal, deal.Id, cancellationToken, new { dealId = deal.Id, round });
}
