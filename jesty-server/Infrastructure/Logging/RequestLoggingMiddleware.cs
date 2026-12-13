using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Jesty.Music.Api.Api;
using Jesty.Music.Api.Services;

namespace Jesty.Music.Api.Infrastructure.Logging;

/// <summary>
/// Records one document per API request: who called what, how long it took and,
/// for failures, the reason the client was shown. Streaming and image endpoints
/// are skipped because they are frequent and carry no useful error text.
/// </summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next)
{
    private const int CaptureLimit = 4_096;
    private static readonly string[] SkippedSuffixes = ["/stream", "/artwork", "/cover", "/avatar"];

    public async Task InvokeAsync(HttpContext context, MongoLogStore store, TelemetryCounters counters)
    {
        if (!context.Request.Path.StartsWithSegments("/api")
            || HttpMethods.IsOptions(context.Request.Method))
        {
            await next(context);
            return;
        }

        if (!store.Enabled || IsSkipped(context.Request.Path))
        {
            // Errors thrown here are handled by the exception handler above;
            // still count the request so the dashboard sees real traffic.
            try
            {
                await next(context);
                counters.Record(context.Response.StatusCode);
            }
            catch
            {
                counters.Record(StatusCodes.Status500InternalServerError);
                throw;
            }

            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var body = new CapturingStream(context.Response.Body, CaptureLimit);
        context.Response.Body = body;
        Exception? failure = null;

        try
        {
            await next(context);
        }
        catch (Exception exception)
        {
            failure = exception;
            throw;
        }
        finally
        {
            context.Response.Body = body.Inner;
            stopwatch.Stop();

            var statusCode = failure is null
                ? context.Response.StatusCode
                : StatusCodes.Status500InternalServerError;
            counters.Record(statusCode);
            var error = statusCode >= 400
                ? ReadError(body)
                    ?? failure?.Message
                    ?? ApiErrors.ExplainStatusCode(statusCode)
                : null;

            store.Enqueue(new MongoRequestLogDocument
            {
                TimestampUtc = DateTime.UtcNow,
                Method = context.Request.Method,
                Path = context.Request.Path.Value ?? "/",
                StatusCode = statusCode,
                DurationMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1),
                UserId = context.User.GetUserId()?.ToString(),
                User = context.User.FindFirst("unique_name")?.Value
                    ?? context.User.Identity?.Name,
                RemoteAddress = context.Connection.RemoteIpAddress?.ToString(),
                UserAgent = context.Request.Headers.UserAgent.ToString() is { Length: > 0 } agent
                    ? agent
                    : null,
                Error = error,
                TraceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
            });
        }
    }

    private static bool IsSkipped(PathString path) =>
        path.StartsWithSegments("/api/account/avatar")
        || SkippedSuffixes.Any(suffix =>
            path.Value?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == true);

    private static string? ReadError(CapturingStream body)
    {
        var text = body.CapturedText();
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var key in new[] { "error", "detail", "title" })
                {
                    if (document.RootElement.TryGetProperty(key, out var value)
                        && value.ValueKind == JsonValueKind.String
                        && value.GetString() is { Length: > 0 } message)
                    {
                        return message;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON (for example an HTML error page from a proxy); keep the text.
        }

        return text.Length <= 500 ? text : text[..500];
    }

    /// <summary>
    /// Passes writes straight through to the real response body while copying
    /// the first few kilobytes, so failures can be logged without buffering
    /// whole responses in memory.
    /// </summary>
    private sealed class CapturingStream(Stream inner, int limit) : Stream
    {
        private readonly MemoryStream captured = new();

        public Stream Inner { get; } = inner;

        public string? CapturedText()
        {
            if (captured.Length == 0)
            {
                return null;
            }

            return Encoding.UTF8.GetString(captured.GetBuffer(), 0, (int)captured.Length);
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Capture(buffer.AsSpan(offset, count));
            Inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Capture(buffer);
            Inner.Write(buffer);
        }

        public override Task WriteAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            Capture(buffer.AsSpan(offset, count));
            return Inner.WriteAsync(buffer, offset, count, cancellationToken);
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            Capture(buffer.Span);
            return Inner.WriteAsync(buffer, cancellationToken);
        }

        public override void Flush() => Inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            Inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                captured.Dispose();
            }

            base.Dispose(disposing);
        }

        private void Capture(ReadOnlySpan<byte> buffer)
        {
            var remaining = limit - (int)captured.Length;
            if (remaining > 0)
            {
                captured.Write(buffer[..Math.Min(remaining, buffer.Length)]);
            }
        }
    }
}
