using JodVyapar.Api.Features.Catalog;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JodVyapar.Api.Features.Deals;

/// <summary>Open until accepted (Finalized), declined, cancelled or expired. Every status but Open is final.</summary>
public enum DealStatus
{
    Open,
    Finalized,
    Declined,
    Cancelled,
    Expired,
}

/// <summary>
/// What happened after a deal was finalized, as reported by either party (last write wins). Only a Finalized
/// deal has anything but None. The deal's Status never changes because of it.
/// </summary>
public enum DealOutcome
{
    None,
    Completed,
    FellThrough,
}

/// <summary>Only the latest offer of an Open deal is Pending; every earlier one is Superseded.</summary>
public enum OfferStatus
{
    Pending,
    Accepted,
    Superseded,
    Declined,
    Expired,

    /// <summary>The deal was cancelled while this offer was waiting for an answer.</summary>
    Withdrawn,
}

/// <summary>
/// A buyer's quote request on a product and the negotiation that follows (see <see cref="DealRules"/>).
/// The product fields are a snapshot at request time, so editing the product never changes a deal.
/// No soft delete: deals are records of what two businesses agreed.
/// </summary>
public class Deal : AuditableEntity
{
    /// <summary>"JV-000123", assigned by the database (sequence default).</summary>
    public string DealNumber { get; set; } = null!;

    public Guid ProductId { get; set; }
    public Guid BuyerUserId { get; set; }
    public Guid SellerUserId { get; set; }

    public DealStatus Status { get; set; } = DealStatus.Open;

    /// <summary>Whose move it is; null once the deal is closed.</summary>
    public Guid? TurnUserId { get; set; }

    /// <summary>Counter-offers made so far (the first request doesn't count).</summary>
    public int CounterCount { get; set; }

    public Guid DeliveryStateId { get; set; }
    public State DeliveryState { get; set; } = null!;

    public Guid DeliveryCityId { get; set; }
    public City DeliveryCity { get; set; } = null!;

    public DateOnly? NeededBy { get; set; }

    // ---- Product snapshot ----
    public required string ProductTitle { get; set; }
    public Guid ProductCategoryId { get; set; }

    /// <summary>"Textiles › Yarn &amp; Fibre".</summary>
    public required string ProductCategoryName { get; set; }

    public Guid UnitId { get; set; }
    public required string UnitSymbol { get; set; }
    public decimal ProductPriceMin { get; set; }
    public decimal? ProductPriceMax { get; set; }
    public decimal ProductMinOrderQty { get; set; }
    public Guid? ProductImageId { get; set; }

    // ---- Agreed terms (set when finalized) ----
    public decimal? AgreedQuantity { get; set; }
    public decimal? AgreedPrice { get; set; }
    public string? AgreedQuality { get; set; }

    /// <summary>Concurrency token, bumped by the service on every change.</summary>
    public int Version { get; set; }

    public DateTime LastActivityAt { get; set; }
    public DateTime? FinalizedAt { get; set; }

    /// <summary>When the deal was declined, cancelled or expired.</summary>
    public DateTime? ClosedAt { get; set; }

    /// <summary>Set when JodVyapar closes the deal (e.g. a party was suspended). Never contains identities.</summary>
    public string? CloseReason { get; set; }

    // ---- Outcome (Finalized deals only) ----
    public DealOutcome Outcome { get; set; } = DealOutcome.None;

    /// <summary>Required for FellThrough, optional for Completed (max 200, passes ContactInfoFilter).</summary>
    public string? OutcomeReason { get; set; }

    public Guid? OutcomeSetByUserId { get; set; }
    public DateTime? OutcomeSetAt { get; set; }

    /// <summary>When the one "Did this deal go through?" reminder was sent (see DealOutcomeReminderJob).</summary>
    public DateTime? OutcomeReminderSentAt { get; set; }

    public List<DealOffer> Offers { get; set; } = [];

    public bool IsMember(Guid userId) => userId == BuyerUserId || userId == SellerUserId;

    public Guid OtherParty(Guid userId) => userId == BuyerUserId ? SellerUserId : BuyerUserId;
}

/// <summary>
/// One turn in a deal: quantity, price per unit (INR), quality and a short note. Nothing else is negotiable.
/// PricePerUnit is null only on the buyer's first offer, meaning "please quote a price".
/// </summary>
public class DealOffer
{
    public Guid Id { get; set; }
    public Guid DealId { get; set; }
    public Deal Deal { get; set; } = null!;

    public Guid OfferedByUserId { get; set; }

    /// <summary>1 for the quote request, then 2, 3, ...</summary>
    public int Sequence { get; set; }

    public decimal Quantity { get; set; }
    public decimal? PricePerUnit { get; set; }
    public required string Quality { get; set; }
    public string? Note { get; set; }

    /// <summary>Quantity below the product's minimum order at request time. Allowed, but flagged.</summary>
    public bool IsBelowMoq { get; set; }

    public OfferStatus Status { get; set; } = OfferStatus.Pending;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

internal sealed class DealConfiguration : IEntityTypeConfiguration<Deal>
{
    public void Configure(EntityTypeBuilder<Deal> builder)
    {
        builder.ToTable("Deals");

        builder.Property(d => d.DealNumber).HasMaxLength(12).IsUnicode(false).ValueGeneratedOnAdd()
            .HasDefaultValueSql("CONCAT('JV-', REPLICATE('0', 6 - LEN(CAST(NEXT VALUE FOR dbo.DealNumberSequence AS varchar(9)))), NEXT VALUE FOR dbo.DealNumberSequence)");
        builder.HasIndex(d => d.DealNumber).IsUnique();

        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(d => d.ProductTitle).HasMaxLength(120);
        builder.Property(d => d.ProductCategoryName).HasMaxLength(250);
        builder.Property(d => d.UnitSymbol).HasMaxLength(20);
        builder.Property(d => d.ProductPriceMin).HasPrecision(12, 2);
        builder.Property(d => d.ProductPriceMax).HasPrecision(12, 2);
        builder.Property(d => d.ProductMinOrderQty).HasPrecision(12, 2);
        builder.Property(d => d.AgreedQuantity).HasPrecision(12, 2);
        builder.Property(d => d.AgreedPrice).HasPrecision(12, 2);
        builder.Property(d => d.AgreedQuality).HasMaxLength(DealRules.QualityMaxLength);
        builder.Property(d => d.Version).IsConcurrencyToken();
        builder.Property(d => d.CloseReason).HasMaxLength(200);
        builder.Property(d => d.Outcome).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(d => d.OutcomeReason).HasMaxLength(DealRules.OutcomeReasonMaxLength);

        builder.HasOne<Product>().WithMany().HasForeignKey(d => d.ProductId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.BuyerUserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.SellerUserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.OutcomeSetByUserId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(d => d.DeliveryState).WithMany().HasForeignKey(d => d.DeliveryStateId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne(d => d.DeliveryCity).WithMany().HasForeignKey(d => d.DeliveryCityId).OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(d => new { d.BuyerUserId, d.Status });
        builder.HasIndex(d => new { d.SellerUserId, d.Status });
        builder.HasIndex(d => new { d.ProductId, d.BuyerUserId, d.Status });
        builder.HasIndex(d => d.CreatedAt);
        builder.HasIndex(d => d.FinalizedAt).HasFilter("[FinalizedAt] IS NOT NULL");
        builder.HasIndex(d => new { d.ClosedAt, d.Status }).HasFilter("[ClosedAt] IS NOT NULL");
        builder.HasIndex(d => new { d.ProductId, d.BuyerUserId }).IsUnique().HasFilter("[Status] = 'Open'")
            .HasDatabaseName("UX_Deals_ProductId_BuyerUserId_Open");
    }
}

internal sealed class DealOfferConfiguration : IEntityTypeConfiguration<DealOffer>
{
    public void Configure(EntityTypeBuilder<DealOffer> builder)
    {
        builder.ToTable("DealOffers");

        builder.Property(o => o.Quantity).HasPrecision(12, 2);
        builder.Property(o => o.PricePerUnit).HasPrecision(12, 2);
        builder.Property(o => o.Quality).HasMaxLength(DealRules.QualityMaxLength);
        builder.Property(o => o.Note).HasMaxLength(DealRules.NoteMaxLength);
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);

        builder.HasOne(o => o.Deal).WithMany(d => d.Offers).HasForeignKey(o => o.DealId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.OfferedByUserId).OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(o => new { o.DealId, o.Sequence }).IsUnique();
        builder.HasIndex(o => new { o.Status, o.ExpiresAt });
    }
}
