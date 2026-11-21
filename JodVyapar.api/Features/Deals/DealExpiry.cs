using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Deals;

/// <summary>
/// Expires Open deals whose pending offer is past its ExpiresAt: the offer and the deal become Expired,
/// DealExpired is logged and both parties are emailed. Run hourly by <see cref="DealExpiryJob"/>, and also
/// for one user's deals before they are listed or acted on, so nobody sees a stale "Open" deal.
/// </summary>
public sealed class DealExpiryService(AppDbContext db, DealNotifier notifier, IActivityLogger activityLogger, ILogger<DealExpiryService> logger)
{
    /// <summary>Returns how many deals were expired. Optionally only the user's deals, or one deal.</summary>
    public async Task<int> ExpireDueAsync(Guid? userId, CancellationToken cancellationToken, Guid? dealId = null)
    {
        var now = DateTime.UtcNow;
        var due = db.Set<Deal>()
            .Where(d => d.Status == DealStatus.Open && d.Offers.Any(o => o.Status == OfferStatus.Pending && o.ExpiresAt <= now));
        if (userId is { } user)
        {
            due = due.Where(d => d.BuyerUserId == user || d.SellerUserId == user);
        }

        if (dealId is { } id)
        {
            due = due.Where(d => d.Id == id);
        }

        var deals = await due.Include(d => d.Offers).ToListAsync(cancellationToken);
        if (deals.Count == 0)
        {
            return 0;
        }

        foreach (var deal in deals)
        {
            foreach (var offer in deal.Offers.Where(o => o.Status == OfferStatus.Pending))
            {
                offer.Status = OfferStatus.Expired;
            }

            deal.Status = DealStatus.Expired;
            deal.TurnUserId = null;
            deal.ClosedAt = now;
            deal.LastActivityAt = now;
            deal.Version++;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone acted on one of these deals at the same moment; the next run picks up what's still due.
            db.ChangeTracker.Clear();
            return 0;
        }

        foreach (var deal in deals)
        {
            await activityLogger.LogAsync(
                ActivityEventTypes.DealExpired, null, ActivityTargetTypes.Deal, deal.Id, cancellationToken,
                new { dealId = deal.Id, round = deal.Offers.Max(o => o.Sequence) });
            await notifier.ExpiredAsync(deal, cancellationToken);
        }

        logger.LogInformation("Deal expiry: {Count} deal(s) marked as Expired", deals.Count);
        return deals.Count;
    }
}

/// <summary>Runs <see cref="DealExpiryService"/> for every deal shortly after startup and then every hour.</summary>
public sealed class DealExpiryJob(IServiceScopeFactory scopeFactory, ILogger<DealExpiryJob> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);

            using var timer = new PeriodicTimer(Interval);
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    /// <summary>A failed run is logged and retried at the next interval; it must not stop the API.</summary>
    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<DealExpiryService>().ExpireDueAsync(null, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Deal expiry run failed");
        }
    }
}
