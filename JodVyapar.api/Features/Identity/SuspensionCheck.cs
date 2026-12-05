using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace JodVyapar.Api.Features.Identity;

/// <summary>Thrown when a token would be issued to a suspended account; GlobalExceptionHandler turns it into 403 ACCOUNT_SUSPENDED.</summary>
public sealed class AccountSuspendedException(Guid userId) : Exception($"User {userId} is suspended.")
{
    public const string Code = "ACCOUNT_SUSPENDED";
    public const string UserMessage = "This account has been suspended. Contact support.";

    /// <summary>The message with the support address (App:SupportEmail) when one is configured.</summary>
    public static string MessageWithContact(string? supportEmail) =>
        string.IsNullOrWhiteSpace(supportEmail)
            ? UserMessage
            : $"This account has been suspended. Contact support at {supportEmail.Trim()}.";
}

/// <summary>
/// Whether a user may use the API: not suspended and not deleted. Checked on every authenticated request (from
/// the JWT bearer's OnTokenValidated), so suspending a user stops their existing tokens straight away. The
/// answer is cached for 30 seconds per user; <see cref="Forget"/> drops it when an admin suspends or reactivates.
/// </summary>
public sealed class SuspensionCheck(IMemoryCache cache)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

    public async Task<bool> IsBlockedAsync(Guid userId, AppDbContext db, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(Key(userId), out bool blocked))
        {
            return blocked;
        }

        blocked = !await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && !u.IsDeleted && !u.IsSuspended, cancellationToken);
        cache.Set(Key(userId), blocked, CacheFor);
        return blocked;
    }

    public void Forget(Guid userId) => cache.Remove(Key(userId));

    private static string Key(Guid userId) => $"blocked:{userId:N}";
}
