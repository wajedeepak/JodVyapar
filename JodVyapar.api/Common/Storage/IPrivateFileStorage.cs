using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Common.Storage;

/// <summary>
/// Private files (verification documents): kept apart from product images, never served by the public media
/// endpoint, and only streamed by endpoints that check the owner or the Admin role. Same contract as
/// <see cref="IFileStorage"/>: callers keep only a relative path.
///
/// Moving to Azure Blob later: add an AzurePrivateBlobStorage over a private container (no public access) and
/// register it instead of <see cref="LocalDiskPrivateFileStorage"/> in Program.cs.
/// </summary>
public interface IPrivateFileStorage
{
    Task SaveAsync(string path, Stream content, CancellationToken cancellationToken);

    /// <summary>Null if the file doesn't exist. The caller disposes the stream.</summary>
    Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>Does nothing if the file doesn't exist.</summary>
    Task DeleteAsync(string path, CancellationToken cancellationToken);
}

/// <summary>Bound from the "PrivateFileStorage" section.</summary>
public sealed class PrivateFileStorageOptions
{
    public const string SectionName = "PrivateFileStorage";

    /// <summary>Absolute folder for private files. Empty uses %LOCALAPPDATA%/JodVyapar/private. Must be outside the web root.</summary>
    public string RootPath { get; init; } = "";
}

/// <summary>Private files on the server's disk, in their own folder (see <see cref="PrivateFileStorageOptions.RootPath"/>).</summary>
public sealed class LocalDiskPrivateFileStorage : IPrivateFileStorage
{
    public const string MissingRootMessage =
        "PrivateFileStorage:RootPath is not set and this account has no local app data folder (usual for an IIS app pool). " +
        "Set PrivateFileStorage:RootPath (environment variable PrivateFileStorage__RootPath) to a folder outside the web root.";

    private readonly Lazy<LocalDiskFileStorage> _disk;

    public LocalDiskPrivateFileStorage(IOptions<PrivateFileStorageOptions> options, IHostEnvironment environment) =>
        _disk = new(() =>
        {
            var root = ResolveRoot(options.Value, environment.ContentRootPath) ?? throw new InvalidOperationException(MissingRootMessage);
            return new LocalDiskFileStorage(Options.Create(new FileStorageOptions { RootPath = root }), environment);
        });

    /// <summary>The private folder, or null when it can't be determined. Relative paths are relative to the content root.</summary>
    public static string? ResolveRoot(PrivateFileStorageOptions options, string contentRootPath)
    {
        var configured = options.RootPath;
        if (string.IsNullOrWhiteSpace(configured))
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData))
            {
                return null;
            }

            configured = Path.Combine(localAppData, "JodVyapar", "private");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(configured, contentRootPath));
    }

    public Task SaveAsync(string path, Stream content, CancellationToken cancellationToken) => _disk.Value.SaveAsync(path, content, cancellationToken);

    public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken) => _disk.Value.OpenReadAsync(path, cancellationToken);

    public Task DeleteAsync(string path, CancellationToken cancellationToken) => _disk.Value.DeleteAsync(path, cancellationToken);
}
