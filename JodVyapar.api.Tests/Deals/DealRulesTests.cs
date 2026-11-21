using JodVyapar.Api.Features.Deals;

namespace JodVyapar.Api.Tests.Deals;

/// <summary>The state machine without a database: which actions each party has, by turn, price and cap.</summary>
public sealed class DealRulesTests
{
    private static readonly Guid Buyer = Guid.NewGuid();
    private static readonly Guid Seller = Guid.NewGuid();
    private static readonly Guid Stranger = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 11, 18, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DealOptions Options = new() { MaxCounters = 2 };

    /// <summary>An Open deal whose latest (pending) offer was made by <paramref name="lastBy"/>.</summary>
    private static Deal OpenDeal(Guid lastBy, decimal? price = 100, int counters = 0, DateTime? expiresAt = null)
    {
        var deal = new Deal
        {
            BuyerUserId = Buyer,
            SellerUserId = Seller,
            Status = DealStatus.Open,
            TurnUserId = lastBy == Buyer ? Seller : Buyer,
            CounterCount = counters,
            ProductTitle = "Yarn",
            ProductCategoryName = "Textiles › Yarn",
            UnitSymbol = "kg",
        };
        deal.Offers.Add(new DealOffer { Sequence = 1, OfferedByUserId = Buyer, Quality = "A", Status = OfferStatus.Superseded, Quantity = 1 });
        deal.Offers.Add(new DealOffer
        {
            Sequence = 2,
            OfferedByUserId = lastBy,
            Quality = "A",
            Quantity = 10,
            PricePerUnit = price,
            Status = OfferStatus.Pending,
            ExpiresAt = expiresAt ?? Now.AddHours(1),
        });
        return deal;
    }

    private static IReadOnlyList<string> Actions(Deal deal, Guid user) => DealRules.AvailableActions(deal, user, Options, Now);

    [Fact]
    public void PartyOnTurn_CanAcceptCounterOrDecline_TheOtherCanOnlyCancel()
    {
        var deal = OpenDeal(lastBy: Buyer);

        Assert.Equal([DealActions.Accept, DealActions.Counter, DealActions.Decline], Actions(deal, Seller));
        Assert.Equal([DealActions.Cancel], Actions(deal, Buyer));
    }

    [Fact]
    public void TurnFollowsTheLatestOffer()
    {
        var deal = OpenDeal(lastBy: Seller);

        Assert.Equal([DealActions.Accept, DealActions.Counter, DealActions.Decline], Actions(deal, Buyer));
        Assert.Equal([DealActions.Cancel], Actions(deal, Seller));
    }

    [Fact]
    public void NonMembers_HaveNoActions() =>
        Assert.Empty(Actions(OpenDeal(lastBy: Buyer), Stranger));

    [Fact]
    public void OpenPrice_CannotBeAccepted()
    {
        var deal = OpenDeal(lastBy: Buyer, price: null);

        Assert.DoesNotContain(DealActions.Accept, Actions(deal, Seller));
        Assert.Equal(DealErrorCodes.PriceRequired, DealRules.Refusal(deal, Seller, DealActions.Accept, Options, Now));
    }

    [Fact]
    public void AtTheCounterCap_OnlyAcceptAndDeclineRemain()
    {
        var deal = OpenDeal(lastBy: Buyer, counters: 2);

        Assert.Equal([DealActions.Accept, DealActions.Decline], Actions(deal, Seller));
        Assert.Equal(0, DealRules.CountersLeft(deal, Options));
        Assert.Equal(DealErrorCodes.CounterLimit, DealRules.Refusal(deal, Seller, DealActions.Counter, Options, Now));
    }

    [Theory]
    [InlineData(DealActions.Accept)]
    [InlineData(DealActions.Counter)]
    [InlineData(DealActions.Decline)]
    public void PartyWhoMadeTheLatestOffer_MustWait(string action) =>
        Assert.Equal(DealErrorCodes.NotYourTurn, DealRules.Refusal(OpenDeal(lastBy: Buyer), Buyer, action, Options, Now));

    [Fact]
    public void PartyOnTurn_CannotCancel() =>
        Assert.Equal(DealErrorCodes.NotYourTurn, DealRules.Refusal(OpenDeal(lastBy: Buyer), Seller, DealActions.Cancel, Options, Now));

    [Fact]
    public void ExpiredOffer_AllowsNothing()
    {
        var deal = OpenDeal(lastBy: Buyer, expiresAt: Now);

        Assert.True(DealRules.IsExpired(deal, Now));
        Assert.Empty(Actions(deal, Seller));
        Assert.Equal(DealErrorCodes.OfferExpired, DealRules.Refusal(deal, Seller, DealActions.Accept, Options, Now));
    }

    [Theory]
    [InlineData(DealStatus.Finalized)]
    [InlineData(DealStatus.Declined)]
    [InlineData(DealStatus.Cancelled)]
    [InlineData(DealStatus.Expired)]
    public void ClosedDeals_AllowNothing(DealStatus status)
    {
        var deal = OpenDeal(lastBy: Buyer);
        deal.Status = status;
        deal.TurnUserId = null;

        Assert.Empty(Actions(deal, Seller));
        Assert.Empty(Actions(deal, Buyer));
        Assert.Equal(DealErrorCodes.Closed, DealRules.Refusal(deal, Seller, DealActions.Accept, Options, Now));
        Assert.Equal(DealErrorCodes.Closed, DealRules.Refusal(deal, Buyer, DealActions.Cancel, Options, Now));
    }
}
