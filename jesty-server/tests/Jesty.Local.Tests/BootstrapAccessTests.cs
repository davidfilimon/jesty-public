using System.Net;
using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class BootstrapAccessTests
{
    [Fact]
    public void OnlyLoopbackAddressesAreTreatedAsLocal()
    {
        Assert.True(BootstrapAccess.IsLoopback(IPAddress.Loopback));
        Assert.True(BootstrapAccess.IsLoopback(IPAddress.IPv6Loopback));
        Assert.True(BootstrapAccess.IsLoopback(IPAddress.Parse("::ffff:127.0.0.1")));
        Assert.False(BootstrapAccess.IsLoopback(IPAddress.Parse("192.168.1.20")));
        Assert.False(BootstrapAccess.IsLoopback(IPAddress.Parse("2001:db8::1")));
        Assert.False(BootstrapAccess.IsLoopback(null));
    }

    [Theory]
    [InlineData("POST", "/api/auth/register", true)]
    [InlineData("POST", "/api/auth/register/", true)]
    [InlineData("POST", "/api/auth/register///", true)]
    [InlineData("GET", "/api/auth/register", false)]
    [InlineData("PUT", "/api/setup/network", true)]
    [InlineData("POST", "/api/setup/tunnel/start", true)]
    [InlineData("GET", "/api/setup/state", false)]
    [InlineData("POST", "/api/messages", false)]
    public void OnlyAccountCreationAndSetupChangesNeedTheFirstRunGuard(
        string method,
        string path,
        bool expected)
    {
        Assert.Equal(expected, BootstrapAccess.IsBootstrapPath(path, method));
    }

    [Theory]
    [InlineData(true, false, "192.168.1.20", true)]   // an account already exists
    [InlineData(false, true, "192.168.1.20", true)]   // operator opted out
    [InlineData(false, false, "127.0.0.1", true)]     // on the server itself
    [InlineData(false, false, "192.168.1.20", false)] // remote during first run
    public void RemoteFirstRunIsOnlyAllowedWhenAnAccountExistsOrTheOperatorOptsOut(
        bool hasUsers,
        bool allowRemote,
        string remote,
        bool expected)
    {
        Assert.Equal(expected, BootstrapAccess.Allows(hasUsers, allowRemote, IPAddress.Parse(remote)));
    }
}
