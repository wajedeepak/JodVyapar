using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Deals;

/// <summary>Everything about a deal party the API might show. Only <see cref="DealMapper"/> decides what leaves the API.</summary>
public sealed record DealParty(
    Guid UserId,
    string FullName,
    string Email,
    string CompanyName,
    string Mobile,
    string? Gstin,
    string CityName,
    string StateName,
    bool IsEmailVerified,
    bool IsGstinVerified,
    DateTime MemberSince,
    bool HasGstin,
    bool IsDocumentsVerified);

/// <summary>
/// Deal entities to member DTOs. The one place that decides what a member learns about the other party:
/// role, location, verification and member-since always; name, company and contact details only once the
/// deal is Finalized.
/// </summary>
public sealed class DealMapper(AppDbContext db, IOptions<DealOptions> options)
{
    public const string BuyerRole = "Buyer";
    public const string SellerRole = "Seller";

    /// <summary>Parties by user id. Users without a company profile still appear (with blank company fields).</summary>
    public async Task<Dictionary<Guid, DealParty>> LoadPartiesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var parties = await db.Users.AsNoTracking().IgnoreQueryFilters()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new DealParty(
                u.Id,
                u.FullName,
                u.Email ?? "",
                u.CompanyProfile != null ? u.CompanyProfile.CompanyName : "",
                u.CompanyProfile != null ? u.CompanyProfile.Mobile : "",
                u.CompanyProfile != null ? u.CompanyProfile.Gstin : null,
                u.CompanyProfile != null ? u.CompanyProfile.City.Name : "",
                u.CompanyProfile != null ? u.CompanyProfile.State.Name : "",
                u.EmailConfirmed,
                u.CompanyProfile != null && u.CompanyProfile.IsGstinVerified,
                u.CreatedAt,
                u.CompanyProfile != null && u.CompanyProfile.Gstin != null,
                u.CompanyProfile != null && u.CompanyProfile.DocumentVerificationStatus == Identity.DocumentVerificationStatus.Approved))
            .ToListAsync(cancellationToken);
        return parties.ToDictionary(p => p.UserId);
    }

    public static string RoleOf(Deal deal, Guid userId) => userId == deal.BuyerUserId ? BuyerRole : SellerRole;

    public static ContactDetailsDto Contact(DealParty p) =>
        new(p.FullName, p.CompanyName, p.Mobile, p.Email, p.Gstin, p.CityName, p.StateName);

    /// <summary>The other party as the viewer may see them. Contact details only on a Finalized deal.</summary>
    public static CounterpartyDto Counterparty(Deal deal, DealParty other) => new(
        RoleOf(deal, other.UserId),
        other.CityName,
        other.StateName,
        other.IsEmailVerified,
        other.IsGstinVerified,
        other.MemberSince,
        deal.Status == DealStatus.Finalized ? Contact(other) : null,
        other.HasGstin,
        other.IsDocumentsVerified);

    public static DealProductDto Product(Deal deal) => new(
        deal.ProductId,
        deal.ProductTitle,
        deal.ProductCategoryName,
        deal.UnitSymbol,
        deal.ProductPriceMin,
        deal.ProductPriceMax,
        deal.ProductMinOrderQty,
        deal.ProductImageId is { } imageId ? MediaUrls.ProductImage(imageId) : null);

    public static DealOffer LatestOffer(Deal deal) => deal.Offers.MaxBy(o => o.Sequence)!;

    public static DealTermsDto Terms(DealOffer offer) =>
        new(offer.Quantity, offer.PricePerUnit, offer.Quality, Total(offer.Quantity, offer.PricePerUnit), offer.IsBelowMoq);

    public static DealTermsDto? Agreed(Deal deal) =>
        deal is { Status: DealStatus.Finalized, AgreedQuantity: { } quantity, AgreedPrice: { } price, AgreedQuality: { } quality }
            ? new DealTermsDto(quantity, price, quality, Total(quantity, price), quantity < deal.ProductMinOrderQty)
            : null;

    public static decimal? Total(decimal quantity, decimal? price) =>
        price is { } p ? Math.Round(quantity * p, 2, MidpointRounding.AwayFromZero) : null;

    public static DealOfferDto Offer(Deal deal, DealOffer o, Guid viewerId) => new(
        o.Id, o.Sequence, RoleOf(deal, o.OfferedByUserId), o.OfferedByUserId == viewerId, o.Quantity, o.PricePerUnit,
        o.Quality, o.Note, o.IsBelowMoq, o.Status.ToString(), o.ExpiresAt, o.CreatedAt);

    public DealSummaryDto ToSummary(Deal deal, Guid viewerId, DealParty other) => new(
        deal.Id,
        deal.DealNumber,
        deal.Status.ToString(),
        RoleOf(deal, viewerId),
        Product(deal),
        Counterparty(deal, other),
        Terms(LatestOffer(deal)),
        deal.TurnUserId == viewerId,
        DealRules.PendingOffer(deal)?.ExpiresAt,
        deal.LastActivityAt,
        deal.CreatedAt,
        deal.Outcome.ToString());

    public static DealOutcomeDto Outcome(Deal deal, Guid viewerId) => new(
        deal.Outcome.ToString(),
        deal.OutcomeReason,
        deal.OutcomeSetByUserId is { } setBy ? RoleOf(deal, setBy) : null,
        deal.OutcomeSetByUserId == viewerId,
        deal.OutcomeSetAt,
        deal.Status == DealStatus.Finalized);

    public DealDetailDto ToDetail(Deal deal, Guid viewerId, DealParty other, DateTime now) => new(
        deal.Id,
        deal.DealNumber,
        deal.Status.ToString(),
        RoleOf(deal, viewerId),
        Product(deal),
        Counterparty(deal, other),
        Terms(LatestOffer(deal)),
        deal.TurnUserId == viewerId,
        DealRules.PendingOffer(deal)?.ExpiresAt,
        deal.DeliveryState.Name,
        deal.DeliveryCity.Name,
        deal.NeededBy,
        deal.CounterCount,
        DealRules.CountersLeft(deal, options.Value),
        DealRules.AvailableActions(deal, viewerId, options.Value, now),
        deal.Offers.OrderBy(o => o.Sequence).Select(o => Offer(deal, o, viewerId)).ToList(),
        Agreed(deal),
        deal.FinalizedAt,
        deal.ClosedAt,
        deal.LastActivityAt,
        deal.CreatedAt,
        deal.CloseReason,
        Outcome(deal, viewerId));
}
