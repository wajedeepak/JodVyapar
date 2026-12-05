namespace JodVyapar.Api.Common;

/// <summary>The "App" section of appsettings: where the web app lives, for links in emails.</summary>
public sealed class AppOptions
{
    public const string SectionName = "App";

    /// <summary>The Angular app's base URL, without a trailing slash (e.g. https://jodvyapar.com).</summary>
    public string WebBaseUrl { get; set; } = "";

    /// <summary>Where users can ask for help, e.g. in the "account suspended" message.</summary>
    public string SupportEmail { get; set; } = "";

    public string Link(string path) => $"{WebBaseUrl.TrimEnd('/')}/{path.TrimStart('/')}";
}
