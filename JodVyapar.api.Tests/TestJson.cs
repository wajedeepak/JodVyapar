using System.Text.Json;

namespace JodVyapar.Api.Tests;

/// <summary>Helpers for asserting on raw JSON responses.</summary>
public static class TestJson
{
    /// <summary>Every property name in the document, at any depth, lower-cased.</summary>
    public static List<string> PropertyNames(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Names(document.RootElement).Select(n => n.ToLowerInvariant()).ToList();
    }

    private static IEnumerable<string> Names(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => Names(p.Value).Prepend(p.Name)).ToList(),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Names).ToList(),
        _ => [],
    };
}
