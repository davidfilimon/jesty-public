using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Jesty.Music.Api.Services;

/// <summary>State of the managed tunnel, for either Cloudflare or Tailscale.</summary>
public sealed record TunnelStatus(
    string State,
    string? BinaryPath,
    DateTimeOffset? StartedAt,
    string? PublicHostname,
    string? LastError,
    string[] RecentOutput,
    string Provider);

/// <summary>What the Tailscale CLI reports about this machine.</summary>
public sealed record TailscaleInfo(
    bool Installed,
    bool LoggedIn,
    string? Hostname,
    string? Url);

/// <summary>
/// Runs the selected tunnel provider for servers without a public IPv4.
///
/// Cloudflare is a foreground <c>cloudflared tunnel run</c> process; the binary
/// is taken from <c>Tunnel:Binary</c>, the PATH, or downloaded once into the
/// data directory on Linux.
///
/// Tailscale uses the installed <c>tailscale</c> daemon: the optional auth key
/// logs the machine in, then <c>tailscale funnel|serve --bg</c> publishes the
/// API. Funnel is reachable from the internet, Serve only from the tailnet.
///
/// If the tunnel cannot run, the rest of the server is unaffected.
/// </summary>
public sealed class TunnelService : IHostedService, IDisposable
{
    private const int MaxOutputLines = 120;

    private readonly SetupService setup;
    private readonly IConfiguration configuration;
    private readonly ILogger<TunnelService> logger;
    private readonly HttpClient http;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim infoGate = new(1, 1);
    private readonly object probeGate = new();
    private readonly LinkedList<string> output = new();

    private Process? process;
    private string state = "stopped";
    private DateTimeOffset? startedAt;
    private string? lastError;
    private string? tailscaleUrl;
    /// <summary>Which provider is actually serving right now, so switching provider
    /// can stop the previous one instead of leaving it running.</summary>
    private string? activeProvider;
    private bool intentionalStop;
    private TailscaleInfo? cachedInfo;
    private DateTimeOffset cachedInfoAt;
    private DateTimeOffset probeAt;
    private string? probeState;
    private string? probeUrl;
    private bool probeRunning;
    /// <summary>Bumped whenever the probe cache is invalidated, so a slow
    /// background probe that started before a start/stop cannot overwrite the
    /// newer state.</summary>
    private int probeGeneration;

    public TunnelService(
        SetupService setup,
        IConfiguration configuration,
        ILogger<TunnelService> logger,
        IHttpClientFactory httpClientFactory)
    {
        this.setup = setup;
        this.configuration = configuration;
        this.logger = logger;
        http = httpClientFactory.CreateClient(nameof(TunnelService));
        http.Timeout = TimeSpan.FromMinutes(10);
    }

    public TunnelStatus GetStatus()
    {
        var document = setup.Read();
        if (document.TunnelProvider == TunnelProviders.Tailscale)
        {
            // Pick up a Funnel/Serve started outside the panel (for example
            // manually from the terminal) and reflect external changes without
            // blocking the request thread.
            SyncTailscaleState(document, synchronous: false);
        }

        lock (output)
        {
            var provider = document.TunnelProvider;
            return new TunnelStatus(
                state,
                provider == TunnelProviders.Tailscale
                    ? ResolveTailscaleBinary() ?? "tailscale"
                    : ResolveCloudflaredPath(),
                startedAt,
                provider == TunnelProviders.Tailscale
                    ? document.PublicHostname ?? tailscaleUrl
                    : document.PublicHostname,
                lastError,
                output.TakeLast(40).ToArray(),
                provider);
        }
    }

    /// <summary>
    /// Reports whether the Tailscale CLI exists and is logged in. Cached for a
    /// few seconds because the setup page polls it.
    /// </summary>
    public async Task<TailscaleInfo> GetTailscaleInfoAsync(
        CancellationToken cancellationToken = default)
    {
        if (TryGetCachedTailscaleInfo(out var cached))
        {
            return cached;
        }

        await infoGate.WaitAsync(cancellationToken);
        try
        {
            if (TryGetCachedTailscaleInfo(out cached))
            {
                return cached;
            }

            var binary = FindTailscaleBinary();
            if (binary is null)
            {
                cachedInfo = new TailscaleInfo(false, false, null, null);
            }
            else
            {
                var loggedIn = false;
                string? hostname = null;
                try
                {
                    var result = await RunCommandAsync(
                        binary,
                        ["status", "--json"],
                        TimeSpan.FromSeconds(8),
                        cancellationToken,
                        echo: false);
                    if (result.ExitCode == 0)
                    {
                        using var json = JsonDocument.Parse(result.Stdout);
                        loggedIn = json.RootElement.TryGetProperty("BackendState", out var backend)
                            && backend.GetString() == "Running";
                        hostname = ReadDnsName(json.RootElement);
                    }
                }
                catch
                {
                    // A missing daemon or permission error means "not logged in".
                }

                cachedInfo = new TailscaleInfo(
                    true,
                    loggedIn,
                    hostname,
                    hostname is null ? null : $"https://{hostname}/");
            }

            cachedInfoAt = DateTimeOffset.UtcNow;
            return cachedInfo!;
        }
        finally
        {
            infoGate.Release();
        }
    }

    public async Task<TunnelStatus> StartAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var document = setup.Read();
            if (document.TunnelProvider == TunnelProviders.Tailscale)
            {
                // Stop a cloudflared process left from the other provider, so it does
                // not keep the tunnel open next to Tailscale.
                if (process is { HasExited: false })
                {
                    await StopCloudflareAsync(cancellationToken);
                }

                return await StartTailscaleAsync(document, cancellationToken);
            }

            // Going back to Cloudflare: clear a Tailscale Serve/Funnel first.
            if (activeProvider == TunnelProviders.Tailscale)
            {
                await StopTailscaleAsync(cancellationToken);
            }

            return await StartCloudflareAsync(document, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<TunnelStatus> StopAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            // Stop whatever is actually running, not merely what the saved setup
            // says: the user may have switched the provider in the form without
            // saving, and a cloudflared process must never be left behind.
            if (process is { HasExited: false })
            {
                return await StopCloudflareAsync(cancellationToken);
            }

            if (activeProvider == TunnelProviders.Tailscale)
            {
                return await StopTailscaleAsync(cancellationToken);
            }

            var document = setup.Read();
            return document.TunnelProvider == TunnelProviders.Tailscale
                ? await StopTailscaleAsync(cancellationToken)
                : await StopCloudflareAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    Task IHostedService.StartAsync(CancellationToken cancellationToken)
    {
        var document = setup.Read();
        var hasCredentials = document.TunnelProvider == TunnelProviders.Tailscale
            || !string.IsNullOrWhiteSpace(document.TunnelToken);
        if (document.Mode == NetworkModes.Tunnel && hasCredentials)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await StartAsync(CancellationToken.None);
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Could not start the tunnel on launch.");
                }
            });
        }

        return Task.CompletedTask;
    }

    async Task IHostedService.StopAsync(CancellationToken cancellationToken) =>
        await StopAsync(cancellationToken);

    public void Dispose()
    {
        try
        {
            if (process is { HasExited: false })
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best effort on shutdown.
        }

        process?.Dispose();
        gate.Dispose();
        infoGate.Dispose();
        http.Dispose();
    }

    /* ------------------------------------------------------- Cloudflare --- */

    private async Task<TunnelStatus> StartCloudflareAsync(
        SetupDocument document,
        CancellationToken cancellationToken)
    {
        if (process is { HasExited: false })
        {
            return GetStatus();
        }

        if (string.IsNullOrWhiteSpace(document.TunnelToken))
        {
            throw new InvalidOperationException(
                "Paste the tunnel token from the Cloudflare Zero Trust dashboard first.");
        }

        var binary = await EnsureCloudflaredBinaryAsync(cancellationToken);
        logger.LogInformation("Starting the Cloudflare tunnel with {Binary}.", binary);

        var startInfo = new ProcessStartInfo(binary)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = WorkingDirectoryFor(binary)
        };
        startInfo.ArgumentList.Add("tunnel");
        startInfo.ArgumentList.Add("run");
        // Pass the secret through the environment so it does not show up in
        // `ps` output.
        startInfo.Environment["TUNNEL_TOKEN"] = document.TunnelToken;
        startInfo.Environment["NO_AUTOUPDATE"] = "true";

        var started = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        started.OutputDataReceived += (_, eventArgs) => AppendLine(eventArgs.Data);
        started.ErrorDataReceived += (_, eventArgs) => AppendLine(eventArgs.Data);
        started.Exited += (_, _) => HandleExit();

        lock (output)
        {
            output.Clear();
            lastError = null;
            state = "starting";
            startedAt = DateTimeOffset.UtcNow;
            intentionalStop = false;
        }

        if (!started.Start())
        {
            started.Dispose();
            throw new InvalidOperationException($"Could not start '{binary}'.");
        }

        started.BeginOutputReadLine();
        started.BeginErrorReadLine();
        process = started;
        activeProvider = TunnelProviders.Cloudflare;
        _ = MarkRunningWhenConnectedAsync(started);

        return GetStatus();
    }

    private async Task<TunnelStatus> StopCloudflareAsync(CancellationToken cancellationToken)
    {
        var running = process;
        if (running is null)
        {
            lock (output)
            {
                state = "stopped";
                startedAt = null;
            }

            return GetStatus();
        }

        intentionalStop = true;
        try
        {
            running.Kill(entireProcessTree: true);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await running.WaitForExitAsync(timeout.Token);
        }
        catch (Exception exception) when (exception is InvalidOperationException or OperationCanceledException)
        {
            // The process was already gone or refused to stop; forget it.
        }

        running.Dispose();
        process = null;
        activeProvider = null;
        lock (output)
        {
            state = "stopped";
            startedAt = null;
            lastError = null;
        }

        return GetStatus();
    }

    private async Task MarkRunningWhenConnectedAsync(Process started)
    {
        await Task.Delay(TimeSpan.FromSeconds(12));
        lock (output)
        {
            if (ReferenceEquals(process, started) && state == "starting" && !started.HasExited)
            {
                state = "running";
            }
        }
    }

    private void HandleExit()
    {
        lock (output)
        {
            state = intentionalStop ? "stopped" : "error";
            lastError ??= output.LastOrDefault(line =>
                line.Contains("ERR", StringComparison.OrdinalIgnoreCase))
                ?? "cloudflared stopped. Check the output below.";
            startedAt = intentionalStop ? null : startedAt;
        }
    }

    private string ResolveCloudflaredPath()
    {
        var configured = configuration["Tunnel:Binary"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var onPath = FindOnPath("cloudflared");
        if (onPath is not null)
        {
            return onPath;
        }

        var dataDirectory = Path.GetDirectoryName(setup.FilePath) ?? AppContext.BaseDirectory;
        return Path.Combine(
            dataDirectory,
            "bin",
            OperatingSystem.IsWindows() ? "cloudflared.exe" : "cloudflared");
    }

    private async Task<string> EnsureCloudflaredBinaryAsync(CancellationToken cancellationToken)
    {
        var path = ResolveCloudflaredPath();
        if (File.Exists(path))
        {
            return path;
        }

        if (!OperatingSystem.IsLinux())
        {
            throw new InvalidOperationException(
                "cloudflared is not installed. Install it (brew install cloudflared) or set Tunnel:Binary, then try again.");
        }

        var asset = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "cloudflared-linux-amd64",
            Architecture.Arm64 => "cloudflared-linux-arm64",
            Architecture.Arm => "cloudflared-linux-arm",
            _ => null
        };
        if (asset is null)
        {
            throw new InvalidOperationException(
                $"No cloudflared build is available for {RuntimeInformation.ProcessArchitecture}.");
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var url = $"https://github.com/cloudflare/cloudflared/releases/latest/download/{asset}";
        logger.LogInformation("Downloading cloudflared from {Url}.", url);

        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        using (var response = await http.GetAsync(
            url,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var file = File.Create(temporary);
            await stream.CopyToAsync(file, cancellationToken);
        }

        var size = new FileInfo(temporary).Length;
        if (size < 1_000_000)
        {
            File.Delete(temporary);
            throw new InvalidOperationException(
                "The cloudflared download looked incomplete. Check the server's internet access and try again.");
        }

        var verification = await VerifyCloudflaredChecksumAsync(http, asset, temporary, cancellationToken);
        if (verification == ChecksumResult.Mismatch)
        {
            File.Delete(temporary);
            throw new InvalidOperationException(
                "The cloudflared download did not match the published checksum and was discarded.");
        }
        if (verification == ChecksumResult.Unavailable)
        {
            File.Delete(temporary);
            throw new InvalidOperationException(
                "cloudflared's published checksum could not be checked, so the download was discarded.");
        }

        File.SetUnixFileMode(
            temporary,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        File.Move(temporary, path, overwrite: true);
        logger.LogInformation("Installed cloudflared at {Path}.", path);
        return path;
    }

    private enum ChecksumResult
    {
        Verified,
        Unavailable,
        Mismatch
    }

    /// <summary>
    /// Compares the downloaded binary against the SHA-256 GitHub publishes in the
    /// release metadata. A missing digest or a mismatch discards the file; there
    /// is no TLS-only fallback for an executable downloaded as root.
    /// </summary>
    private static async Task<ChecksumResult> VerifyCloudflaredChecksumAsync(
        HttpClient http,
        string assetName,
        string filePath,
        CancellationToken cancellationToken)
    {
        string? expected = null;
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                "https://api.github.com/repos/cloudflare/cloudflared/releases/latest");
            // GitHub answers 403 to API calls without a User-Agent.
            request.Headers.UserAgent.ParseAdd("jesty-server");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var metadata = await http.SendAsync(request, cancellationToken);
            if (!metadata.IsSuccessStatusCode)
            {
                return ChecksumResult.Unavailable;
            }

            using var document = JsonDocument.Parse(
                await metadata.Content.ReadAsStringAsync(cancellationToken));
            if (!document.RootElement.TryGetProperty("assets", out var assets)
                || assets.ValueKind != JsonValueKind.Array)
            {
                return ChecksumResult.Unavailable;
            }

            foreach (var entry in assets.EnumerateArray())
            {
                if (entry.TryGetProperty("name", out var name)
                    && name.GetString() == assetName
                    && entry.TryGetProperty("digest", out var digest)
                    && digest.ValueKind == JsonValueKind.String)
                {
                    var value = digest.GetString();
                    if (value is not null
                        && value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    {
                        expected = value["sha256:".Length..];
                    }
                }
            }
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            return ChecksumResult.Unavailable;
        }

        if (expected is null)
        {
            return ChecksumResult.Unavailable;
        }

        await using var stream = File.OpenRead(filePath);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)
            ? ChecksumResult.Verified
            : ChecksumResult.Mismatch;
    }

    /* --------------------------------------------------------- Tailscale --- */

    private async Task<TunnelStatus> StartTailscaleAsync(
        SetupDocument document,
        CancellationToken cancellationToken)
    {
        InvalidateTailscaleProbe();
        SyncTailscaleState(document);
        var alreadyRunning = false;
        lock (output)
        {
            alreadyRunning = state == "running";
        }

        // A Funnel/Serve already running (usually started from a terminal) is
        // adopted instead of starting a second listener on port 443.
        if (alreadyRunning)
        {
            activeProvider = TunnelProviders.Tailscale;
            return GetStatus();
        }

        lock (output)
        {
            output.Clear();
            lastError = null;
            state = "starting";
            startedAt = DateTimeOffset.UtcNow;
        }

        try
        {
            var binary = ResolveTailscaleBinary()
                ?? throw new InvalidOperationException(
                    "Tailscale is not installed on this server. Install it with "
                    + "'curl -fsSL https://tailscale.com/install.sh | sh', run "
                    + "'sudo tailscale up', then set Tailscale:Binary if it is not on the PATH.");

            if (!string.IsNullOrWhiteSpace(document.TailscaleAuthKey))
            {
                var login = new List<string> { "up" };
                if (!string.IsNullOrWhiteSpace(document.TailscaleHostname))
                {
                    login.Add("--hostname");
                    login.Add(document.TailscaleHostname.Trim());
                }

                // The auth key goes through the environment so it never shows
                // up in `ps` output.
                var environment = new Dictionary<string, string>
                {
                    ["TS_AUTHKEY"] = document.TailscaleAuthKey.Trim()
                };
                var result = await RunCommandAsync(
                    binary,
                    login,
                    TimeSpan.FromSeconds(120),
                    cancellationToken,
                    environment);
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        TailscaleError(result, "Tailscale could not log in."));
                }
            }
            else if (!await TailscaleIsRunningAsync(binary, cancellationToken))
            {
                throw new InvalidOperationException(
                    "Tailscale is installed but this machine is not logged in. "
                    + "Run 'sudo tailscale up' on the server, or save an auth key here.");
            }

            var mode = TailscaleModes.IsValid(document.TailscaleMode)
                ? document.TailscaleMode
                : TailscaleModes.Funnel;
            var target = $"http://127.0.0.1:{document.Port}";
            var serve = await RunCommandAsync(
                binary,
                [mode, "--bg", "--https=443", target],
                TimeSpan.FromSeconds(45),
                cancellationToken);
            if (serve.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    TailscaleError(serve, $"Tailscale could not enable {mode}."));
            }

            tailscaleUrl = await ReadTailscaleUrlAsync(binary, cancellationToken);
            if (tailscaleUrl is not null)
            {
                AppendLine($"{mode} available at {tailscaleUrl}");
            }

            lock (output)
            {
                state = "running";
                lastError = null;
            }

            activeProvider = TunnelProviders.Tailscale;

            RememberTailscaleProbe("running", tailscaleUrl);
            logger.LogInformation("Tailscale {Mode} is serving {Target}.", mode, target);
            InvalidateTailscaleInfo();
            return GetStatus();
        }
        catch (Exception exception)
        {
            lock (output)
            {
                state = "error";
                lastError = exception.Message;
            }

            InvalidateTailscaleProbe();
            InvalidateTailscaleInfo();
            throw;
        }
    }

    private async Task<TunnelStatus> StopTailscaleAsync(CancellationToken cancellationToken)
    {
        var binary = ResolveTailscaleBinary();
        if (binary is not null)
        {
            await RunCommandQuietlyAsync(binary, ["funnel", "reset"], cancellationToken);
            await RunCommandQuietlyAsync(binary, ["serve", "reset"], cancellationToken);
        }

        lock (output)
        {
            state = "stopped";
            startedAt = null;
            lastError = null;
            tailscaleUrl = null;
        }

        activeProvider = null;

        // Probe again so a Funnel that is still running (for example one
        // started in a terminal, which --bg reset cannot stop) is reported
        // truthfully instead of pretending it stopped. This runs synchronously
        // because start/stop are rare and the returned status must be accurate.
        InvalidateTailscaleProbe();
        SyncTailscaleState(setup.Read(), synchronous: true);
        InvalidateTailscaleInfo();
        return GetStatus();
    }

    private async Task<bool> TailscaleIsRunningAsync(
        string binary,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunCommandAsync(
                binary,
                ["status", "--json"],
                TimeSpan.FromSeconds(10),
                cancellationToken,
                echo: false);
            if (result.ExitCode != 0)
            {
                return false;
            }

            using var json = JsonDocument.Parse(result.Stdout);
            return json.RootElement.TryGetProperty("BackendState", out var backend)
                && backend.GetString() == "Running";
        }
        catch
        {
            return false;
        }
    }

    private async Task<string?> ReadTailscaleUrlAsync(
        string binary,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await RunCommandAsync(
                binary,
                ["status", "--json"],
                TimeSpan.FromSeconds(10),
                cancellationToken,
                echo: false);
            if (result.ExitCode != 0)
            {
                return null;
            }

            using var json = JsonDocument.Parse(result.Stdout);
            var hostname = ReadDnsName(json.RootElement);
            return hostname is null ? null : $"https://{hostname}/";
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadDnsName(JsonElement root)
    {
        if (!root.TryGetProperty("Self", out var self)
            || !self.TryGetProperty("DNSName", out var dns)
            || string.IsNullOrWhiteSpace(dns.GetString()))
        {
            return null;
        }

        return dns.GetString()!.TrimEnd('.');
    }

    /// <summary>
    /// Reflects a Funnel/Serve that was started outside the panel and notices
    /// when it is turned off externally. The CLI is probed at most every few
    /// seconds, so the dashboard can poll this freely.
    /// </summary>
    private void SyncTailscaleState(SetupDocument document, bool synchronous = true)
    {
        string? probedState;
        string? probedUrl;
        var startProbe = false;
        var generation = 0;
        lock (probeGate)
        {
            if (DateTimeOffset.UtcNow - probeAt > TimeSpan.FromSeconds(8))
            {
                if (synchronous)
                {
                    var result = ProbeTailscale(document);
                    probeState = result.State;
                    probeUrl = result.Url;
                    probeAt = DateTimeOffset.UtcNow;
                }
                else if (!probeRunning)
                {
                    // Status polling must not block an HTTP thread on the CLI: the
                    // probe runs in the background and the next poll reads it.
                    probeRunning = true;
                    generation = probeGeneration;
                    startProbe = true;
                }
            }

            probedState = probeState;
            probedUrl = probeUrl;
        }

        if (startProbe)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    var result = ProbeTailscale(document);
                    lock (probeGate)
                    {
                        // Drop a result that was made stale by a start/stop during
                        // the probe; the newer probe wins.
                        if (generation == probeGeneration)
                        {
                            probeState = result.State;
                            probeUrl = result.Url;
                            probeAt = DateTimeOffset.UtcNow;
                        }
                    }
                }
                finally
                {
                    lock (probeGate)
                    {
                        probeRunning = false;
                    }
                }
            });
        }

        if (probedState is null)
        {
            return;
        }

        lock (output)
        {
            if (state == "starting")
            {
                return;
            }

            if (probedState == "running")
            {
                state = "running";
                lastError = null;
                tailscaleUrl = probedUrl ?? tailscaleUrl;
            }
            else if (state is "running" or "stopped")
            {
                state = "stopped";
                tailscaleUrl = null;
            }
        }
    }

    private (string? State, string? Url) ProbeTailscale(SetupDocument document)
    {
        var binary = ResolveTailscaleBinary();
        if (binary is null)
        {
            return (null, null);
        }

        try
        {
            var json = RunCommand(
                binary,
                ["serve", "status", "--json"],
                TimeSpan.FromSeconds(5),
                echo: false);
            if (json.ExitCode == 0
                && TryParseServeStatus(json.Stdout, document.Port, out var url))
            {
                return ("running", url);
            }
        }
        catch
        {
            // Older CLIs may not support --json; try the text output.
        }

        try
        {
            var text = RunCommand(
                binary,
                ["serve", "status"],
                TimeSpan.FromSeconds(5),
                echo: false);
            if (text.ExitCode == 0)
            {
                return text.Stdout.Contains($":{document.Port}", StringComparison.Ordinal)
                    ? ("running", ExtractHttpsUrl(text.Stdout))
                    : ("stopped", null);
            }
        }
        catch
        {
            // Leave the previous state alone when the CLI cannot answer.
        }

        return (null, null);
    }

    private static bool TryParseServeStatus(string json, int port, out string? url)
    {
        url = null;
        try
        {
            using var parsed = JsonDocument.Parse(json);
            var root = parsed.RootElement;
            if (root.TryGetProperty("Web", out var web) && TryFindProxy(web, port, out url))
            {
                return true;
            }

            // A Funnel started in the foreground (without --bg) is reported
            // under "Foreground" instead of the top-level "Web".
            if (root.TryGetProperty("Foreground", out var foreground)
                && foreground.ValueKind == JsonValueKind.Object)
            {
                foreach (var listener in foreground.EnumerateObject())
                {
                    if (listener.Value.TryGetProperty("Web", out var listenerWeb)
                        && TryFindProxy(listenerWeb, port, out url))
                    {
                        return true;
                    }
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private static bool TryFindProxy(JsonElement web, int port, out string? url)
    {
        url = null;
        if (web.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var host in web.EnumerateObject())
        {
            if (!host.Value.TryGetProperty("Handlers", out var handlers)
                || handlers.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var handler in handlers.EnumerateObject())
            {
                if (!handler.Value.TryGetProperty("Proxy", out var proxy))
                {
                    continue;
                }

                var target = proxy.GetString();
                if (target is null
                    || !target.Contains($":{port}", StringComparison.Ordinal))
                {
                    continue;
                }

                var name = host.Name;
                var colon = name.LastIndexOf(':');
                var hostOnly = colon > 0 ? name[..colon] : name;
                url = $"https://{hostOnly.TrimEnd('.')}/";
                return true;
            }
        }

        return false;
    }

    private static string? ExtractHttpsUrl(string text)
    {
        foreach (var line in text.Split('\n'))
        {
            var index = line.IndexOf("https://", StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            var end = index;
            while (end < line.Length
                && !char.IsWhiteSpace(line[end])
                && line[end] is not '(' and not ')' and not ',')
            {
                end++;
            }

            return line[index..end];
        }

        return null;
    }

    private CommandResult RunCommand(
        string binary,
        string[] arguments,
        TimeSpan timeout,
        bool echo)
    {
        return RunCommandAsync(binary, arguments, timeout, CancellationToken.None, echo: echo)
            .GetAwaiter()
            .GetResult();
    }

    private void RememberTailscaleProbe(string state, string? url)
    {
        lock (probeGate)
        {
            probeState = state;
            probeUrl = url;
            probeAt = DateTimeOffset.UtcNow;
        }
    }

    private void InvalidateTailscaleProbe()
    {
        lock (probeGate)
        {
            probeState = null;
            probeUrl = null;
            probeAt = DateTimeOffset.MinValue;
            probeGeneration++;
            probeRunning = false;
        }
    }

    private string? ResolveTailscaleBinary()
    {
        var configured = configuration["Tailscale:Binary"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return File.Exists(configured) ? configured : null;
        }

        return FindOnPath("tailscale");
    }

    private static string TailscaleError(CommandResult result, string fallback)
    {
        var detail = result.Lines
            .Where(line => !line.Equals("Success.", StringComparison.OrdinalIgnoreCase))
            .TakeLast(2)
            .ToArray();
        var text = string.Join(' ', detail);
        if (text.Contains("listener already exists", StringComparison.OrdinalIgnoreCase))
        {
            return "Port 443 is already used by another Tailscale Serve/Funnel. "
                + "Stop it (Ctrl+C in the terminal running 'tailscale funnel', or run "
                + "'tailscale funnel reset'), then press Start again.";
        }

        return detail.Length == 0 ? fallback : $"{fallback} {text}";
    }

    private async Task RunCommandQuietlyAsync(
        string binary,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        try
        {
            await RunCommandAsync(
                binary,
                arguments,
                TimeSpan.FromSeconds(15),
                cancellationToken,
                echo: false);
        }
        catch
        {
            // Stopping is best effort: the tunnel may already be off.
        }
    }

    /* ----------------------------------------------------------- Helpers --- */

    private sealed record CommandResult(
        int ExitCode,
        string Stdout,
        string Stderr,
        string[] Lines);

    private async Task<CommandResult> RunCommandAsync(
        string binary,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null,
        bool echo = true)
    {
        var startInfo = new ProcessStartInfo(binary)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = WorkingDirectoryFor(binary)
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach (var pair in environment)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }

        using var command = new Process { StartInfo = startInfo };
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        if (!command.Start())
        {
            throw new InvalidOperationException($"Could not run '{binary}'.");
        }

        var stdoutTask = command.StandardOutput.ReadToEndAsync();
        var stderrTask = command.StandardError.ReadToEndAsync();
        try
        {
            await command.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException exception)
        {
            try
            {
                command.Kill(entireProcessTree: true);
            }
            catch
            {
                // Already gone.
            }

            try
            {
                await Task.WhenAll(stdoutTask, stderrTask);
            }
            catch
            {
                // Ignore output races after a kill.
            }

            throw new InvalidOperationException(
                $"'{Path.GetFileName(binary)}' did not finish within {timeout.TotalSeconds:0}s.",
                exception);
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        var lines = (stdout + "\n" + stderr)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (echo)
        {
            foreach (var line in lines)
            {
                AppendLine(line);
            }
        }

        return new CommandResult(command.ExitCode, stdout, stderr, lines);
    }

    private void AppendLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        lock (output)
        {
            output.AddLast(line.TrimEnd());
            while (output.Count > MaxOutputLines)
            {
                output.RemoveFirst();
            }

            if (state == "starting"
                && line.Contains("Registered tunnel connection", StringComparison.OrdinalIgnoreCase))
            {
                state = "running";
            }
        }
    }

    private bool TryGetCachedTailscaleInfo(out TailscaleInfo info)
    {
        if (cachedInfo is { } cached
            && DateTimeOffset.UtcNow - cachedInfoAt < TimeSpan.FromSeconds(10))
        {
            info = cached;
            return true;
        }

        info = null!;
        return false;
    }

    private void InvalidateTailscaleInfo()
    {
        cachedInfo = null;
        cachedInfoAt = DateTimeOffset.MinValue;
    }

    private string? FindTailscaleBinary() => ResolveTailscaleBinary();

    private static string WorkingDirectoryFor(string binary)
    {
        var directory = Path.GetDirectoryName(binary);
        return string.IsNullOrEmpty(directory) ? AppContext.BaseDirectory : directory;
    }

    private static string? FindOnPath(string executable)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, executable);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
