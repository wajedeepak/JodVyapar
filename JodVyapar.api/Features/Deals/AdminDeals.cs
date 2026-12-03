using FluentValidation;
using JodVyapar.Api.Common;
using JodVyapar.Api.Common.Activity;
using JodVyapar.Api.Common.Paging;
using JodVyapar.Api.Common.Results;
using JodVyapar.Api.Common.Text;
using JodVyapar.Api.Features.Identity;
using JodVyapar.Api.Features.Reference;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace JodVyapar.Api.Features.Deals;

// ===================== DTOs =====================

/// <summary>GET /admin/deals filters. Dates are on CreatedAt (UTC days, inclusive); category may be a parent or a subcategory.</summary>
public sealed class AdminDealQuery : PageQuery
{
    private readonly string? _dealNumber;
    private readonly string? _party;

    public string? Status { get; init; }

    /// <summary>Created on or after this IST day.</summary>
    public DateOnly? From { get; init; }

    /// <summary>Created on or before this IST day.</summary>
    public DateOnly? To { get; init; }

    public Guid? CategoryId { get; init; }

    /// <summary>Delivery state.</summary>
    public Guid? StateId { get; init; }

    /// <summary>Part of a deal number, e.g. "JV-0001" or "123".</summary>
    public string? DealNumber { get => _dealNumber; init => _dealNumber = TextInput.NullIfBlank(value); }

    /// <summary>Name, company or email of the buyer or the seller (contains).</summary>
    public string? Party { get => _party; init => _party = TextInput.NullIfBlank(value); }

    public DealStatus? ParsedStatus => Enum.TryParse<DealStatus>(Status, ignoreCase: true, out var s) ? s : null;

    /// <summary>None (finalized, not reported), Completed or FellThrough. Implies Finalized.</summary>
    public string? Outcome { get; init; }

    public DealOutcome? ParsedOutcome =>
        Enum.TryParse<DealOutcome>(Outcome, ignoreCase: true, out var o) && !int.TryParse(Outcome, out _) ? o : null;
}

public sealed class AdminDealQueryValidator : AbstractValidator<AdminDealQuery>
{
    public AdminDealQueryValidator()
    {
        this.AddPagingRules();
        RuleFor(q => q.Status).Must((q, _) => q.ParsedStatus is not null)
            .WithMessage("Status must be Open, Finalized, Declined, Cancelled or Expired.")
            .When(q => !string.IsNullOrWhiteSpace(q.Status));
        RuleFor(q => q.Outcome).Must((q, _) => q.ParsedOutcome is not null)
            .WithMessage("Outcome must be None, Completed or FellThrough.")
            .When(q => !string.IsNullOrWhiteSpace(q.Outcome));
        RuleFor(q => q.To).Must((q, to) => to >= q.From).WithMessage("The end date can't be before the start date.")
            .When(q => q.From is not null && q.To is not null);
        RuleFor(q => q.DealNumber).MaximumLength(20).WithMessage("Deal number must be 20 characters or fewer.");
        RuleFor(q => q.Party).MaximumLength(100).WithMessage("Search text must be 100 characters or fewer.");
    }
}

/// <summary>A deal party with everything an admin may see.</summary>
public sealed record AdminPartyDto(
    Guid UserId,
    string Role,
    string FullName,
    string CompanyName,
    string Mobile,
    string Email,
    string? Gstin,
    string CityName,
    string StateName,
    bool IsEmailVerified,
    bool IsGstinVerified,
    DateTime MemberSince,
    bool IsDocumentsVerified);

public sealed record AdminOfferDto(
    Guid Id,
    int Sequence,
    string OfferedBy,
    Guid OfferedByUserId,
    decimal Quantity,
    decimal? PricePerUnit,
    string Quality,
    string? Note,
    bool IsBelowMoq,
    string Status,
    DateTime ExpiresAt,
    DateTime CreatedAt);

public sealed record AdminDealListItemDto(
    Guid Id,
    string DealNumber,
    string Status,
    DealProductDto Product,
    AdminPartyDto Buyer,
    AdminPartyDto Seller,
    DealTermsDto CurrentTerms,
    DealTermsDto? Agreed,
    string DeliveryStateName,
    string DeliveryCityName,
    int CounterCount,
    DateTime CreatedAt,
    DateTime LastActivityAt,
    DateTime? FinalizedAt,
    DateTime? ClosedAt,
    string Outcome);

public sealed record AdminDealDetailDto(
    Guid Id,
    string DealNumber,
    string Status,
    DealProductDto Product,
    AdminPartyDto Buyer,
    AdminPartyDto Seller,
    DealTermsDto CurrentTerms,
    DealTermsDto? Agreed,
    string DeliveryStateName,
    string DeliveryCityName,
    DateOnly? NeededBy,
    int CounterCount,
    Guid? TurnUserId,
    IReadOnlyList<AdminOfferDto> Offers,
    DateTime CreatedAt,
    DateTime LastActivityAt,
    DateTime? FinalizedAt,
    DateTime? ClosedAt,
    string? CloseReason,
    string Outcome,
    string? OutcomeReason,
    string? OutcomeSetBy,
    DateTime? OutcomeSetAt,
    IReadOnlyList<AdminOutcomeChangeDto> OutcomeHistory);

/// <summary>One OutcomeSet event: who changed the outcome of a finalized deal, from what, to what.</summary>
public sealed record AdminOutcomeChangeDto(string SetBy, Guid SetByUserId, string? Previous, string? Outcome, DateTime At);

// ===================== Service =====================

/// <summary>Read-only views of every deal, with full identities, for admins.</summary>
public sealed class AdminDealService(AppDbContext db, DealMapper mapper)
{
    public async Task<PagedResult<AdminDealListItemDto>> ListAsync(AdminDealQuery query, CancellationToken cancellationToken)
    {
        var deals = Filter(query);
        var total = await deals.CountAsync(cancellationToken);
        var page = await deals
            .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id)
            .Skip(query.Skip).Take(query.PageSize)
            .Include(d => d.Offers).Include(d => d.DeliveryState).Include(d => d.DeliveryCity)
            .ToListAsync(cancellationToken);

        var parties = await mapper.LoadPartiesAsync(page.SelectMany(d => new[] { d.BuyerUserId, d.SellerUserId }), cancellationToken);
        var items = page.Select(d => new AdminDealListItemDto(
            d.Id,
            d.DealNumber,
            d.Status.ToString(),
            DealMapper.Product(d),
            Party(parties[d.BuyerUserId], DealMapper.BuyerRole),
            Party(parties[d.SellerUserId], DealMapper.SellerRole),
            DealMapper.Terms(DealMapper.LatestOffer(d)),
            DealMapper.Agreed(d),
            d.DeliveryState.Name,
            d.DeliveryCity.Name,
            d.CounterCount,
            d.CreatedAt,
            d.LastActivityAt,
            d.FinalizedAt,
            d.ClosedAt,
            d.Outcome.ToString())).ToList();
        return new PagedResult<AdminDealListItemDto>(items, query.Page, query.PageSize, total);
    }

    /// <summary>The deals matching the list filters. Dates are whole IST days, like the metrics.</summary>
    private IQueryable<Deal> Filter(AdminDealQuery query)
    {
        var deals = db.Set<Deal>().AsNoTracking();
        if (query.ParsedStatus is { } status)
        {
            deals = deals.Where(d => d.Status == status);
        }

        if (query.ParsedOutcome is { } outcome)
        {
            deals = deals.Where(d => d.Status == DealStatus.Finalized && d.Outcome == outcome);
        }

        if (query.From is { } from)
        {
            var start = new Admin.AdminPeriod(from, from).Start;
            deals = deals.Where(d => d.CreatedAt >= start);
        }

        if (query.To is { } to)
        {
            var end = new Admin.AdminPeriod(to, to).End;
            deals = deals.Where(d => d.CreatedAt < end);
        }

        if (query.CategoryId is { } categoryId)
        {
            var categories = db.Set<Category>().Where(c => c.Id == categoryId || c.ParentId == categoryId).Select(c => c.Id);
            deals = deals.Where(d => categories.Contains(d.ProductCategoryId));
        }

        if (query.StateId is { } stateId)
        {
            deals = deals.Where(d => d.DeliveryStateId == stateId);
        }

        if (query.DealNumber is { } number)
        {
            deals = deals.Where(d => d.DealNumber.Contains(number));
        }

        if (query.Party is { } party)
        {
            var users = db.Users.IgnoreQueryFilters()
                .Where(u => u.FullName.Contains(party) || u.Email!.Contains(party) || (u.CompanyProfile != null && u.CompanyProfile.CompanyName.Contains(party)))
                .Select(u => u.Id);
            deals = deals.Where(d => users.Contains(d.BuyerUserId) || users.Contains(d.SellerUserId));
        }

        return deals;
    }

    public const int ExportMaxRows = 5000;

    /// <summary>
    /// The filtered deals as CSV (newest first, at most <see cref="ExportMaxRows"/>), with a header row. Cells that a
    /// spreadsheet would run as a formula (starting with = + - @, tab or carriage return) are prefixed with '.
    /// </summary>
    public async Task<(string Csv, int Rows)> ExportCsvAsync(AdminDealQuery query, CancellationToken cancellationToken, int maxRows = ExportMaxRows)
    {
        var rows = await Filter(query)
            .OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id)
            .Take(maxRows)
            .Select(d => new
            {
                d.DealNumber,
                d.Status,
                d.CreatedAt,
                d.FinalizedAt,
                d.ProductTitle,
                d.ProductCategoryName,
                d.AgreedQuantity,
                d.UnitSymbol,
                d.AgreedPrice,
                d.BuyerUserId,
                d.SellerUserId,
                d.Outcome,
                d.OutcomeReason,
            })
            .ToListAsync(cancellationToken);

        var parties = await mapper.LoadPartiesAsync(rows.SelectMany(r => new[] { r.BuyerUserId, r.SellerUserId }), cancellationToken);
        var csv = new System.Text.StringBuilder();
        AppendRow(csv,
        [
            "Deal number", "Status", "Created (UTC)", "Finalized (UTC)", "Product", "Category", "Agreed quantity", "Unit",
            "Price per unit (INR)", "Total (INR)", "Buyer company", "Buyer city", "Buyer state", "Seller company", "Seller city", "Seller state",
            "Outcome", "Outcome reason",
        ]);
        foreach (var r in rows)
        {
            var buyer = parties.GetValueOrDefault(r.BuyerUserId);
            var seller = parties.GetValueOrDefault(r.SellerUserId);
            AppendRow(csv,
            [
                r.DealNumber,
                r.Status.ToString(),
                r.CreatedAt.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                r.FinalizedAt?.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "",
                r.ProductTitle,
                r.ProductCategoryName,
                Number(r.AgreedQuantity),
                r.UnitSymbol,
                Number(r.AgreedPrice),
                Number(r.AgreedQuantity is { } quantity ? DealMapper.Total(quantity, r.AgreedPrice) : null),
                buyer?.CompanyName ?? "",
                buyer?.CityName ?? "",
                buyer?.StateName ?? "",
                seller?.CompanyName ?? "",
                seller?.CityName ?? "",
                seller?.StateName ?? "",
                r.Status == DealStatus.Finalized ? OutcomeLabel(r.Outcome) : "",
                r.OutcomeReason ?? "",
            ]);
        }

        return (csv.ToString(), rows.Count);
    }

    public static string OutcomeLabel(DealOutcome outcome) => outcome switch
    {
        DealOutcome.Completed => "Completed",
        DealOutcome.FellThrough => "Fell through",
        _ => "Not reported",
    };

    private static string Number(decimal? value) => value?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "";

    private static void AppendRow(System.Text.StringBuilder csv, IEnumerable<string> cells)
    {
        csv.AppendJoin(',', cells.Select(CsvCell));
        csv.Append("\r\n");
    }

    /// <summary>Neutralises spreadsheet formulas (= + - @ tab CR at the start), then quotes the cell when needed.</summary>
    public static string CsvCell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    public async Task<AdminDealDetailDto?> GetAsync(Guid dealId, CancellationToken cancellationToken)
    {
        if (await LoadAsync(dealId, cancellationToken) is not var (d, buyer, seller))
        {
            return null;
        }

        return new AdminDealDetailDto(
            d.Id,
            d.DealNumber,
            d.Status.ToString(),
            DealMapper.Product(d),
            buyer,
            seller,
            DealMapper.Terms(DealMapper.LatestOffer(d)),
            DealMapper.Agreed(d),
            d.DeliveryState.Name,
            d.DeliveryCity.Name,
            d.NeededBy,
            d.CounterCount,
            d.TurnUserId,
            d.Offers.OrderBy(o => o.Sequence).Select(o => new AdminOfferDto(
                o.Id, o.Sequence, DealMapper.RoleOf(d, o.OfferedByUserId), o.OfferedByUserId, o.Quantity, o.PricePerUnit,
                o.Quality, o.Note, o.IsBelowMoq, o.Status.ToString(), o.ExpiresAt, o.CreatedAt)).ToList(),
            d.CreatedAt,
            d.LastActivityAt,
            d.FinalizedAt,
            d.ClosedAt,
            d.CloseReason,
            d.Outcome.ToString(),
            d.OutcomeReason,
            d.OutcomeSetByUserId is { } setBy ? DealMapper.RoleOf(d, setBy) : null,
            d.OutcomeSetAt,
            await OutcomeHistoryAsync(d, cancellationToken));
    }

    /// <summary>Every OutcomeSet event of the deal, oldest first (metadata: previous and new outcome).</summary>
    private async Task<IReadOnlyList<AdminOutcomeChangeDto>> OutcomeHistoryAsync(Deal deal, CancellationToken cancellationToken)
    {
        var events = await db.Set<ActivityEvent>().AsNoTracking()
            .Where(e => e.EventType == ActivityEventTypes.OutcomeSet && e.TargetType == ActivityTargetTypes.Deal && e.TargetId == deal.Id)
            .OrderBy(e => e.CreatedAt)
            .Select(e => new { e.ActorUserId, e.Metadata, e.CreatedAt })
            .ToListAsync(cancellationToken);

        return events.Where(e => e.ActorUserId is not null).Select(e =>
        {
            string? previous = null, outcome = null;
            if (e.Metadata is { } json)
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(json);
                    previous = doc.RootElement.TryGetProperty("previous", out var p) ? p.GetString() : null;
                    outcome = doc.RootElement.TryGetProperty("outcome", out var o) ? o.GetString() : null;
                }
                catch (System.Text.Json.JsonException)
                {
                    // Malformed metadata: show the change without values.
                }
            }

            return new AdminOutcomeChangeDto(DealMapper.RoleOf(deal, e.ActorUserId!.Value), e.ActorUserId.Value, previous, outcome, e.CreatedAt);
        }).ToList();
    }

    private async Task<(Deal Deal, AdminPartyDto Buyer, AdminPartyDto Seller)?> LoadAsync(Guid dealId, CancellationToken cancellationToken)
    {
        var deal = await db.Set<Deal>().AsNoTracking()
            .Include(d => d.Offers).Include(d => d.DeliveryState).Include(d => d.DeliveryCity)
            .FirstOrDefaultAsync(d => d.Id == dealId, cancellationToken);
        if (deal is null)
        {
            return null;
        }

        var parties = await mapper.LoadPartiesAsync([deal.BuyerUserId, deal.SellerUserId], cancellationToken);
        return (deal, Party(parties[deal.BuyerUserId], DealMapper.BuyerRole), Party(parties[deal.SellerUserId], DealMapper.SellerRole));
    }

    private static AdminPartyDto Party(DealParty p, string role) => AdminDeals.Party(p, role);
}

public static class AdminDeals
{
    /// <summary>A deal party with everything an admin may see.</summary>
    public static AdminPartyDto Party(DealParty p, string role) => new(
        p.UserId, role, p.FullName, p.CompanyName, p.Mobile, p.Email, p.Gstin, p.CityName, p.StateName,
        p.IsEmailVerified, p.IsGstinVerified, p.MemberSince, p.IsDocumentsVerified);
}

// ===================== Controller =====================

/// <summary>Admin views of every deal, with full identities. Admin role only.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.RequireAdmin)]
[Route(ApiRoutes.Prefix + "/admin/deals")]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminDealsController(AdminDealService deals, DealSummaryService summaries, Admin.AdminAuditWriter audit, AppDbContext db) : ListingControllerBase
{
    protected override (string Title, string Detail) NotFoundMessage => ("Deal not found.", "This deal doesn't exist.");

    [HttpGet]
    [ProducesResponseType<PagedResult<AdminDealListItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List([FromQuery] AdminDealQuery query, CancellationToken cancellationToken) =>
        Ok(await deals.ListAsync(query, cancellationToken));

    /// <summary>
    /// The filtered deals as CSV (same filters as the list, at most 5,000 rows, formula-safe). It contains company
    /// names, so the export is written to the admin audit log.
    /// </summary>
    [HttpGet("export.csv")]
    [Produces("text/csv")]
    [ProducesResponseType<string>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Export([FromQuery] AdminDealQuery query, CancellationToken cancellationToken)
    {
        var (csv, rows) = await deals.ExportCsvAsync(query, cancellationToken);
        audit.Add(CurrentUserId, Admin.AdminActions.ExportDeals, Admin.AdminTargets.Deal, null, $"{rows} row(s); {Request.QueryString}");
        await db.SaveChangesAsync(cancellationToken);

        var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"jodvyapar-deals-{Admin.AdminPeriod.TodayInIndia():yyyy-MM-dd}.csv");
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<AdminDealDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        await deals.GetAsync(id, cancellationToken) is { } deal
            ? Ok(deal)
            : Problem(statusCode: StatusCodes.Status404NotFound, title: NotFoundMessage.Title, detail: NotFoundMessage.Detail);

    /// <summary>A finalized deal in one record (the same model as the PDF at GET deals/{id}/summary.pdf). 409 for other deals.</summary>
    [HttpGet("{id:guid}/summary")]
    [ProducesResponseType<DealSummaryModel>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Summary(Guid id, CancellationToken cancellationToken)
    {
        var (access, summary) = await summaries.GetAsync(id, memberId: null, cancellationToken);
        return access switch
        {
            DealSummaryAccess.NotFound => ToResponse(ServiceResult<NoValue>.NotFound()),
            DealSummaryAccess.NotFinalized => ToResponse(ServiceResult<NoValue>.Fail(ServiceProblem.Conflict(
                DealErrorCodes.NotFinalized, "This deal isn't finalized.", "A summary is only available for finalized deals."))),
            _ => Ok(summary),
        };
    }
}
