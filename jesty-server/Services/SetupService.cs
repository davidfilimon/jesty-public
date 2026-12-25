using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jesty.Music.Api.Services;

public static class NetworkModes
{
    public const string Lan = "lan";
    public const string Public = "public";
    public const string Tunnel = "tunnel";

    public static bool IsValid(string? mode) =>
        mode is Lan or Public or Tunnel;
}

public static class TunnelProviders
{
    public const string Cloudflare = "cloudflare";
    public const string Tailscale = "tailscale";

    public static bool IsValid(string? provider) =>
        provider is Cloudflare or Tailscale;
}

public static class TailscaleModes
{
    public const string Funnel = "funnel";
    public const string Serve = "serve";

    public static bool IsValid(string? mode) =>
        mode is Funnel or Serve;
}

/// <summary>Persisted network choices for the setup UI.</summary>
public sealed class SetupDocument
{
    public string Mode { get; set; } = NetworkModes.Lan;

    public int Port { get; set; } = 5080;

    public string? PublicHostname { get; set; }

    public string TunnelProvider { get; set; } = "cloudflare";

    public string? TunnelToken { get; set; }

    /// <summary>Optional Tailscale auth key; when empty the CLI must be logged in already.</summary>
    public string? TailscaleAuthKey { get; set; }

    public string? TailscaleHostname { get; set; }

    /// <summary>funnel = public internet, serve = only devices in the tailnet.</summary>
    public string TailscaleMode { get; set; } = TailscaleModes.Funnel;

    /// <summary>Server-wide toggle for the optional AI Radio DJ.</summary>
    public bool RadioDjEnabled { get; set; } = true;

    /// <summary>Optional Google AI Studio / Gemini API key for studio Radio DJ voices.</summary>
    public string? RadioDjGeminiApiKey { get; set; }

    /// <summary>Gemini TTS model name (for example gemini-2.5-flash-preview-tts).</summary>
    public string? RadioDjGeminiModel { get; set; }

    /// <summary>Station name spoken by the Radio DJ (for example Jesty FM).</summary>
    public string? RadioDjStationName { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>Setup values safe to return to the browser (no tunnel token).</summary>
public sealed record SetupSnapshot(
    string Mode,
    int Port,
    string? PublicHostname,
    string TunnelProvider,
    bool TunnelConfigured,
    string TailscaleMode,
    string? TailscaleHostname,
    DateTimeOffset? UpdatedAt);

/// <summary>
/// Reads and writes the small JSON file that remembers how this server should
/// be exposed. It is deliberately outside the database so a fresh install can
/// be configured before the first account exists.
/// </summary>
public sealed class SetupService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly ILogger<SetupService> logger;
    private readonly object gate = new();
    private volatile string currentMode = NetworkModes.Lan;

    public SetupService(IConfiguration configuration, ILogger<SetupService> logger)
    {
        this.logger = logger;
        FilePath = ResolveFilePath(configuration);
        currentMode = ReadUnlocked().Mode;
    }

    public string FilePath { get; }

    /// <summary>
    /// The mode currently saved, without reading the file on every request. Used
    /// by the forwarded-headers middleware so enabling a tunnel at runtime takes
    /// effect before any restart.
    /// </summary>
    public string CurrentMode => currentMode;

    public SetupDocument Read()
    {
        lock (gate)
        {
            return ReadUnlocked();
        }
    }

    public void Save(SetupDocument document)
    {
        document.UpdatedAt = DateTimeOffset.UtcNow;
        lock (gate)
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = $"{FilePath}.{Guid.NewGuid():N}.tmp";
            if (!OperatingSystem.IsWindows())
            {
                // The file holds the tunnel token, so create it owner-only from
                // the first byte instead of tightening the permissions afterwards.
                var options = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                };
                using (var stream = new FileStream(temporary, options))
                {
                    JsonSerializer.Serialize(stream, document, JsonOptions);
                }
            }
            else
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(document, JsonOptions));
            }

            File.Move(temporary, FilePath, overwrite: true);
            currentMode = document.Mode;
            logger.LogInformation("Saved server setup to {Path}.", FilePath);
        }
    }

    public SetupSnapshot Snapshot()
    {
        var document = Read();
        return new SetupSnapshot(
            document.Mode,
            document.Port,
            document.PublicHostname,
            document.TunnelProvider,
            document.TunnelProvider == TunnelProviders.Tailscale
                ? !string.IsNullOrWhiteSpace(document.TailscaleAuthKey)
                : !string.IsNullOrWhiteSpace(document.TunnelToken),
            document.TailscaleMode,
            document.TailscaleHostname,
            document.UpdatedAt);
    }

    public static string ResolveFilePath(IConfiguration configuration)
    {
        var configured = configuration["Setup:FilePath"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured, AppContext.BaseDirectory);
        }

        var dataRoot = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(dataRoot))
        {
            dataRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "share");
        }

        return Path.Combine(dataRoot, "jesty", "setup.json");
    }

    public static SetupDocument? TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            return JsonSerializer.Deserialize<SetupDocument>(
                File.ReadAllText(path),
                JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private SetupDocument ReadUnlocked()
    {
        var stored = TryLoad(FilePath);
        if (stored is null)
        {
            return new SetupDocument();
        }

        if (!NetworkModes.IsValid(stored.Mode))
        {
            stored.Mode = NetworkModes.Lan;
        }

        currentMode = stored.Mode;

        if (!TunnelProviders.IsValid(stored.TunnelProvider))
        {
            stored.TunnelProvider = TunnelProviders.Cloudflare;
        }

        if (!TailscaleModes.IsValid(stored.TailscaleMode))
        {
            stored.TailscaleMode = TailscaleModes.Funnel;
        }

        if (stored.Port is < 1 or > 65535)
        {
            stored.Port = 5080;
        }

        return stored;
    }
}
