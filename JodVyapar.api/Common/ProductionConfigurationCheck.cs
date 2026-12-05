namespace JodVyapar.Api.Common;

/// <summary>
/// Outside Development (and the tests), the API refuses to start when a setting it can't run safely without is missing
/// or still a placeholder. It lists every problem at once, naming the setting and never its value. Settings come from
/// environment variables (e.g. Jwt__Key) or a server-only appsettings.Production.json (see
/// appsettings.Production.example.json and DEPLOYMENT.md).
/// </summary>
public static class ProductionConfigurationCheck
{
    public const int MinimumKeyLength = 32;

    /// <summary>Environments that may run with developer settings.</summary>
    public static bool Applies(IHostEnvironment environment) =>
        !environment.IsDevelopment() && !environment.IsEnvironment("Testing");

    /// <summary>Every problem found, as "Setting: what is wrong". Empty when the configuration is fine.</summary>
    public static IReadOnlyList<string> Problems(IConfiguration configuration, string contentRootPath)
    {
        var problems = new List<string>();

        void Require(string key, int minimumLength = 1)
        {
            var value = configuration[key];
            if (IsMissing(value))
            {
                problems.Add($"{key}: not set.");
            }
            else if (value!.Length < minimumLength)
            {
                problems.Add($"{key}: must be at least {minimumLength} characters.");
            }
        }

        Require("ConnectionStrings:Default");
        Require("Jwt:Key", MinimumKeyLength);
        Require("Otp:HmacKey", MinimumKeyLength);

        if (!string.Equals(configuration["Email:Provider"] ?? "Smtp", "Smtp", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("Email:Provider: must be \"Smtp\" outside Development.");
        }

        foreach (var key in new[] { "Email:Smtp:Host", "Email:Smtp:Username", "Email:Smtp:Password", "Email:Smtp:FromAddress" })
        {
            Require(key);
        }

        CheckPublicUrl(configuration["App:WebBaseUrl"], "App:WebBaseUrl", problems);

        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (origins.Length == 0)
        {
            problems.Add("Cors:AllowedOrigins: not set (list the site's address, e.g. https://jodvyapar.com).");
        }

        foreach (var origin in origins)
        {
            CheckPublicUrl(origin, "Cors:AllowedOrigins", problems);
        }

        var publicFiles = CheckStoragePath(configuration["FileStorage:RootPath"], "FileStorage:RootPath", contentRootPath, problems);
        var privateFiles = CheckStoragePath(configuration["PrivateFileStorage:RootPath"], "PrivateFileStorage:RootPath", contentRootPath, problems);
        if (publicFiles is not null && privateFiles is not null &&
            (string.Equals(publicFiles, privateFiles, StringComparison.OrdinalIgnoreCase) ||
             IsInsideFolder(privateFiles, publicFiles) || IsInsideFolder(publicFiles, privateFiles)))
        {
            problems.Add("PrivateFileStorage:RootPath: must be a different folder from FileStorage:RootPath (and not inside it).");
        }

        return problems;
    }

    /// <summary>Throws with every problem listed, when the check applies.</summary>
    public static void Enforce(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!Applies(environment))
        {
            return;
        }

        var problems = Problems(configuration, environment.ContentRootPath);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"JodVyapar can't start in the {environment.EnvironmentName} environment. Fix these settings " +
                "(environment variables such as Jwt__Key, or appsettings.Production.json):" + Environment.NewLine +
                string.Join(Environment.NewLine, problems.Select(p => "  - " + p)));
        }
    }

    private static bool IsMissing(string? value) =>
        string.IsNullOrWhiteSpace(value) || value == AppConfigurationExtensions.SecretPlaceholder || value.StartsWith("__", StringComparison.Ordinal);

    private static void CheckPublicUrl(string? value, string key, List<string> problems)
    {
        if (IsMissing(value))
        {
            problems.Add($"{key}: not set.");
        }
        else if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            problems.Add($"{key}: must be an https:// address.");
        }
        else if (uri.IsLoopback)
        {
            problems.Add($"{key}: must not be localhost.");
        }
    }

    /// <summary>
    /// The full path (a relative one is resolved against the API folder), or null with a problem added. A folder outside
    /// the API folder is best (an update can never touch it); a subfolder such as App_Data\uploads is allowed for shared
    /// hosting, where nothing outside the site may exist. No URL reaches either: the API answers every request under its
    /// folder itself and serves files only through its own endpoints. The API folder itself is refused.
    /// </summary>
    private static string? CheckStoragePath(string? value, string key, string contentRootPath, List<string> problems)
    {
        if (IsMissing(value))
        {
            problems.Add($"{key}: not set (a folder outside the site, e.g. D:\\JodVyapar\\uploads, or App_Data\\uploads on shared hosting).");
            return null;
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value!, contentRootPath));
        if (full.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(contentRootPath)), StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"{key}: must not be the API folder itself (use a subfolder such as App_Data\\uploads, or a folder outside the site).");
            return null;
        }

        return full;
    }

    /// <summary>True when <paramref name="path"/> (relative ones resolved against <paramref name="folder"/>) is inside <paramref name="folder"/>.</summary>
    public static bool IsInsideFolder(string path, string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, folder));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
