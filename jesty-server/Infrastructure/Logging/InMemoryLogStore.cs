using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Jesty.Music.Api.Infrastructure.Logging;

public sealed record LiveLogEntry(
    DateTimeOffset TimestampUtc,
    string Level,
    string Category,
    string Message,
    string? Exception,
    string? TraceId);

/// <summary>
/// A tiny bounded ring buffer of the latest log lines, used by the admin
/// console so it works even when MongoDB is not running.
/// </summary>
public sealed class InMemoryLogStore
{
    private const int Capacity = 500;
    private readonly Queue<LiveLogEntry> entries = new();
    private readonly object gate = new();

    public void Add(LiveLogEntry entry)
    {
        lock (gate)
        {
            entries.Enqueue(entry);
            while (entries.Count > Capacity)
            {
                entries.Dequeue();
            }
        }
    }

    public IReadOnlyList<LiveLogEntry> Snapshot(int limit)
    {
        lock (gate)
        {
            return entries.TakeLast(Math.Clamp(limit, 1, Capacity)).ToArray();
        }
    }
}

/// <summary>Feeds <see cref="InMemoryLogStore"/> from the logging pipeline.</summary>
public sealed class InMemoryLoggerProvider(InMemoryLogStore store) : ILoggerProvider
{
    private const int MaxMessageLength = 2_000;
    private const int MaxExceptionLength = 4_000;

    public ILogger CreateLogger(string categoryName) => new BufferLogger(store, categoryName);

    public void Dispose()
    {
    }

    private sealed class BufferLogger(InMemoryLogStore store, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None
            && !IsRecursiveCategory()
            && !IsQueryNoise(logLevel);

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

            store.Add(new LiveLogEntry(
                DateTimeOffset.UtcNow,
                logLevel.ToString(),
                category,
                Truncate(message, MaxMessageLength),
                exception is null ? null : Truncate(exception.ToString(), MaxExceptionLength),
                Activity.Current?.TraceId.ToString()));
        }

        private bool IsRecursiveCategory() =>
            category.StartsWith("MongoDB", StringComparison.OrdinalIgnoreCase)
            || category.StartsWith(
                "Jesty.Music.Api.Infrastructure.Logging",
                StringComparison.OrdinalIgnoreCase);

        // Entity Framework logs every SQL command at Information level, which
        // would bury the panel's own messages in the live console.
        private bool IsQueryNoise(LogLevel logLevel) =>
            logLevel < LogLevel.Warning
            && category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase);

        private static string Truncate(string value, int maxLength) =>
            value.Length <= maxLength ? value : string.Concat(value.AsSpan(0, maxLength), "…");
    }
}
