using FluentValidation;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Features.Deals;

/// <summary>Body of POST /deals/{id}/outcome. Either party of a Finalized deal; last write wins.</summary>
public sealed class DealOutcomeRequest
{
    private readonly string? _reason;

    /// <summary>Completed or FellThrough.</summary>
    public string? Outcome { get; init; }

    /// <summary>Required for FellThrough, optional for Completed. Max 200; no contact details.</summary>
    public string? Reason { get => _reason; init => _reason = TextInput.NullIfBlank(value); }

    public DealOutcome? ParsedOutcome =>
        Enum.TryParse<DealOutcome>(Outcome?.Trim(), ignoreCase: true, out var o) && o != DealOutcome.None && !int.TryParse(Outcome, out _) ? o : null;
}

public sealed class DealOutcomeRequestValidator : AbstractValidator<DealOutcomeRequest>
{
    public DealOutcomeRequestValidator()
    {
        RuleFor(r => r.Outcome)
            .Must((r, _) => r.ParsedOutcome is not null).WithMessage("Please choose Completed or FellThrough.");
        RuleFor(r => r.Reason)
            .NotEmpty().WithMessage("Please say briefly why the deal fell through.")
            .When(r => r.ParsedOutcome == DealOutcome.FellThrough);
        RuleFor(r => r.Reason)
            .MaximumLength(DealRules.OutcomeReasonMaxLength).WithMessage($"The reason must be {DealRules.OutcomeReasonMaxLength} characters or fewer.");
    }
}

/// <summary>
/// Sends one "Did this deal go through?" email to both parties of each Finalized deal that has had no outcome for
/// Deals:OutcomeReminderDays, and records it on the deal so it is never sent twice. One deal failing doesn't stop
/// the others.
/// </summary>
public sealed class DealOutcomeReminderService(
    AppDbContext db,
    DealNotifier notifier,
    IOptions<DealOptions> options,
    ILogger<DealOutcomeReminderService> logger)
{
    private const int BatchSize = 200;

    /// <summary>Returns how many deals were reminded.</summary>
    public async Task<int> SendDueAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var cutoff = now.AddDays(-options.Value.OutcomeReminderDays);
        var due = await db.Set<Deal>().AsNoTracking()
            .Where(d => d.Status == DealStatus.Finalized && d.Outcome == DealOutcome.None && d.OutcomeReminderSentAt == null && d.FinalizedAt <= cutoff)
            .OrderBy(d => d.FinalizedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var sent = 0;
        foreach (var deal in due)
        {
            try
            {
                // Claim the reminder first (only one claim can succeed), so a second instance or run never sends it again.
                var claimed = await db.Set<Deal>()
                    .Where(d => d.Id == deal.Id && d.OutcomeReminderSentAt == null && d.Outcome == DealOutcome.None)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.OutcomeReminderSentAt, now), cancellationToken);
                if (claimed == 0)
                {
                    continue;
                }

                await notifier.OutcomeReminderAsync(deal, cancellationToken);
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Couldn't send the outcome reminder for deal {DealId}", deal.Id);
            }
        }

        if (sent > 0)
        {
            logger.LogInformation("Deal outcome reminders: {Count} deal(s) reminded", sent);
        }

        return sent;
    }
}

/// <summary>Runs <see cref="DealOutcomeReminderService"/> shortly after startup and then every hour.</summary>
public sealed class DealOutcomeReminderJob(IServiceScopeFactory scopeFactory, ILogger<DealOutcomeReminderJob> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);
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
            await scope.ServiceProvider.GetRequiredService<DealOutcomeReminderService>().SendDueAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Deal outcome reminder run failed");
        }
    }
}
