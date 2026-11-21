using System.Text.RegularExpressions;

namespace JodVyapar.Api.Common.Text;

/// <summary>
/// Keeps contact details out of text other users see before a deal is finalized (product title,
/// description and keywords; offer quality and notes). Rejects phone numbers (10+ digits, ignoring single
/// spaces and dashes between them, so "+91 98765-43210" counts), email addresses, web addresses (with
/// http, www or a common domain ending) and the author's own company name. Measurements such as
/// "50 kg 200 mesh" or "1.5 mm" are fine.
/// </summary>
public static partial class ContactInfoFilter
{
    public const string Message = "Please don't include contact details. They are shared after the deal is finalized.";

    private const int MinPhoneDigits = 10;
    private const int MinCompanyNameLength = 3;

    /// <summary>Legal and filler words dropped from a company name before looking for it ("Patel Textiles Pvt Ltd" also catches "Patel Textiles").</summary>
    private static readonly HashSet<string> CompanySuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "pvt", "private", "ltd", "limited", "llp", "inc", "co", "company", "corp", "corporation", "and", "&",
    };

    /// <summary>True when the text contains a phone number, email, web address or the company name.</summary>
    public static bool ContainsContactInfo(string? text, string? companyName = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return HasPhoneNumber(text) || EmailPattern().IsMatch(text) || UrlPattern().IsMatch(text) || MentionsCompany(text, companyName);
    }

    /// <summary>The first field (in order) whose text contains contact details, or null.</summary>
    public static string? FirstOffendingField(string? companyName, params (string Field, string? Text)[] fields) =>
        fields.FirstOrDefault(f => ContainsContactInfo(f.Text, companyName)).Field;

    private static bool HasPhoneNumber(string text) =>
        PhoneCandidatePattern().Matches(text).Any(m => m.Value.Count(char.IsAsciiDigit) >= MinPhoneDigits);

    private static bool MentionsCompany(string text, string? companyName)
    {
        if (string.IsNullOrWhiteSpace(companyName))
        {
            return false;
        }

        var haystack = $" {Words(text)} ";
        var full = Words(companyName);

        // The name without "Pvt Ltd" etc. counts only while it is still two or more words, so a company
        // called "Cotton Co" doesn't block every product that says "cotton".
        var coreWords = full.Split(' ').Where(w => !CompanySuffixes.Contains(w)).ToList();
        var names = coreWords.Count >= 2 ? new[] { full, string.Join(' ', coreWords) } : [full];

        return names
            .Where(name => name.Length >= MinCompanyNameLength)
            .Any(name => haystack.Contains($" {name} ", StringComparison.Ordinal));
    }

    /// <summary>Lower-case words separated by single spaces (punctuation removed).</summary>
    private static string Words(string text) =>
        string.Join(' ', NonWordPattern().Split(text.ToLowerInvariant()).Where(w => w.Length > 0));

    /// <summary>Digits with at most one space or dash between them, optionally starting with "+".</summary>
    [GeneratedRegex(@"\+?\d(?:[ \-]?\d)+")]
    private static partial Regex PhoneCandidatePattern();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?:https?://|www\.)\S+|\b[a-z0-9\-]+\.(?:com|in|net|org|co|io|biz|info|shop|store|online|site)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"[^\p{L}\p{N}&]+")]
    private static partial Regex NonWordPattern();
}
