using JodVyapar.Api.Common.Storage;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace JodVyapar.Api.Tests;

public sealed class LocalDiskFileStorageTests
{
    private static readonly string ContentRoot = Path.Combine(Path.GetTempPath(), $"jv-app-{Guid.NewGuid():N}");

    private sealed class FakeEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "JodVyapar.Api";
        public string ContentRootPath { get; set; } = ContentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static LocalDiskFileStorage Storage(string rootPath) =>
        new(Options.Create(new FileStorageOptions { RootPath = rootPath }), new FakeEnvironment());

    [Fact]
    public void RelativeRootPath_IsResolvedAgainstTheContentRoot_NotTheWorkingDirectory()
    {
        var root = LocalDiskFileStorage.ResolveRoot(new FileStorageOptions { RootPath = "App_Data/uploads" }, ContentRoot);

        Assert.Equal(Path.Combine(ContentRoot, "App_Data", "uploads"), root);
    }

    [Fact]
    public void AbsoluteRootPath_IsUsedAsIs()
    {
        var absolute = Path.Combine(Path.GetTempPath(), "jv-uploads");

        Assert.Equal(absolute, LocalDiskFileStorage.ResolveRoot(new FileStorageOptions { RootPath = absolute + Path.DirectorySeparatorChar }, ContentRoot));
    }

    [Fact]
    public async Task RelativeRootPath_SavesAndReadsFilesUnderTheContentRoot()
    {
        var storage = Storage("App_Data/uploads");

        try
        {
            await storage.SaveAsync("products/a.png", new MemoryStream([1, 2, 3]), CancellationToken.None);

            Assert.True(File.Exists(Path.Combine(ContentRoot, "App_Data", "uploads", "products", "a.png")));
            await using var read = await storage.OpenReadAsync("products/a.png", CancellationToken.None);
            Assert.NotNull(read);
        }
        finally
        {
            Directory.Delete(ContentRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Paths_CannotEscapeTheRoot()
    {
        var storage = Storage("App_Data/uploads");

        await Assert.ThrowsAsync<ArgumentException>(() => storage.OpenReadAsync(@"..\..\appsettings.json", CancellationToken.None));
    }
}
