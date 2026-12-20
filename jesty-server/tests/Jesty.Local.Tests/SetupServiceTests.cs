using Jesty.Music.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class SetupServiceTests
{
    [Fact]
    public void Save_WritesSetupFileOwnerOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = Path.Combine(Path.GetTempPath(), $"jesty-setup-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "setup.json");
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Setup:FilePath"] = path })
                .Build();
            var service = new SetupService(configuration, NullLogger<SetupService>.Instance);

            service.Save(new SetupDocument
            {
                Mode = NetworkModes.Tunnel,
                Port = 5080,
                TunnelToken = "secret"
            });

            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path));
            Assert.Equal(NetworkModes.Tunnel, service.CurrentMode);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
