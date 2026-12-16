using System.Net;
using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class ForwardedHeaderPolicyTests
{
    [Fact]
    public void Tunnel_mode_trusts_loopback_proxies()
    {
        var proxies = ForwardedHeaderPolicy.ResolveKnownProxies(null, NetworkModes.Tunnel);

        Assert.Contains(IPAddress.Loopback, proxies);
        Assert.Contains(IPAddress.IPv6Loopback, proxies);
    }

    [Theory]
    [InlineData(NetworkModes.Lan)]
    [InlineData(NetworkModes.Public)]
    public void Non_tunnel_modes_trust_no_proxy_by_default(string mode)
    {
        Assert.Empty(ForwardedHeaderPolicy.ResolveKnownProxies(null, mode));
        Assert.Empty(ForwardedHeaderPolicy.ResolveKnownProxies([], mode));
    }

    [Fact]
    public void Explicit_proxies_win_over_the_mode()
    {
        var proxies = ForwardedHeaderPolicy.ResolveKnownProxies(
            ["10.0.0.2", "not-an-address"],
            NetworkModes.Tunnel);

        Assert.Equal([IPAddress.Parse("10.0.0.2")], proxies);
    }

    [Fact]
    public void Blank_proxy_entries_fall_back_to_the_mode_default()
    {
        var tunnelProxies = ForwardedHeaderPolicy.ResolveKnownProxies(
            ["", "   "],
            NetworkModes.Tunnel);
        Assert.Contains(IPAddress.Loopback, tunnelProxies);

        var lanProxies = ForwardedHeaderPolicy.ResolveKnownProxies(
            [""],
            NetworkModes.Lan);
        Assert.Empty(lanProxies);
    }
}
