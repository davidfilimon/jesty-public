using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class CorsOriginPolicyTests
{
    private static readonly string[] Configured = ["https://music.example.com"];

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://127.0.0.1:5173")]
    [InlineData("http://[::1]:5173")]
    [InlineData("http://192.168.0.179:5173")]
    [InlineData("http://10.0.0.5:5173")]
    [InlineData("http://172.16.4.2:5173")]
    [InlineData("http://172.31.4.2:5173")]
    [InlineData("http://macbook.local:5173")]
    [InlineData("https://music.example.com")]
    [InlineData("tauri://localhost")]
    [InlineData("http://tauri.localhost")]
    public void Allows_local_and_private_origins(string origin)
    {
        Assert.True(CorsOriginPolicy.IsAllowedOrigin(origin, Configured));
    }

    [Theory]
    [InlineData("https://evil.example.org")]
    [InlineData("http://172.32.0.1:5173")]
    [InlineData("http://8.8.8.8:5173")]
    [InlineData("ftp://192.168.0.1")]
    [InlineData("not a url")]
    public void Rejects_public_or_invalid_origins(string origin)
    {
        Assert.False(CorsOriginPolicy.IsAllowedOrigin(origin, Configured));
    }
}
