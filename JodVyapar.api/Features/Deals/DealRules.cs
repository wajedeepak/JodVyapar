namespace JodVyapar.Api.Features.Deals;

/// <summary>The "Deals" section of appsettings.</summary>
public sealed class DealOptions
{
    public const string SectionName = "Deals";

    /// <summary>Counter-offers allowed per deal, both sides together, not counting the first request.</summary>
    public int MaxCounters { get; set; } = 5;

    /// <summary>A pending offer expires this many hours after it is made.</summary>
    public int OfferLifetimeHours { get; set; } = 72;

    /// <summary>New quote requests per buyer in any rolling 24 hours.</summary>
    public int MaxQuoteRequestsPerDay { get; set; } = 20;

    /// <summary>A finalized deal with no outcome gets one "Did this deal go through?" reminder this many days after finalization.</summary>
    public int OutcomeReminderDays { get; set; } = 7;

    public bool IsValid() => MaxCounters is >= 0 and <= 50 && OfferLifetimeHours is >= 1 and <= 720 && MaxQuoteRequestsPerDay >= 1 && OutcomeReminderDays is >= 1 and <= 365;
}

/// <summary>What a member may do on a deal right now. Returned to the client as <c>availableActions</c>.</summary>
public static class DealActions
{
    public const string Accept = "accept";
    public const string Counter = "counter";
    public const string Decline = "decline";
    public const string Cancel = "cancel";
}

/// <summary>Machine-readable "code" values on the 409 and 429 ProblemDetails of the deal endpoints.</summary>
public static class DealErrorCodes
{
    public const string NotYourTurn = "DEAL_NOT_YOUR_TURN";
    public const string Closed = "DEAL_CLOSED";
    public const string CounterLimit = "COUNTER_LIMIT";
    public const string PriceRequired = "PRICE_REQUIRED";
    public const string OfferExpired = "OFFER_EXPIRED";
    public const string Changed = "DEAL_CHANGED";
    public const string NotFinalized = "DEAL_NOT_FINALIZED";
    public const string TooManyRequests = "QUOTE_LIMIT";
}

/// <summary>
/// The deal state machine, with no database access.
/// <list type="bullet">
/// <item>The buyer's request is offer 1 and makes it the seller's turn.</item>
/// <item>The party whose turn it is may Counter (while under the cap), Accept (when the latest offer has a
/// price; this finalizes the deal) or Decline (closes it).</item>
/// <item>The other party, who made the latest offer, may only wait or Cancel (closes it).</item>
/// <item>A pending offer past its ExpiresAt expires the deal.</item>
/// </list>
/// </summary>
public static class DealRules
{
    public const int QualityMaxLength = 200;
    public const int NoteMaxLength = 200;
    public const int OutcomeReasonMaxLength = 200;

    /// <summary>The single Pending offer of an Open deal (the latest one), or null.</summary>
    public static DealOffer? PendingOffer(Deal deal) =>
        deal.Status == DealStatus.Open ? deal.Offers.MaxBy(o => o.Sequence) is { Status: OfferStatus.Pending } latest ? latest : null : null;

    public static bool IsExpired(Deal deal, DateTime now) => PendingOffer(deal) is { } offer && offer.ExpiresAt <= now;

    public static int CountersLeft(Deal deal, DealOptions options) => Math.Max(0, options.MaxCounters - deal.CounterCount);

    /// <summary>The actions open to <paramref name="userId"/>. Empty for non-members, closed or expired deals.</summary>
    public static IReadOnlyList<string> AvailableActions(Deal deal, Guid userId, DealOptions options, DateTime now)
    {
        if (!deal.IsMember(userId) || PendingOffer(deal) is not { } offer || offer.ExpiresAt <= now)
        {
            return [];
        }

        if (deal.TurnUserId != userId)
        {
            return [DealActions.Cancel];
        }

        var actions = new List<string>(3);
        if (offer.PricePerUnit is not null)
        {
            actions.Add(DealActions.Accept);
        }

        if (deal.CounterCount < options.MaxCounters)
        {
            actions.Add(DealActions.Counter);
        }

        actions.Add(DealActions.Decline);
        return actions;
    }

    /// <summary>Why <paramref name="action"/> isn't allowed (an error code), or null when it is.</summary>
    public static string? Refusal(Deal deal, Guid userId, string action, DealOptions options, DateTime now)
    {
        if (deal.Status != DealStatus.Open || PendingOffer(deal) is not { } offer)
        {
            return DealErrorCodes.Closed;
        }

        if (offer.ExpiresAt <= now)
        {
            return DealErrorCodes.OfferExpired;
        }

        if (AvailableActions(deal, userId, options, now).Contains(action))
        {
            return null;
        }

        return action switch
        {
            DealActions.Cancel => DealErrorCodes.NotYourTurn,
            _ when deal.TurnUserId != userId => DealErrorCodes.NotYourTurn,
            DealActions.Accept => DealErrorCodes.PriceRequired,
            DealActions.Counter => DealErrorCodes.CounterLimit,
            _ => DealErrorCodes.NotYourTurn,
        };
    }
}
