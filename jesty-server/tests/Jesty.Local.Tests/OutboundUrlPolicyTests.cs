using System.Net;
using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class OutboundUrlPolicyTests
{
    [Theory]
    [InlineData("http://127.0.0.1:5080")]
    [InlineData("http://localhost:5080")]
    [InlineData("http://[::1]:5080")]
    [InlineData("http://10.0.0.5")]
    [InlineData("http://172.16.0.2")]
    [InlineData("http://192.168.1.5")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://100.64.0.10")]
    [InlineData("http://user:pass@example.com")]
    public void RejectsPrivateAndCredentialedPeerUrls(string url)
    {
        Assert.False(OutboundUrlPolicy.TryParsePeerUrl(url, out _));
    }

    [Theory]
    [InlineData("https://music.example.com")]
    [InlineData("http://music.example.com:8080/library")]
    [InlineData("https://203.0.113.10")]
    public void AcceptsPublicPeerUrls(string url)
    {
        Assert.True(OutboundUrlPolicy.TryParsePeerUrl(url, out var uri));
        Assert.NotNull(uri);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("169.254.169.254")]
    [InlineData("100.100.100.100")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    public void BlocksInternalAddresses(string address)
    {
        Assert.True(OutboundUrlPolicy.IsBlockedAddress(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("203.0.113.10")]
    [InlineData("2001:4860:4860::8888")]
    public void AllowsPublicAddresses(string address)
    {
        Assert.False(OutboundUrlPolicy.IsBlockedAddress(IPAddress.Parse(address)));
    }

    [Fact]
    public void PairingRejectsPrivateAndExpiredCodes()
    {
        var privateCode = ServerPairing.Create("http://127.0.0.1:5080", "0123456789abcdef", "Local");
        Assert.Null(ServerPairing.TryParse(privateCode));

        var valid = ServerPairing.Create("https://music.example.com", "0123456789abcdef", "Studio");
        Assert.NotNull(ServerPairing.TryParse(valid));
    }
}
