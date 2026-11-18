using System.Text.RegularExpressions;
using JodVyapar.Api.Common.Text;

namespace JodVyapar.Api.Features.Matching.Engine;

/// <summary>
/// Turns keywords, titles and search text into comparable words: normalized by the shared
/// <see cref="KeywordNormalizer"/>, split into words, common filler words removed, and simple plurals
/// folded ("bars" -> "bar", "boxes" -> "box"). Both sides go through here, so the same words compare equal.
/// </summary>
public static partial class MatchTerms
{
    public const int MaxSearchTerms = 5;

    public static readonly IReadOnlySet<string> None = new HashSet<string>();

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "the", "of", "for", "in", "on", "with", "to", "from", "by", "at", "or", "per",
        "is", "are", "we", "our", "us", "need", "needed", "required", "require", "requirement", "want",
        "wanted", "buy", "sell", "supply", "supplier", "quality", "good", "best", "new", "all", "any",
    };

    /// <summary>The words of a listing's keywords and title.</summary>
    public static IReadOnlySet<string> FromListing(string title, IEnumerable<string> keywords) =>
        Words([title, .. keywords]).ToHashSet(StringComparer.Ordinal);

    /// <summary>The words of free text (e.g. a description).</summary>
    public static IReadOnlySet<string> FromText(string? text) =>
        Words([text]).ToHashSet(StringComparer.Ordinal);

    /// <summary>Search words in typed order, at most <see cref="MaxSearchTerms"/>. Also used for the SQL text filter.</summary>
    public static IReadOnlyList<string> SearchTerms(string? query) =>
        Words([query]).Distinct(StringComparer.Ordinal).Take(MaxSearchTerms).ToList();

    private static IEnumerable<string> Words(IEnumerable<string?> values) =>
        KeywordNormalizer.Normalize(values)
            .SelectMany(phrase => Word().Matches(phrase).Select(m => m.Value))
            .Where(word => word.Length >= 2 && !StopWords.Contains(word))
            .Select(FoldPlural);

    private static string FoldPlural(string word)
    {
        if (word.Length > 4 && (word.EndsWith("xes", StringComparison.Ordinal) || word.EndsWith("ches", StringComparison.Ordinal) || word.EndsWith("shes", StringComparison.Ordinal)))
        {
            return word[..^2];
        }

        return word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1] : word;
    }

    /// <summary>A run of letters (including combining marks, for Indian scripts) and digits.</summary>
    [GeneratedRegex(@"[\p{L}\p{M}\p{N}]+")]
    private static partial Regex Word();
}
