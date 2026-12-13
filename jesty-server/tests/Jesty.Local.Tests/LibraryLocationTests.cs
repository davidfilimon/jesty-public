using Jesty.Music.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Jesty.Local.Tests;

public sealed class LibraryLocationTests
{
    [Fact]
    public void SaveWritesTheChoiceAndReloadsTheConfiguration()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"jesty-library-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var settingsPath = Path.Combine(directory, "library.json");
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Library:SettingsFilePath"] = settingsPath,
                    ["Music:Root"] = "music"
                })
                .AddJsonFile(settingsPath, optional: true)
                .Build();

            var chosen = Path.Combine(directory, "Music");
            LibraryLocation.Save(configuration, chosen);

            Assert.Equal(chosen, configuration[LibraryLocation.RootKey]);
            Assert.True(Directory.Exists(chosen));
            Assert.Contains(chosen, File.ReadAllText(settingsPath), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ResolvesRelativeRootsAgainstTheContentRoot()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"jesty-content-{Guid.NewGuid():N}");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [LibraryLocation.RootKey] = "library"
            })
            .Build();

        Assert.Equal(
            Path.Combine(contentRoot, "library"),
            LibraryLocation.CurrentRoot(configuration, new TestHostEnvironment(contentRoot)));
        Assert.Equal(
            Path.Combine(contentRoot, "music"),
            LibraryLocation.DefaultRoot(new TestHostEnvironment(contentRoot)));
    }

    [Fact]
    public void PathsInsideThePublicWebFolderAreRecognized()
    {
        var app = Path.Combine(Path.GetTempPath(), "jesty-app");
        var web = Path.Combine(app, "wwwroot");

        Assert.True(LibraryLocation.IsWithin(Path.Combine(web, "music"), web));
        Assert.True(LibraryLocation.IsWithin(web, web));
        Assert.False(LibraryLocation.IsWithin(Path.Combine(app, "wwwroot2", "music"), web));
        Assert.False(LibraryLocation.IsWithin(Path.Combine(app, "music"), web));
    }

    [Fact]
    public void TrySaveAcceptsAWritableFolderAndSavesIt()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"jesty-library-{Guid.NewGuid():N}");
        var settingsPath = Path.Combine(directory, "library.json");
        Directory.CreateDirectory(directory);
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Library:SettingsFilePath"] = settingsPath,
                    ["Music:Root"] = "music"
                })
                .AddJsonFile(settingsPath, optional: true)
                .Build();
            var chosen = Path.Combine(directory, "Music");

            var result = LibraryLocation.TrySave(
                chosen,
                configuration,
                new TestHostEnvironment(directory),
                null);

            Assert.True(result.Ok);
            Assert.False(result.FailedOnServer);
            Assert.Null(result.Error);
            Assert.Equal(chosen, configuration[LibraryLocation.RootKey]);
            Assert.True(Directory.Exists(chosen));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TrySaveRejectsAFolderInsideThePublicWebFolder()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"jesty-content-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(contentRoot, "wwwroot"));
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Library:SettingsFilePath"] = Path.Combine(contentRoot, "library.json")
                })
                .Build();

            var result = LibraryLocation.TrySave(
                Path.Combine(contentRoot, "wwwroot", "music"),
                configuration,
                new TestHostEnvironment(contentRoot),
                null);

            Assert.False(result.Ok);
            Assert.False(result.FailedOnServer);
            Assert.Contains("public web folder", result.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("music")]
    public void TrySaveRequiresAnAbsolutePath(string path)
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"jesty-content-{Guid.NewGuid():N}");
        Directory.CreateDirectory(contentRoot);
        try
        {
            var result = LibraryLocation.TrySave(
                path,
                new ConfigurationBuilder().Build(),
                new TestHostEnvironment(contentRoot),
                null);

            Assert.False(result.Ok);
            Assert.Contains("absolute", result.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    [Fact]
    public void TrySaveRejectsTheVolumeRoot()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"jesty-content-{Guid.NewGuid():N}");
        Directory.CreateDirectory(contentRoot);
        try
        {
            var root = Path.GetPathRoot(contentRoot);
            Assert.False(string.IsNullOrEmpty(root));

            var result = LibraryLocation.TrySave(
                root,
                new ConfigurationBuilder().Build(),
                new TestHostEnvironment(contentRoot),
                null);

            Assert.False(result.Ok);
            Assert.Contains("volume", result.Error, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "Jesty.Tests";

        public string ContentRootPath { get; set; } = root;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
