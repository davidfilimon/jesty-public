using System.Threading.Channels;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;

namespace Jesty.Music.Api.Infrastructure.Logging;

/// <summary>One application log line, shaped for easy querying in MongoDB.</summary>
public sealed class MongoLogDocument
{
    [BsonId]
    public ObjectId Id { get; set; }

    [BsonElement("timestamp")]
    public DateTime TimestampUtc { get; set; }

    [BsonElement("level")]
    public string Level { get; set; } = "Information";

    [BsonElement("category")]
    public string Category { get; set; } = "";

    [BsonElement("message")]
    public string Message { get; set; } = "";

    [BsonElement("exception")]
    [BsonIgnoreIfNull]
    public string? Exception { get; set; }

    [BsonElement("traceId")]
    [BsonIgnoreIfNull]
    public string? TraceId { get; set; }
}

/// <summary>One HTTP request, including the error text the client received.</summary>
public sealed class MongoRequestLogDocument
{
    [BsonId]
    public ObjectId Id { get; set; }

    [BsonElement("timestamp")]
    public DateTime TimestampUtc { get; set; }

    [BsonElement("method")]
    public string Method { get; set; } = "";

    [BsonElement("path")]
    public string Path { get; set; } = "";

    [BsonElement("statusCode")]
    public int StatusCode { get; set; }

    [BsonElement("durationMs")]
    public double DurationMs { get; set; }

    [BsonElement("userId")]
    [BsonIgnoreIfNull]
    public string? UserId { get; set; }

    [BsonElement("user")]
    [BsonIgnoreIfNull]
    public string? User { get; set; }

    [BsonElement("remoteAddress")]
    [BsonIgnoreIfNull]
    public string? RemoteAddress { get; set; }

    [BsonElement("userAgent")]
    [BsonIgnoreIfNull]
    public string? UserAgent { get; set; }

    [BsonElement("error")]
    [BsonIgnoreIfNull]
    public string? Error { get; set; }

    [BsonElement("traceId")]
    [BsonIgnoreIfNull]
    public string? TraceId { get; set; }
}

/// <summary>Combined view returned by <c>GET /api/server/logs</c>.</summary>
public sealed record LogFeedEntry(
    string Kind,
    DateTime TimestampUtc,
    string? Level,
    string? Category,
    string? Message,
    string? Exception,
    string? Method,
    string? Path,
    int? StatusCode,
    double? DurationMs,
    string? User,
    string? Error,
    string? TraceId);

/// <summary>
/// Writes the server's logs to MongoDB. Everything is buffered in a bounded
/// channel and written in batches on a background task, so a slow database
/// never blocks a request. If MongoDB is down the store keeps retrying and
/// drops documents instead of growing without bound.
/// </summary>
public sealed class MongoLogStore : BackgroundService
{
    private const int BatchSize = 256;
    private const int QueueCapacity = 10_000;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    private readonly MongoLogOptions options;
    private readonly Channel<LogRecord> channel = Channel.CreateBounded<LogRecord>(
        new BoundedChannelOptions(QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

    private IMongoCollection<MongoLogDocument>? logs;
    private IMongoCollection<MongoRequestLogDocument>? requests;
    // The client owns connection pools and timers; keep the live one so a failed
    // reconnect can dispose it instead of leaking a client every 30 seconds.
    private MongoClient? mongoClient;

    public MongoLogStore(IOptions<MongoLogOptions> options)
    {
        this.options = options.Value;
    }

    public bool Enabled => options.Enabled;

    public bool Available => logs is not null && requests is not null;

    public void Enqueue(MongoLogDocument document)
    {
        if (options.Enabled)
        {
            channel.Writer.TryWrite(new AppLogRecord(document));
        }
    }

    public void Enqueue(MongoRequestLogDocument document)
    {
        if (options.Enabled)
        {
            channel.Writer.TryWrite(new RequestLogRecord(document));
        }
    }

    /// <summary>Newest application and request logs, merged by timestamp.</summary>
    public async Task<IReadOnlyList<LogFeedEntry>> GetRecentAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (!Available)
        {
            throw new InvalidOperationException(options.Enabled
                ? "Log storage (MongoDB) is not reachable right now. Start it with `docker compose up -d mongo` and try again."
                : "Log storage is disabled in the server configuration (Mongo:Enabled is false).");
        }

        var recentLogs = logs!
            .Find(FilterDefinition<MongoLogDocument>.Empty)
            .Sort(Builders<MongoLogDocument>.Sort.Descending(document => document.TimestampUtc))
            .Limit(limit)
            .ToListAsync(cancellationToken);
        var recentRequests = requests!
            .Find(FilterDefinition<MongoRequestLogDocument>.Empty)
            .Sort(Builders<MongoRequestLogDocument>.Sort.Descending(document => document.TimestampUtc))
            .Limit(limit)
            .ToListAsync(cancellationToken);

        await Task.WhenAll(recentLogs, recentRequests);

        return recentLogs.Result.Select(ToEntry)
            .Concat(recentRequests.Result.Select(ToEntry))
            .OrderByDescending(entry => entry.TimestampUtc)
            .Take(limit)
            .ToArray();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            Console.Error.WriteLine("MongoDB log storage is disabled; logs stay on the console.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            if (!Available && !await TryConnectAsync(stoppingToken))
            {
                try
                {
                    await Task.Delay(RetryDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                continue;
            }

            try
            {
                await PumpAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(
                    $"MongoDB log writer stopped ({exception.Message}); retrying in {RetryDelay.TotalSeconds} seconds.");
                logs = null;
                requests = null;
                mongoClient?.Dispose();
                mongoClient = null;
            }
        }

        await FlushAsync();
    }

    public override void Dispose()
    {
        mongoClient?.Dispose();
        mongoClient = null;
        base.Dispose();
    }

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        while (await channel.Reader.WaitToReadAsync(cancellationToken))
        {
            var batch = new List<LogRecord>(BatchSize);
            while (batch.Count < BatchSize && channel.Reader.TryRead(out var record))
            {
                batch.Add(record);
            }

            await WriteBatchAsync(batch, cancellationToken);
        }
    }

    private async Task WriteBatchAsync(IReadOnlyCollection<LogRecord> batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0 || logs is null || requests is null)
        {
            return;
        }

        var appLogs = batch.OfType<AppLogRecord>().Select(record => record.Document).ToArray();
        if (appLogs.Length > 0)
        {
            await logs.InsertManyAsync(
                appLogs,
                new InsertManyOptions { IsOrdered = false },
                cancellationToken);
        }

        var requestLogs = batch.OfType<RequestLogRecord>().Select(record => record.Document).ToArray();
        if (requestLogs.Length > 0)
        {
            await requests.InsertManyAsync(
                requestLogs,
                new InsertManyOptions { IsOrdered = false },
                cancellationToken);
        }
    }

    private async Task FlushAsync()
    {
        if (logs is null || requests is null)
        {
            return;
        }

        var remaining = new List<LogRecord>();
        while (channel.Reader.TryRead(out var record))
        {
            remaining.Add(record);
        }

        if (remaining.Count == 0)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await WriteBatchAsync(remaining, timeout.Token);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(
                $"Could not flush the remaining logs to MongoDB on shutdown: {exception.Message}");
        }
    }

    private async Task<bool> TryConnectAsync(CancellationToken cancellationToken)
    {
        MongoClient client;
        try
        {
            var settings = MongoClientSettings.FromConnectionString(options.ConnectionString);
            settings.ServerSelectionTimeout = ConnectTimeout;
            settings.ConnectTimeout = ConnectTimeout;
            client = new MongoClient(settings);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A malformed connection string must not crash the server; log it and
            // retry like any other unreachable database.
            Console.Error.WriteLine(
                $"MongoDB log storage has an invalid connection string ({exception.Message}); retrying in {RetryDelay.TotalSeconds} seconds.");
            return false;
        }

        try
        {
            var database = client.GetDatabase(options.Database);
            await database.RunCommandAsync<BsonDocument>(
                new BsonDocument("ping", 1),
                cancellationToken: cancellationToken);

            var logCollection = database.GetCollection<MongoLogDocument>(options.LogsCollection);
            var requestCollection = database.GetCollection<MongoRequestLogDocument>(options.RequestsCollection);
            await EnsureIndexesAsync(logCollection, requestCollection, cancellationToken);

            var previous = mongoClient;
            mongoClient = client;
            previous?.Dispose();
            logs = logCollection;
            requests = requestCollection;
            Console.Error.WriteLine(
                $"Connected to MongoDB log storage (database {options.Database}).");
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            client.Dispose();
            Console.Error.WriteLine(
                $"MongoDB log storage is not reachable ({exception.Message}); retrying in {RetryDelay.TotalSeconds} seconds.");
            return false;
        }
    }

    private async Task EnsureIndexesAsync(
        IMongoCollection<MongoLogDocument> logCollection,
        IMongoCollection<MongoRequestLogDocument> requestCollection,
        CancellationToken cancellationToken)
    {
        // A TTL index keeps the database small without any cleanup job. The
        // second index makes "recent errors first" queries cheap.
        var retention = TimeSpan.FromDays(Math.Max(1, options.RetentionDays));

        await EnsureIndexAsync(
            logCollection,
            new CreateIndexModel<MongoLogDocument>(
                Builders<MongoLogDocument>.IndexKeys.Descending(document => document.TimestampUtc),
                new CreateIndexOptions { Name = "timestamp_ttl", ExpireAfter = retention }),
            cancellationToken);
        await EnsureIndexAsync(
            logCollection,
            new CreateIndexModel<MongoLogDocument>(
                Builders<MongoLogDocument>.IndexKeys
                    .Ascending(document => document.Level)
                    .Descending(document => document.TimestampUtc),
                new CreateIndexOptions { Name = "level_timestamp" }),
            cancellationToken);
        await EnsureIndexAsync(
            requestCollection,
            new CreateIndexModel<MongoRequestLogDocument>(
                Builders<MongoRequestLogDocument>.IndexKeys.Descending(document => document.TimestampUtc),
                new CreateIndexOptions { Name = "timestamp_ttl", ExpireAfter = retention }),
            cancellationToken);
        await EnsureIndexAsync(
            requestCollection,
            new CreateIndexModel<MongoRequestLogDocument>(
                Builders<MongoRequestLogDocument>.IndexKeys
                    .Ascending(document => document.StatusCode)
                    .Descending(document => document.TimestampUtc),
                new CreateIndexOptions { Name = "status_timestamp" }),
            cancellationToken);
    }

    private static async Task EnsureIndexAsync<T>(
        IMongoCollection<T> collection,
        CreateIndexModel<T> model,
        CancellationToken cancellationToken)
    {
        try
        {
            await collection.Indexes.CreateOneAsync(model, cancellationToken: cancellationToken);
        }
        catch (MongoCommandException exception) when (
            exception.Code is 85 or 86
            || exception.CodeName is "IndexOptionsConflict" or "IndexKeySpecsConflict")
        {
            // Changing Mongo:RetentionDays changes the TTL option of the existing
            // index. Mongo refuses to update it in place, so replace the index.
            if (model.Options.Name is { } name)
            {
                await collection.Indexes.DropOneAsync(name, cancellationToken);
            }

            await collection.Indexes.CreateOneAsync(model, cancellationToken: cancellationToken);
        }
    }

    private static LogFeedEntry ToEntry(MongoLogDocument document) => new(
        "app",
        document.TimestampUtc,
        document.Level,
        document.Category,
        document.Message,
        document.Exception,
        null,
        null,
        null,
        null,
        null,
        null,
        document.TraceId);

    private static LogFeedEntry ToEntry(MongoRequestLogDocument document) => new(
        "request",
        document.TimestampUtc,
        null,
        null,
        null,
        null,
        document.Method,
        document.Path,
        document.StatusCode,
        document.DurationMs,
        document.User,
        document.Error,
        document.TraceId);

    private abstract record LogRecord;

    private sealed record AppLogRecord(MongoLogDocument Document) : LogRecord;

    private sealed record RequestLogRecord(MongoRequestLogDocument Document) : LogRecord;
}
