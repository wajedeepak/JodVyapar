using System.Globalization;
using JodVyapar.Api.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace JodVyapar.Api.Features.Deals;

/// <summary>
/// A finalized deal in one record: the admin summary JSON (GET admin/deals/{id}/summary) and the PDF
/// (GET deals/{id}/summary.pdf, for both parties and admins) are built from it. Full identities: it only
/// exists for Finalized deals, when both parties may see each other.
/// </summary>
public sealed record DealSummaryModel(
    string DealNumber,
    DateTime RequestedAt,
    DateTime FinalizedAt,
    DealProductDto Product,
    decimal AgreedQuantity,
    string UnitSymbol,
    decimal AgreedPrice,
    string AgreedQuality,
    decimal TotalValue,
    string Currency,
    AdminPartyDto Buyer,
    AdminPartyDto Seller,
    int Rounds,
    string DeliveryStateName,
    string DeliveryCityName,
    DateOnly? NeededBy,
    /// <summary>None, Completed or FellThrough.</summary>
    string Outcome,
    string? OutcomeReason);

public enum DealSummaryAccess
{
    Ok,
    NotFound,
    NotFinalized,
}

/// <summary>Loads <see cref="DealSummaryModel"/>. A member sees only their own deals; admins pass no viewer.</summary>
public sealed class DealSummaryService(AppDbContext db, DealMapper mapper)
{
    /// <param name="memberId">The signed-in member, or null for an admin (any deal).</param>
    public async Task<(DealSummaryAccess Access, DealSummaryModel? Summary)> GetAsync(Guid dealId, Guid? memberId, CancellationToken cancellationToken)
    {
        var deals = db.Set<Deal>().AsNoTracking();
        if (memberId is { } member)
        {
            deals = deals.Where(d => d.BuyerUserId == member || d.SellerUserId == member);
        }

        var d = await deals
            .Include(x => x.Offers).Include(x => x.DeliveryState).Include(x => x.DeliveryCity)
            .FirstOrDefaultAsync(x => x.Id == dealId, cancellationToken);
        if (d is null)
        {
            return (DealSummaryAccess.NotFound, null);
        }

        if (d is not { Status: DealStatus.Finalized, AgreedQuantity: { } quantity, AgreedPrice: { } price, AgreedQuality: { } quality, FinalizedAt: { } finalizedAt })
        {
            return (DealSummaryAccess.NotFinalized, null);
        }

        var parties = await mapper.LoadPartiesAsync([d.BuyerUserId, d.SellerUserId], cancellationToken);
        return (DealSummaryAccess.Ok, new DealSummaryModel(
            d.DealNumber,
            d.CreatedAt,
            finalizedAt,
            DealMapper.Product(d),
            quantity,
            d.UnitSymbol,
            price,
            quality,
            DealMapper.Total(quantity, price)!.Value,
            "INR",
            AdminDeals.Party(parties[d.BuyerUserId], DealMapper.BuyerRole),
            AdminDeals.Party(parties[d.SellerUserId], DealMapper.SellerRole),
            d.Offers.Count,
            d.DeliveryState.Name,
            d.DeliveryCity.Name,
            d.NeededBy,
            d.Outcome.ToString(),
            d.OutcomeReason));
    }
}

/// <summary>
/// Renders <see cref="DealSummaryModel"/> as an A4 PDF with QuestPDF (Community licence, set in Program.cs). Fonts
/// are the bundled Noto Sans and Noto Sans Devanagari (SIL OFL, Assets/Fonts), so the rupee sign and Hindi names
/// render the same on every server; system fonts are never used. Generated on request, never stored.
/// </summary>
public static class DealSummaryPdf
{
    public const string Footer =
        "Terms recorded on JodVyapar. JodVyapar is not a party to this transaction. Tax treatment and payment terms are as agreed between the parties.";

    private const string Latin = "Noto Sans";
    private const string Devanagari = "Noto Sans Devanagari";

    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);
    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    private static readonly Lazy<bool> Fonts = new(RegisterFonts);

    private static readonly Color Ink = Color.FromHex("#1F2937");
    private static readonly Color Muted = Color.FromHex("#6B7280");
    private static readonly Color Brand = Color.FromHex("#0F766E");
    private static readonly Color Line = Color.FromHex("#E5E7EB");

    public static string FileName(string dealNumber) => $"JodVyapar-Deal-{dealNumber}.pdf";

    public static byte[] Render(DealSummaryModel s, DateTime generatedAtUtc) => Build(s, generatedAtUtc).GeneratePdf();

    /// <summary>The document, for <see cref="Render"/> (and image previews in tests).</summary>
    public static IDocument Build(DealSummaryModel s, DateTime generatedAtUtc)
    {
        _ = Fonts.Value;

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontFamily(Latin, Devanagari).FontSize(10).FontColor(Ink).LineHeight(1.3f));

            page.Header().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Text("JodVyapar").FontSize(20).Bold().FontColor(Brand);
                    row.RelativeItem().AlignRight().Column(right =>
                    {
                        right.Item().AlignRight().Text("Deal summary").FontSize(12).SemiBold();
                        right.Item().AlignRight().Text($"Reference {s.DealNumber}").FontColor(Muted);
                        right.Item().AlignRight().Text($"Finalized {Ist(s.FinalizedAt)}").FontColor(Muted);
                    });
                });
                col.Item().PaddingTop(8).LineHorizontal(1).LineColor(Line);
            });

            page.Content().PaddingVertical(12).Column(col =>
            {
                col.Spacing(14);

                Section(col.Item(), "Product", c =>
                {
                    c.Item().Text(s.Product.Title).SemiBold().FontSize(12);
                    Field(c, "Category", s.Product.CategoryName);
                    Field(c, "Unit", s.UnitSymbol);
                });

                Section(col.Item(), "Agreed terms", c =>
                {
                    Field(c, "Quantity", $"{Number(s.AgreedQuantity)} {s.UnitSymbol}");
                    Field(c, "Price per unit", $"{Rupees(s.AgreedPrice)} per {s.UnitSymbol}");
                    Field(c, "Total value", Rupees(s.TotalValue), bold: true);
                    Field(c, "Quality / specification", s.AgreedQuality);
                    Field(c, "Delivery", $"{s.DeliveryCityName}, {s.DeliveryStateName}");
                    Field(c, "Needed by", s.NeededBy?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "Not specified");
                    Field(c, "Negotiation rounds", s.Rounds.ToString(CultureInfo.InvariantCulture));
                    if (s.Outcome != nameof(DealOutcome.None))
                    {
                        var outcome = s.Outcome == nameof(DealOutcome.Completed) ? "Completed" : "Fell through";
                        Field(c, "Outcome", s.OutcomeReason is { } reason ? $"{outcome}: {reason}" : outcome);
                    }
                });

                col.Item().Row(row =>
                {
                    row.Spacing(16);
                    Section(row.RelativeItem(), "Buyer", c => Party(c, s.Buyer));
                    Section(row.RelativeItem(), "Seller", c => Party(c, s.Seller));
                });
            });

            page.Footer().Column(col =>
            {
                col.Item().LineHorizontal(1).LineColor(Line);
                col.Item().PaddingTop(6).Text(Footer).FontSize(8).FontColor(Muted);
                col.Item().Row(row =>
                {
                    row.RelativeItem().Text($"Generated on {Ist(generatedAtUtc)}").FontSize(8).FontColor(Muted);
                    row.ConstantItem(80).AlignRight().Text(t =>
                    {
                        t.DefaultTextStyle(x => x.FontSize(8).FontColor(Muted));
                        t.Span("Page ");
                        t.CurrentPageNumber();
                        t.Span(" of ");
                        t.TotalPages();
                    });
                });
            });
        }))
        .WithMetadata(new DocumentMetadata
        {
            Title = $"JodVyapar deal {s.DealNumber}",
            Author = "JodVyapar",
            Creator = "JodVyapar",
            Producer = "JodVyapar",
            CreationDate = new DateTimeOffset(generatedAtUtc, TimeSpan.Zero),
            ModifiedDate = new DateTimeOffset(generatedAtUtc, TimeSpan.Zero),
        });
    }

    private static void Section(IContainer container, string title, Action<ColumnDescriptor> body) =>
        container.Border(1).BorderColor(Line).Padding(10).Column(c =>
        {
            c.Spacing(3);
            c.Item().PaddingBottom(2).Text(title.ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Brand).LetterSpacing(0.05f);
            body(c);
        });

    private static void Party(ColumnDescriptor c, AdminPartyDto p)
    {
        c.Item().Text(p.FullName).SemiBold();
        Field(c, "Company", p.CompanyName, labelWidth: PartyLabelWidth);
        Field(c, "Mobile", p.Mobile, labelWidth: PartyLabelWidth);
        Field(c, "Email", p.Email, labelWidth: PartyLabelWidth);
        if (p.Gstin is { } gstin)
        {
            Field(c, "GSTIN", gstin, labelWidth: PartyLabelWidth);
        }

        Field(c, "Location", $"{p.CityName}, {p.StateName}", labelWidth: PartyLabelWidth);
    }

    private const float PartyLabelWidth = 64;

    private static void Field(ColumnDescriptor c, string label, string value, bool bold = false, float labelWidth = 130) =>
        c.Item().Row(row =>
        {
            row.ConstantItem(labelWidth).Text(label).FontColor(Muted);
            var text = row.RelativeItem().Text(value);
            if (bold)
            {
                text.SemiBold();
            }
        });

    private static string Ist(DateTime utc) =>
        (DateTime.SpecifyKind(utc, DateTimeKind.Utc) + IndiaOffset).ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture) + " IST";

    /// <summary>Indian digit grouping (12,34,567.50).</summary>
    public static string Rupees(decimal value) => "₹" + value.ToString("N2", India);

    private static string Number(decimal value) => value.ToString("#,##,##0.##", India);

    private static bool RegisterFonts()
    {
        QuestPDF.Settings.UseSystemFonts = false;
        var assembly = typeof(DealSummaryPdf).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            QuestPDF.Drawing.FontManager.RegisterFontFromStream(stream);
        }

        return true;
    }
}
