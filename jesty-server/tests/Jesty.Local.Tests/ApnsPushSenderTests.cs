using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jesty.Music.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jesty.Local.Tests;

/// <summary>
/// The APNs request itself: token-based JWT, headers, body and the way a rejected
/// token is recognised. Delivery to a real phone needs the Apple key, so this only
/// covers what the server puts on the wire.
/// </summary>
public sealed class ApnsPushSenderTests
{
    [Fact]
    public async Task SendsAnAlertWithATokenSignedRequest()
    {
        using var key = TempKey.Create();
        var handler = new ApnsHandler();
        var sender = CreateSender(key.Path, handler);

        var token = new string('a', 64);
        var result = await sender.SendAsync(token, "New album", "Radiohead — A Moon Shaped Pool");

        Assert.Equal(PushSendResult.Sent, result);
        var request = Assert.IsType<HttpRequestMessage>(handler.LastRequest);
        Assert.Equal(
            new Uri($"https://api.push.apple.com/3/device/{token}"),
            request.RequestUri);
        Assert.Equal("bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("com.jesty.ios", Assert.Single(request.Headers.GetValues("apns-topic")));
        Assert.Equal("alert", Assert.Single(request.Headers.GetValues("apns-push-type")));

        var jwt = request.Headers.Authorization!.Parameter!;
        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        using var header = JsonDocument.Parse(Decode(parts[0]));
        Assert.Equal("ES256", header.RootElement.GetProperty("alg").GetString());
        Assert.Equal("KEYID12345", header.RootElement.GetProperty("kid").GetString());
        using var payload = JsonDocument.Parse(Decode(parts[1]));
        Assert.Equal("TEAMID1234", payload.RootElement.GetProperty("iss").GetString());

        using var body = JsonDocument.Parse(handler.LastBody!);
        var alert = body.RootElement.GetProperty("aps").GetProperty("alert");
        Assert.Equal("New album", alert.GetProperty("title").GetString());
        Assert.Contains("A Moon Shaped Pool", alert.GetProperty("body").GetString());
        Assert.Equal("releases", body.RootElement.GetProperty("jesty").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task ARejectedTokenIsReportedSoItCanBeRemoved()
    {
        using var key = TempKey.Create();
        var handler = new ApnsHandler
        {
            Status = HttpStatusCode.Gone,
            Reason = "Unregistered"
        };
        var sender = CreateSender(key.Path, handler);

        var result = await sender.SendAsync(new string('b', 64), "New album", "Body");

        Assert.Equal(PushSendResult.InvalidToken, result);
    }

    [Fact]
    public async Task AnInvalidTokenIsRejectedBeforeBuildingTheApnsUrl()
    {
        using var key = TempKey.Create();
        var handler = new ApnsHandler();
        var sender = CreateSender(key.Path, handler);

        var result = await sender.SendAsync("../etc/passwd", "New album", "Body");

        Assert.Equal(PushSendResult.Failed, result);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task WithoutTheAppleKeyNothingIsSent()
    {
        var handler = new ApnsHandler();
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Push:Enabled"] = "true",
            ["Push:KeyPath"] = Path.Combine(Path.GetTempPath(), "missing-key.p8"),
            ["Push:KeyId"] = "KEYID12345",
            ["Push:TeamId"] = "TEAMID1234",
            ["Push:BundleId"] = "com.jesty.ios"
        });
        var sender = new ApnsPushSender(
            configuration,
            new StubFactory(new HttpClient(handler)),
            new TestHostEnvironment(Path.GetTempPath()),
            NullLogger<ApnsPushSender>.Instance);

        Assert.False(sender.IsConfigured);
        Assert.Equal(PushSendResult.Failed, await sender.SendAsync("abc", "Title", "Body"));
        Assert.Null(handler.LastRequest);
    }

    private static ApnsPushSender CreateSender(string keyPath, ApnsHandler handler)
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Push:Enabled"] = "true",
            ["Push:KeyPath"] = keyPath,
            ["Push:KeyId"] = "KEYID12345",
            ["Push:TeamId"] = "TEAMID1234",
            ["Push:BundleId"] = "com.jesty.ios",
            ["Push:Environment"] = "production"
        });
        return new ApnsPushSender(
            configuration,
            new StubFactory(new HttpClient(handler)),
            new TestHostEnvironment(Path.GetTempPath()),
            NullLogger<ApnsPushSender>.Instance);
    }

    private static IConfiguration Configuration(IReadOnlyDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static byte[] Decode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }

    /// <summary>A throwaway P-256 key in Apple's .p8 format.</summary>
    private sealed class TempKey : IDisposable
    {
        private TempKey(string path) => Path = path;

        public string Path { get; }

        public static TempKey Create()
        {
            var path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"jesty-apns-{Guid.NewGuid():N}.p8");
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            File.WriteAllText(path, key.ExportPkcs8PrivateKeyPem());
            return new TempKey(path);
        }

        public void Dispose()
        {
            try
            {
                File.Delete(Path);
            }
            catch (IOException)
            {
                // The test temp folder is cleaned by the OS anyway.
            }
        }
    }

    private sealed class ApnsHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public string? Reason { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            var response = new HttpResponseMessage(Status);
            if (Reason is not null)
            {
                response.Content = new StringContent(
                    $$"""{"reason":"{{Reason}}"}""",
                    Encoding.UTF8,
                    "application/json");
            }

            return response;
        }
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Local.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
