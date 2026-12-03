using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Email;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Deals;

/// <summary>
/// Deal emails: to the party whose move it is, or to both when the deal closes. They carry only the deal
/// number, the product title and a link (no names or contact details, of either party). Sending goes
/// through the email outbox, so a failure is logged and never fails the request.
/// </summary>
public sealed class DealNotifier(AppDbContext db, EmailQueue emails, IOptions<AppOptions> app, ILogger<DealNotifier> logger)
{
    public Task QuoteRequestedAsync(Deal deal, CancellationToken cancellationToken) =>
        SendAsync(deal, [deal.SellerUserId], $"New quote request {deal.DealNumber}", "A buyer has requested a quote on your product. Open the deal to reply.", cancellationToken);

    public Task CounterOfferAsync(Deal deal, Guid recipientId, CancellationToken cancellationToken) =>
        SendAsync(deal, [recipientId], $"New offer on {deal.DealNumber}", "You have a new offer. Open the deal to accept, counter or decline it.", cancellationToken);

    public Task FinalizedAsync(Deal deal, CancellationToken cancellationToken) =>
        SendAsync(deal, Both(deal), $"Deal {deal.DealNumber} finalized", "The deal is finalized. Open the app to see the agreed terms and the other party's details.", cancellationToken);

    public Task DeclinedAsync(Deal deal, CancellationToken cancellationToken) =>
        SendAsync(deal, Both(deal), $"Deal {deal.DealNumber} declined", "The deal was declined and is now closed.", cancellationToken);

    public Task CancelledAsync(Deal deal, CancellationToken cancellationToken) =>
        SendAsync(deal, Both(deal), $"Deal {deal.DealNumber} cancelled", "The deal was cancelled and is now closed.", cancellationToken);

    /// <summary>JodVyapar closed the deal (the other party's account was suspended). Only the remaining party is told, with no reason that identifies anyone.</summary>
    public Task ClosedByJodVyaparAsync(Deal deal, Guid recipientId, CancellationToken cancellationToken) =>
        SendAsync(deal, [recipientId], $"Deal {deal.DealNumber} closed", "JodVyapar has closed this deal, so it can't continue. You can request a quote on other products any time.", cancellationToken);

    public Task ExpiredAsync(Deal deal, CancellationToken cancellationToken) =>
        SendAsync(deal, Both(deal), $"Deal {deal.DealNumber} expired", "The latest offer wasn't answered in time, so the deal has expired.", cancellationToken);

    /// <summary>One reminder, a week after finalization when neither party has reported the outcome.</summary>
    public Task OutcomeReminderAsync(Deal deal, CancellationToken cancellationToken) =>
        SendAsync(deal, Both(deal), $"Did deal {deal.DealNumber} go through?", "Did this deal go through? Open the deal and mark it as completed or fell through. Either of you can update it.", cancellationToken);

    private static Guid[] Both(Deal deal) => [deal.BuyerUserId, deal.SellerUserId];

    private async Task SendAsync(Deal deal, Guid[] recipients, string subject, string headline, CancellationToken cancellationToken)
    {
        try
        {
            var addresses = await db.Users.AsNoTracking()
                .Where(u => recipients.Contains(u.Id) && !u.IsDeleted && u.Email != null)
                .Select(u => u.Email!)
                .ToListAsync(cancellationToken);

            var link = app.Value.Link($"/deals/{deal.Id}");
            foreach (var address in addresses)
            {
                emails.Enqueue(EmailTemplates.DealUpdate(address, subject, headline, deal.DealNumber, deal.ProductTitle, link));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Couldn't queue the email for deal {DealId}: {Subject}", deal.Id, subject);
        }
    }
}
