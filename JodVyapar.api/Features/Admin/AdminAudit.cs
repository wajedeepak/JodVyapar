using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JodVyapar.Api.Features.Admin;

/// <summary>Action names stored in AdminAuditLog.Action (max 50 characters).</summary>
public static class AdminActions
{
    public const string SuspendUser = "SuspendUser";
    public const string ReactivateUser = "ReactivateUser";
    public const string HideProduct = "HideProduct";
    public const string RestoreProduct = "RestoreProduct";
    public const string ResolveReport = "ResolveReport";
    public const string CreateCategory = "CreateCategory";
    public const string UpdateCategory = "UpdateCategory";
    public const string ActivateCategory = "ActivateCategory";
    public const string DeactivateCategory = "DeactivateCategory";
    public const string ReorderCategories = "ReorderCategories";
    public const string ExportDeals = "ExportDeals";
    public const string ApproveVerification = "ApproveVerification";
    public const string RejectVerification = "RejectVerification";
}

/// <summary>What an audit entry is about, stored in AdminAuditLog.TargetType (max 20 characters).</summary>
public static class AdminTargets
{
    public const string User = "User";
    public const string Product = "Product";
    public const string Deal = "Deal";
    public const string Report = "Report";
    public const string Category = "Category";
}

/// <summary>
/// One admin action (never a read, except the deal CSV export, which exports identities). Append-only:
/// rows never change, so there is no UpdatedAt or soft delete.
/// </summary>
public class AdminAuditLog
{
    public const int DetailsMaxLength = 300;

    public Guid Id { get; set; }
    public Guid AdminUserId { get; set; }
    public required string Action { get; set; }
    public required string TargetType { get; set; }
    public Guid? TargetId { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; }
}

internal sealed class AdminAuditLogConfiguration : IEntityTypeConfiguration<AdminAuditLog>
{
    public void Configure(EntityTypeBuilder<AdminAuditLog> builder)
    {
        builder.ToTable("AdminAuditLog");
        builder.Property(a => a.Action).HasMaxLength(50).IsUnicode(false);
        builder.Property(a => a.TargetType).HasMaxLength(20).IsUnicode(false);
        builder.Property(a => a.Details).HasMaxLength(AdminAuditLog.DetailsMaxLength);
        builder.HasIndex(a => a.CreatedAt);
        builder.HasIndex(a => new { a.TargetType, a.TargetId });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.AdminUserId).OnDelete(DeleteBehavior.NoAction);
    }
}

/// <summary>
/// Adds audit entries to the current unit of work: they are saved by the caller's SaveChanges, together with
/// the change they describe, so an action and its audit entry succeed or fail together.
/// </summary>
public sealed class AdminAuditWriter(AppDbContext db)
{
    public void Add(Guid adminId, string action, string targetType, Guid? targetId, string? details = null) =>
        db.Add(new AdminAuditLog
        {
            AdminUserId = adminId,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Details = details is { Length: > AdminAuditLog.DetailsMaxLength } ? details[..AdminAuditLog.DetailsMaxLength] : details,
            CreatedAt = DateTime.UtcNow,
        });
}
