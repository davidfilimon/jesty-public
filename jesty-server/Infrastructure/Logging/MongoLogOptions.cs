namespace Jesty.Music.Api.Infrastructure.Logging;

/// <summary>
/// Where application and request logs are stored. The defaults match the
/// MongoDB service in <c>docker-compose.yml</c>; set <c>Mongo:Enabled</c> to
/// false to keep everything in the console only.
/// </summary>
public sealed class MongoLogOptions
{
    public bool Enabled { get; set; } = true;

    public string ConnectionString { get; set; } = "mongodb://127.0.0.1:27018";

    public string Database { get; set; } = "jesty";

    public string LogsCollection { get; set; } = "logs";

    public string RequestsCollection { get; set; } = "requests";

    /// <summary>Documents older than this are removed by a MongoDB TTL index.</summary>
    public int RetentionDays { get; set; } = 30;
}
