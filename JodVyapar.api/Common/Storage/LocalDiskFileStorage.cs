using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Common.Storage;

/// <summary>
/// Keeps files in a folder on the server's disk (see <see cref="FileStorageOptions.RootPath"/>). The folder
/// is only worked out on first use, so a missing setting breaks file operations, not every endpoint whose
/// services happen to depend on storage.
/// </summary>
public sealed class LocalDiskFileStorage(IOptions<FileStorageOptions> options, IHostEnvironment environment) : IFileStorage
{
    private const int BufferSize = 81920;

    private readonly Lazy<string> _root = new(() =>
        ResolveRoot(options.Value, environment.ContentRootPath) ?? throw new InvalidOperationException(MissingRootMessage));

    public const string MissingRootMessage =
        "FileStorage:RootPath is not set and this account has no local app data folder (usual for an IIS app pool). " +
        "Set FileStorage:RootPath (environment variable FileStorage__RootPath), for example to \"App_Data/uploads\".";

    /// <summary>
    /// The upload folder, or null when it can't be determined. A relative RootPath is relative to the app's
    /// content root (the folder holding the published DLLs and appsettings), never the working directory.
    /// Also used at startup to warn early.
    /// </summary>
    public static string? ResolveRoot(FileStorageOptions options, string contentRootPath)
    {
        var configured = options.RootPath;
        if (string.IsNullOrWhiteSpace(configured))
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData))
            {
                return null;
            }

            configured = Path.Combine(localAppData, "JodVyapar", "uploads");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(configured, contentRootPath));
    }

    public async Task SaveAsync(string path, Stream content, CancellationToken cancellationToken)
    {
        var fullPath = Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using var file = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        await content.CopyToAsync(file, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken)
    {
        var fullPath = Resolve(path);
        Stream? stream = File.Exists(fullPath)
            ? new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        File.Delete(Resolve(path));
        return Task.CompletedTask;
    }

    /// <summary>Full path for a storage path; refuses anything that would land outside the root.</summary>
    private string Resolve(string path)
    {
        var root = _root.Value;
        var fullPath = Path.GetFullPath(Path.Combine(root, path));
        if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The storage path is outside the storage root.", nameof(path));
        }

        return fullPath;
    }
}
