namespace JodVyapar.Api.Common.Storage;

/// <summary>A recognised document format, with the extension and content type we store it under.</summary>
public sealed record DocumentFormat(string Extension, string ContentType);

/// <summary>
/// Checks an uploaded verification document: PDF, JPG or PNG only, max 5 MB, and the file name, declared
/// content type and the file's actual first bytes must all agree.
/// </summary>
public static class DocumentFileInspector
{
    public const int MaxMegabytes = 5;
    public const long MaxBytes = MaxMegabytes * 1024L * 1024;

    public const string WrongType = "Please upload a PDF, JPG or PNG file.";

    public static readonly DocumentFormat Pdf = new("pdf", "application/pdf");
    public static readonly DocumentFormat Jpeg = new("jpg", "image/jpeg");
    public static readonly DocumentFormat Png = new("png", "image/png");

    private static readonly Dictionary<string, DocumentFormat> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = Pdf,
        [".jpg"] = Jpeg,
        [".jpeg"] = Jpeg,
        [".png"] = Png,
    };

    /// <summary>The format, or null with a user-friendly error.</summary>
    public static async Task<(DocumentFormat? Format, string? Error)> InspectAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length == 0)
        {
            return (null, "This file is empty.");
        }

        if (file.Length > MaxBytes)
        {
            return (null, $"Each document must be {MaxMegabytes} MB or smaller.");
        }

        if (!ByExtension.TryGetValue(Path.GetExtension(file.FileName), out var format)
            || !string.Equals(file.ContentType, format.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            return (null, WrongType);
        }

        var header = new byte[8];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);

        return HasSignature(format, header.AsSpan(0, read)) ? (format, null) : (null, WrongType);
    }

    private static bool HasSignature(DocumentFormat format, ReadOnlySpan<byte> header)
    {
        if (format == Pdf)
        {
            return header.StartsWith("%PDF-"u8);
        }

        if (format == Jpeg)
        {
            return header.StartsWith<byte>([0xFF, 0xD8, 0xFF]);
        }

        return header.StartsWith<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    }
}
