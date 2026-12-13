using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Jesty.Music.Api.Infrastructure.Logging;

/// <summary>
/// Sends every log line to <see cref="MongoLogStore"/>. Driver and store logs
/// are skipped so a database problem cannot loop into the database itself.
/// </summary>
public sealed class MongoLoggerProvider(MongoLogStore store) : ILoggerProvider
{
    private const int MaxMessageLength = 4_000;
    private const int MaxExceptionLength = 8_000;

    public ILogger CreateLogger(string categoryName) => new MongoLogger(store, categoryName);

    public void Dispose()
    {
    }

    private sealed class MongoLogger(MongoLogStore store, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None && store.Enabled && !IsRecursiveCategory();

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            if (string.IsNullOrWhiteSpace(message) && exception is null)
            {
                return;
            }

            store.Enqueue(new MongoLogDocument
            {
                TimestampUtc = DateTime.UtcNow,
                Level = logLevel.ToString(),
                Category = category,
                Message = Truncate(message, MaxMessageLength),
                Exception = exception is null ? null : Truncate(exception.ToString(), MaxExceptionLength),
                TraceId = Activity.Current?.TraceId.ToString()
            });
        }

        private bool IsRecursiveCategory() =>
            category.StartsWith("MongoDB", StringComparison.OrdinalIgnoreCase)
            || category.StartsWith(
                "Jesty.Music.Api.Infrastructure.Logging",
                StringComparison.OrdinalIgnoreCase);

        private static string Truncate(string value, int maxLength) =>
            value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength), "…");
    }
}
