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

    [Fact]
    public void Client_address_uses_the_rightmost_forwarded_entry()
    {
        Assert.Equal(
            IPAddress.Parse("203.0.113.5"),
            ForwardedHeaderPolicy.ResolveClientAddress("1.2.3.4, 203.0.113.5"));
        Assert.Null(ForwardedHeaderPolicy.ResolveClientAddress("not-an-ip"));
        Assert.Null(ForwardedHeaderPolicy.ResolveClientAddress(""));
    }

    [Fact]
    public void Multi_hop_chain_skips_trusted_proxies_to_the_real_client()
    {
        var proxies = new[] { IPAddress.Parse("10.0.0.1"), IPAddress.Parse("10.0.0.2") };

        Assert.Equal(
            IPAddress.Parse("203.0.113.5"),
            ForwardedHeaderPolicy.ResolveClientAddress("1.2.3.4, 203.0.113.5, 10.0.0.2, 10.0.0.1", proxies));
        // A spoofed left entry is ignored when the right-most hop is the client.
        Assert.Equal(
            IPAddress.Parse("203.0.113.5"),
            ForwardedHeaderPolicy.ResolveClientAddress("1.2.3.4, 203.0.113.5", proxies));
    }

    [Fact]
    public void Scheme_only_accepts_http_and_https()
    {
        Assert.Equal("https", ForwardedHeaderPolicy.ResolveScheme("http, https"));
        Assert.Equal("http", ForwardedHeaderPolicy.ResolveScheme(" HTTP "));
        Assert.Null(ForwardedHeaderPolicy.ResolveScheme("ftp"));
        Assert.Null(ForwardedHeaderPolicy.ResolveScheme(""));
    }

    [Fact]
    public void Explicit_proxies_are_the_only_trusted_ones()
    {
        var proxies = ForwardedHeaderPolicy.ResolveKnownProxies(["10.0.0.2"], NetworkModes.Tunnel);

        Assert.True(ForwardedHeaderPolicy.IsTrustedProxy(IPAddress.Parse("10.0.0.2"), proxies));
        Assert.False(ForwardedHeaderPolicy.IsTrustedProxy(IPAddress.Loopback, proxies));
        Assert.False(ForwardedHeaderPolicy.IsTrustedProxy(null, proxies));
    }
}
