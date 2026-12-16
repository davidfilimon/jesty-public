using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Jesty.Music.Api.Services;

/// <summary>One completed play waiting to be submitted to a scrobbling service.</summary>
public sealed record ScrobbleRequest(
    Guid UserId,
    string Token,
    string Artist,
    string Title,
    string? Album,
    DateTimeOffset ListenedAt,
    int? DurationSeconds);

/// <summary>
/// A small in-memory queue between the request that finished the play and the
/// background submitter, so a slow external service never delays the API call.
/// </summary>
public sealed class ScrobbleQueue
{
    private readonly Channel<ScrobbleRequest> channel =
        Channel.CreateUnbounded<ScrobbleRequest>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    public void Enqueue(ScrobbleRequest request) => channel.Writer.TryWrite(request);

    public IAsyncEnumerable<ScrobbleRequest> ReadAllAsync(CancellationToken cancellationToken) =>
        channel.Reader.ReadAllAsync(cancellationToken);
}

/// <summary>Submits completed plays to ListenBrainz using each account's own token.</summary>
public sealed class ListenBrainzScrobbler(
    IHttpClientFactory httpClients,
    ScrobbleQueue queue,
    ILogger<ListenBrainzScrobbler> logger) : BackgroundService
{
    public const string ClientName = "listenbrainz";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                var client = httpClients.CreateClient(ClientName);
                var payload = JsonSerializer.Serialize(new
                {
                    listen_type = "single",
                    payload = new[]
                    {
                        new
                        {
                            listened_at = item.ListenedAt.ToUnixTimeSeconds(),
                            track_metadata = new
                            {
                                artist_name = item.Artist,
                                track_name = item.Title,
                                release_name = item.Album,
                                additional_info = item.DurationSeconds is { } duration
                                    ? new { duration }
                                    : null
                            }
                        }
                    }
                });
                using var request = new HttpRequestMessage(
                    HttpMethod.Post,
                    "https://api.listenbrainz.org/1/submit-listens")
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Token", item.Token);
                using var response = await client.SendAsync(request, stoppingToken);
                if (!response.IsSuccessStatusCode)
                {
                    logger.LogWarning(
                        "ListenBrainz rejected the scrobble for {Title} with status {Status}.",
                        item.Title,
                        (int)response.StatusCode);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    exception,
                    "Could not submit the ListenBrainz scrobble for {Title}.",
                    item.Title);
            }
        }
    }
}
