using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Jesty.Music.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class ServerUpdateServiceTests
{
    private const string CurrentSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string LatestSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public async Task DockerReleaseChannelChecksTheLatestGithubRelease()
    {
        var requests = new List<HttpRequestMessage>();
        using var handler = new UpdateHandler(requests, request =>
        {
            Assert.Contains("/repos/davidfilimon/jesty-public/releases/latest", request.RequestUri!.AbsoluteUri);
            return Json("""{"tag_name":"v1.1.0"}""");
        });
        using var http = new HttpClient(handler);
        var service = CreateService(http, new Dictionary<string, string?>
        {
            ["JESTY_BUILD_VERSION"] = "v1.0.0",
            ["JESTY_BUILD_SHA"] = CurrentSha,
            ["JESTY_BUILD_CHANNEL"] = "release",
        });

        var status = await service.CheckAsync();

        Assert.True(status.Supported);
        Assert.True(status.Available);
        Assert.Equal("v1.0.0", status.CurrentRevision);
        Assert.Equal("v1.1.0", status.LatestRevision);
        Assert.Equal("latest", status.Branch);
        Assert.Single(requests);
    }

    [Fact]
    public async Task DockerMainChannelComparesTheBranchCommitSha()
    {
        var requests = new List<HttpRequestMessage>();
        using var handler = new UpdateHandler(requests, request =>
        {
            Assert.Contains("/repos/davidfilimon/jesty-public/commits/main", request.RequestUri!.AbsoluteUri);
            return Json($$"""{"sha":"{{LatestSha}}"}""");
        });
        using var http = new HttpClient(handler);
        var service = CreateService(http, new Dictionary<string, string?>
        {
            ["JESTY_BUILD_VERSION"] = CurrentSha,
            ["JESTY_BUILD_SHA"] = CurrentSha,
            ["JESTY_BUILD_CHANNEL"] = "main",
        });

        var status = await service.CheckAsync();

        Assert.True(status.Supported);
        Assert.True(status.Available);
        Assert.Equal(CurrentSha[..7], status.CurrentRevision);
        Assert.Equal(LatestSha[..7], status.LatestRevision);
        Assert.Equal("main", status.Branch);

        var upToDate = CreateService(http, new Dictionary<string, string?>
        {
            ["JESTY_BUILD_VERSION"] = LatestSha,
            ["JESTY_BUILD_SHA"] = LatestSha,
            ["JESTY_BUILD_CHANNEL"] = "main",
        });
        Assert.False((await upToDate.CheckAsync()).Available);
    }

    [Fact]
    public async Task DockerUpdateAsksWatchtowerAndReportsItAsRunning()
    {
        string? watchtowerToken = null;
        var requests = new List<HttpRequestMessage>();
        using var handler = new UpdateHandler(requests, request =>
        {
            if (request.RequestUri!.AbsolutePath == "/v1/update")
            {
                Assert.Equal(HttpMethod.Post, request.Method);
                watchtowerToken = request.Headers.Authorization?.Parameter;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("Update triggered", Encoding.UTF8, "text/plain"),
                };
            }

            return Json("""{"tag_name":"v1.1.0"}""");
        });
        using var http = new HttpClient(handler);
        var service = CreateService(http, new Dictionary<string, string?>
        {
            ["JESTY_BUILD_VERSION"] = "v1.0.0",
            ["JESTY_BUILD_SHA"] = CurrentSha,
            ["JESTY_BUILD_CHANNEL"] = "release",
            ["Update:WatchtowerUrl"] = "http://watchtower:8080",
            ["Update:WatchtowerToken"] = "secret-token",
        });

        var result = await service.StartAsync();

        Assert.True(result.Started);
        Assert.Null(result.Error);
        Assert.Equal("secret-token", watchtowerToken);
        Assert.Contains(requests, request => request.RequestUri!.AbsolutePath == "/v1/update");
        var state = await service.CheckStateAsync();
        Assert.True(state.Supported);
        Assert.True(state.UpdateRunning);
    }

    [Fact]
    public async Task SlowWatchtowerDoesNotHoldTheUpdateClickOpen()
    {
        var responseGate = new TaskCompletionSource<HttpResponseMessage>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new AsyncUpdateHandler(responseGate);
        using var http = new HttpClient(handler);
        var service = CreateService(http, new Dictionary<string, string?>
        {
            ["JESTY_BUILD_VERSION"] = "v1.0.0",
            ["JESTY_BUILD_SHA"] = CurrentSha,
            ["JESTY_BUILD_CHANNEL"] = "release",
            ["Update:WatchtowerUrl"] = "http://watchtower:8080",
            ["Update:WatchtowerToken"] = "secret-token",
        });

        var result = await service.StartAsync().WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(result.Started);
        Assert.Null(result.Error);
        var state = await service.CheckStateAsync();
        Assert.True(state.UpdateRunning);
        await handler.RequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        responseGate.SetResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    [Fact]
    public async Task WatchtowerRefusalClearsTheRunningFlag()
    {
        using var handler = new UpdateHandler([], request => request.RequestUri!.AbsolutePath == "/v1/update"
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : Json("""{"tag_name":"v1.1.0"}"""));
        using var http = new HttpClient(handler);
        var service = CreateService(http, new Dictionary<string, string?>
        {
            ["JESTY_BUILD_VERSION"] = "v1.0.0",
            ["JESTY_BUILD_SHA"] = CurrentSha,
            ["JESTY_BUILD_CHANNEL"] = "release",
            ["Update:WatchtowerUrl"] = "http://watchtower:8080",
            ["Update:WatchtowerToken"] = "secret-token",
        });

        var result = await service.StartAsync();

        Assert.True(result.Started);
        var state = await service.CheckStateAsync();
        Assert.False(state.UpdateRunning);
    }

    [Fact]
    public async Task WatchtowerSuccessWithoutRestartClearsTheRunningFlag()
    {
        using var handler = new UpdateHandler([], request => request.RequestUri!.AbsolutePath == "/v1/update"
            ? new HttpResponseMessage(HttpStatusCode.OK)
            : Json("""{"tag_name":"v1.1.0"}"""));
        using var http = new HttpClient(handler);
        var service = CreateService(http, new Dictionary<string, string?>
        {
            ["JESTY_BUILD_VERSION"] = "v1.0.0",
            ["JESTY_BUILD_SHA"] = CurrentSha,
            ["JESTY_BUILD_CHANNEL"] = "release",
            ["Update:WatchtowerUrl"] = "http://watchtower:8080",
            ["Update:WatchtowerToken"] = "secret-token",
            ["Update:WatchtowerVerifyDelayMs"] = "20",
        });

        var result = await service.StartAsync();

        Assert.True(result.Started);
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (!(await service.CheckStateAsync()).UpdateRunning)
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.Fail("UpdateRunning stayed set after a no-op Watchtower 200 response.");
    }

    [Fact]
    public async Task LocalBuildReportsThatItCannotSelfUpdate()
    {
        using var handler = new UpdateHandler([], _ => Json("{}"));
        using var http = new HttpClient(handler);
        var service = CreateService(http, new Dictionary<string, string?>
        {
            ["JESTY_BUILD_VERSION"] = "local",
            ["JESTY_BUILD_SHA"] = "local",
            ["JESTY_BUILD_CHANNEL"] = "main",
        });

        var status = await service.CheckAsync();

        Assert.False(status.Supported);
        Assert.Contains("release metadata", status.Reason);
    }

    private static ServerUpdateService CreateService(HttpClient http, Dictionary<string, string?> values)
    {
        values["DOTNET_RUNNING_IN_CONTAINER"] = "true";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var environment = new TestHostEnvironment(Path.Combine(Path.GetTempPath(), $"jesty-update-{Guid.NewGuid():N}"));
        return new ServerUpdateService(
            configuration,
            environment,
            new PartyService(TimeProvider.System),
            new StubFactory(http),
            NullLogger<ServerUpdateService>.Instance);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class UpdateHandler(
        List<HttpRequestMessage> requests,
        Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class AsyncUpdateHandler(
        TaskCompletionSource<HttpResponseMessage> responseGate) : HttpMessageHandler
    {
        public TaskCompletionSource RequestStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/v1/update")
            {
                RequestStarted.TrySetResult();
                return responseGate.Task;
            }

            return Task.FromResult(Json("""{"tag_name":"v1.1.0"}"""));
        }
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Local.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
