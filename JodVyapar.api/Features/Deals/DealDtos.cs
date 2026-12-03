using FluentValidation;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Common.Validation;

namespace JodVyapar.Api.Features.Deals;

// ===================== Requests =====================

/// <summary>Body of POST /deals: a buyer's quote request. The unit always comes from the product; currency is INR.</summary>
public sealed class QuoteRequest
{
    private readonly string _quality = "";
    private readonly string? _note;

    public Guid? ProductId { get; init; }
    public decimal? Quantity { get; init; }

    /// <summary>Optional. Without it the price is "open" and the seller proposes one in their first counter.</summary>
    public decimal? TargetPrice { get; init; }

    public string Quality { get => _quality; init => _quality = value?.Trim() ?? ""; }
    public string? Note { get => _note; init => _note = TextInput.NullIfBlank(value); }
    public Guid? DeliveryStateId { get; init; }
    public Guid? DeliveryCityId { get; init; }
    public DateOnly? NeededBy { get; init; }
}

public sealed class QuoteRequestValidator : AbstractValidator<QuoteRequest>
{
    public QuoteRequestValidator()
    {
        RuleFor(r => r.ProductId).NotEmpty().WithMessage("Please choose a product.");
        RuleFor(r => r.Quantity).NotNull().WithMessage("Please enter a quantity.").PositiveAmount("Quantity");
        RuleFor(r => r.TargetPrice).PositiveAmount("Target price");
        RuleFor(r => r.Quality).DealQuality();
        RuleFor(r => r.Note).DealNote();
        RuleFor(r => r.DeliveryStateId).NotEmpty().WithMessage("Please choose a delivery state.");
        RuleFor(r => r.DeliveryCityId).NotEmpty().WithMessage("Please choose a delivery city.");
        RuleFor(r => r.NeededBy)
            .Must(d => d >= DealDates.TodayInIndia()).WithMessage("The needed-by date can't be in the past.")
            .When(r => r.NeededBy is not null);
    }
}

/// <summary>Body of POST /deals/{id}/counter. A counter always names a price.</summary>
public sealed class CounterRequest
{
    private readonly string _quality = "";
    private readonly string? _note;

    public decimal? Quantity { get; init; }
    public decimal? Price { get; init; }
    public string Quality { get => _quality; init => _quality = value?.Trim() ?? ""; }
    public string? Note { get => _note; init => _note = TextInput.NullIfBlank(value); }
}

public sealed class CounterRequestValidator : AbstractValidator<CounterRequest>
{
    public CounterRequestValidator()
    {
        RuleFor(r => r.Quantity).NotNull().WithMessage("Please enter a quantity.").PositiveAmount("Quantity");
        RuleFor(r => r.Price).NotNull().WithMessage("Please enter a price per unit.").PositiveAmount("Price");
        RuleFor(r => r.Quality).DealQuality();
        RuleFor(r => r.Note).DealNote();
    }
}

public static class DealBuckets
{
    public const string NeedsMyAction = "needsMyAction";
    public const string WaitingOnThem = "waitingOnThem";
    public const string Finalized = "finalized";
    public const string Closed = "closed";

    public static readonly IReadOnlyList<string> All = [NeedsMyAction, WaitingOnThem, Finalized, Closed];
}

/// <summary>GET /deals?bucket=...&amp;page=...</summary>
public sealed class DealListQuery : PageQuery
{
    /// <summary>needsMyAction (default), waitingOnThem, finalized or closed.</summary>
    public string Bucket { get; init; } = DealBuckets.NeedsMyAction;
}

public sealed class DealListQueryValidator : AbstractValidator<DealListQuery>
{
    public DealListQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.Bucket).Must(b => DealBuckets.All.Contains(b))
            .WithMessage("Bucket must be needsMyAction, waitingOnThem, finalized or closed.");
    }
}

internal static class DealRuleBuilders
{
    public static IRuleBuilderOptions<T, string> DealQuality<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Please describe the quality or specification.")
            .MaximumLength(DealRules.QualityMaxLength).WithMessage($"Quality must be {DealRules.QualityMaxLength} characters or fewer.");

    public static IRuleBuilderOptions<T, string?> DealNote<T>(this IRuleBuilder<T, string?> rule) =>
        rule.MaximumLength(DealRules.NoteMaxLength).WithMessage($"Note must be {DealRules.NoteMaxLength} characters or fewer.");
}

public static class DealDates
{
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

    /// <summary>Today's date in India, for "needed by" checks.</summary>
    public static DateOnly TodayInIndia() => DateOnly.FromDateTime(DateTime.UtcNow + IndiaOffset);
}

// ===================== Responses =====================

/// <summary>The product as it was when the quote was requested.</summary>
public sealed record DealProductDto(
    Guid ProductId,
    string Title,
    string CategoryName,
    string UnitSymbol,
    decimal PriceMin,
    decimal? PriceMax,
    decimal MinOrderQty,
    string? ImageUrl);

/// <summary>
/// Name, company and contact details of the other party. Only ever sent on a Finalized deal (and to admins).
/// </summary>
public sealed record ContactDetailsDto(
    string FullName,
    string CompanyName,
    string Mobile,
    string Email,
    string? Gstin,
    string CityName,
    string StateName);

/// <summary>
/// The other party of a deal. Before finalization only role, location, verification and member-since;
/// <see cref="Contact"/> is null unless the deal is Finalized.
/// </summary>
public sealed record CounterpartyDto(
    string Role,
    string CityName,
    string StateName,
    bool IsEmailVerified,
    bool IsGstinVerified,
    DateTime MemberSince,
    ContactDetailsDto? Contact,
    /// <summary>"GST provided" badge (the number itself only in Contact, after finalization).</summary>
    bool HasGstin,
    /// <summary>"Documents verified" badge. Never the document or its type.</summary>
    bool IsDocumentsVerified);

/// <summary>Quantity, price per unit (null = price open), quality and the total (null while the price is open).</summary>
public sealed record DealTermsDto(decimal Quantity, decimal? PricePerUnit, string Quality, decimal? Total, bool IsBelowMoq);

public sealed record DealOfferDto(
    Guid Id,
    int Sequence,
    string OfferedBy,
    bool IsMine,
    decimal Quantity,
    decimal? PricePerUnit,
    string Quality,
    string? Note,
    bool IsBelowMoq,
    string Status,
    DateTime ExpiresAt,
    DateTime CreatedAt);

/// <summary>One deal in the Deals list.</summary>
public sealed record DealSummaryDto(
    Guid Id,
    string DealNumber,
    string Status,
    string MyRole,
    DealProductDto Product,
    CounterpartyDto Counterparty,
    DealTermsDto CurrentTerms,
    bool IsMyTurn,
    DateTime? ExpiresAt,
    DateTime LastActivityAt,
    DateTime CreatedAt,
    /// <summary>None, Completed or FellThrough (Finalized deals only; None means "awaiting outcome").</summary>
    string Outcome);

/// <summary>GET /deals/{id}: everything a member needs, including the offer history and the actions open to them.</summary>
public sealed record DealDetailDto(
    Guid Id,
    string DealNumber,
    string Status,
    string MyRole,
    DealProductDto Product,
    CounterpartyDto Counterparty,
    DealTermsDto CurrentTerms,
    bool IsMyTurn,
    DateTime? ExpiresAt,
    string DeliveryStateName,
    string DeliveryCityName,
    DateOnly? NeededBy,
    int CounterCount,
    int CountersLeft,
    IReadOnlyList<string> AvailableActions,
    IReadOnlyList<DealOfferDto> Offers,
    DealTermsDto? Agreed,
    DateTime? FinalizedAt,
    DateTime? ClosedAt,
    DateTime LastActivityAt,
    DateTime CreatedAt,
    /// <summary>Set when JodVyapar closed the deal (e.g. "Closed by JodVyapar."). Never identifies anyone.</summary>
    string? CloseReason,
    DealOutcomeDto Outcome);

/// <summary>
/// The outcome of a Finalized deal. Status None, Completed or FellThrough; SetBy is "Buyer" or "Seller" and IsMine
/// says whether the viewer set it. CanSet: the viewer may set or change it (Finalized deals only).
/// </summary>
public sealed record DealOutcomeDto(string Status, string? Reason, string? SetBy, bool IsMine, DateTime? SetAt, bool CanSet);

/// <summary>POST /deals: the deal, and whether it already existed (an open deal for this buyer and product).</summary>
public sealed record QuoteRequestResultDto(bool Existing, DealDetailDto Deal);

public sealed record AttentionCountDto(int Count);
