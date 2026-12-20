using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Jesty.Music.Api.Services;

public sealed record ServerUpdateStatus(
    bool Supported,
    bool Available,
    string? CurrentRevision,
    string? LatestRevision,
    string? Branch,
    string? Reason,
    DateTimeOffset CheckedAt,
    bool UpdateRunning,
    bool PartyRunning);

public sealed record ServerUpdateStartResult(bool Started, string? Error);

/// <summary>
/// A cheap, local-only view used while an update is running: it reads the git
/// refs the installer already fetched, without contacting the remote.
/// </summary>
public sealed record ServerUpdateState(
    bool Supported,
    bool Available,
    string? CurrentRevision,
    string? LatestRevision,
    bool UpdateRunning,
    bool PartyRunning);

/// <summary>
/// Checks the git checkout the installer keeps and asks the installed
/// <c>jesty-update.service</c> unit to rebuild the server. The unit is a separate
/// systemd job, so stopping <c>jesty.service</c> for the rebuild cannot kill the
/// updater half way through.
/// </summary>
public sealed class ServerUpdateService(
    IConfiguration configuration,
    IHostEnvironment environment,
    PartyService parties,
    IHttpClientFactory httpClientFactory,
    ILogger<ServerUpdateService> logger)
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(20);
    // The start command only enqueues the unit (`--no-block`), so this is a short
    // guard against a hung sudo, not the length of the update itself.
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RunningWindow = TimeSpan.FromMinutes(10);
    private static readonly string[] UpdateUnitPaths =
    [
        "/etc/systemd/system/jesty-update.service",
        "/run/systemd/system/jesty-update.service",
        "/lib/systemd/system/jesty-update.service",
        "/usr/lib/systemd/system/jesty-update.service",
    ];

    private readonly object _gate = new();
    private DateTimeOffset? _runningUntil;
    private int _runningGeneration;
    private readonly object _dockerGate = new();
    private (bool Available, string? LatestRevision)? _dockerLastCheck;

    public async Task<ServerUpdateStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        var source = ResolveSourceDirectory();
        if (source is null)
        {
            if (UsesDockerUpdater())
            {
                return await CheckDockerAsync(cancellationToken);
            }

            return Unsupported(
                "This server was not installed from a git checkout (or an older installer did not record it), so it cannot update itself. Run scripts/update.sh on the server once, or re-run scripts/install.sh --update from a checkout to enable the update card.");
        }

        var branch = await RunGitAsync(source, ["rev-parse", "--abbrev-ref", "HEAD"], cancellationToken);
        var current = await RunGitAsync(source, ["rev-parse", "--short", "HEAD"], cancellationToken);
        if (current.ExitCode != 0)
        {
            var detail = FirstLine(current.Error);
            var hint = detail.Contains("password is required", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("terminal is required", StringComparison.OrdinalIgnoreCase)
                || detail.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
                ? " Re-run scripts/install.sh on the server to repair the update helper."
                : string.Empty;
            return Unsupported(
                $"Could not read the git checkout at {source}. {detail}{hint}".Trim());
        }

        var fetch = await RunGitAsync(source, ["fetch", "--quiet", "--prune"], cancellationToken);
        if (fetch.ExitCode != 0)
        {
            return new ServerUpdateStatus(
                Supported: true,
                Available: false,
                CurrentRevision: FirstLine(current.Output),
                LatestRevision: null,
                Branch: FirstLine(branch.Output),
                Reason: $"Could not reach the repository. {FirstLine(fetch.Error)}".Trim(),
                CheckedAt: DateTimeOffset.UtcNow,
                UpdateRunning: IsRunning,
                PartyRunning: parties.HasActiveListeners());
        }

        var latest = await RunGitAsync(source, ["rev-parse", "--short", "@{u}"], cancellationToken);
        if (latest.ExitCode != 0)
        {
            return new ServerUpdateStatus(
                Supported: true,
                Available: false,
                CurrentRevision: FirstLine(current.Output),
                LatestRevision: null,
                Branch: FirstLine(branch.Output),
                Reason: "The checkout has no upstream branch to compare against.",
                CheckedAt: DateTimeOffset.UtcNow,
                UpdateRunning: IsRunning,
                PartyRunning: parties.HasActiveListeners());
        }

        var currentRevision = FirstLine(current.Output);
        var latestRevision = FirstLine(latest.Output);
        return new ServerUpdateStatus(
            Supported: true,
            Available: currentRevision != latestRevision,
            CurrentRevision: currentRevision,
            LatestRevision: latestRevision,
            Branch: FirstLine(branch.Output),
            Reason: null,
            CheckedAt: DateTimeOffset.UtcNow,
            UpdateRunning: IsRunning,
            PartyRunning: parties.HasActiveListeners());
    }

    /// <summary>
    /// Local-only check used by the admin card while an update runs. It does not
    /// fetch, so polling it every couple of seconds is cheap.
    /// </summary>
    public async Task<ServerUpdateState> CheckStateAsync(CancellationToken cancellationToken = default)
    {
        var source = ResolveSourceDirectory();
        if (source is null)
        {
            if (UsesDockerUpdater())
            {
                var dockerCurrent = DockerCurrentRevision();
                if (dockerCurrent is null)
                {
                    return new ServerUpdateState(
                        false, false, null, null, IsRunning, parties.HasActiveListeners());
                }

                lock (_dockerGate)
                {
                    var cached = _dockerLastCheck;
                    return new ServerUpdateState(
                        true,
                        cached?.Available ?? false,
                        dockerCurrent,
                        cached?.LatestRevision,
                        IsRunning,
                        parties.HasActiveListeners());
                }
            }

            return new ServerUpdateState(
                false, false, null, null, IsRunning, parties.HasActiveListeners());
        }

        var current = await RunGitAsync(source, ["rev-parse", "--short", "HEAD"], cancellationToken);
        if (current.ExitCode != 0)
        {
            return new ServerUpdateState(
                false, false, null, null, IsRunning, parties.HasActiveListeners());
        }

        var currentRevision = FirstLine(current.Output);
        var latest = await RunGitAsync(source, ["rev-parse", "--short", "@{u}"], cancellationToken);
        var latestRevision = latest.ExitCode == 0 ? FirstLine(latest.Output) : null;
        return new ServerUpdateState(
            true,
            latestRevision is not null && currentRevision != latestRevision,
            currentRevision,
            latestRevision,
            IsRunning,
            parties.HasActiveListeners());
    }

    public async Task<ServerUpdateStartResult> StartAsync(CancellationToken cancellationToken = default)
    {
        if (parties.HasActiveListeners())
        {
            return new ServerUpdateStartResult(
                false,
                "A listening party is running. Wait for it to end before updating the server.");
        }

        if (IsRunning)
        {
            return new ServerUpdateStartResult(false, "An update is already running.");
        }

        var status = await CheckAsync(cancellationToken);
        if (!status.Supported)
        {
            return new ServerUpdateStartResult(false, status.Reason);
        }

        if (status.Reason is not null)
        {
            return new ServerUpdateStartResult(false, status.Reason);
        }

        if (!status.Available)
        {
            return new ServerUpdateStartResult(false, "This server is already up to date.");
        }

        if (ResolveSourceDirectory() is null && UsesDockerUpdater())
        {
            return StartDockerUpdate();
        }

        var command = configuration["Update:StartCommand"]
            ?? "sudo -n systemctl --no-block start jesty-update.service";
        var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return new ServerUpdateStartResult(false, "No update command is configured.");
        }

        // Without the unit the start command fails silently on some systems, which
        // made the admin card report a vague error. Say what is actually wrong.
        if (!UpdateUnitExists() && command.Contains("jesty-update.service", StringComparison.Ordinal))
        {
            return new ServerUpdateStartResult(
                false,
                "The updater unit is not installed. Run the installer once on the server: sudo scripts/install.sh");
        }

        var result = await RunAsync(
            parts[0],
            parts[1..],
            environment.ContentRootPath,
            StartTimeout,
            cancellationToken);

        if (result.ExitCode != 0)
        {
            logger.LogError(
                "Starting the server update failed with exit code {ExitCode}: {Error} {Output}",
                result.ExitCode,
                result.Error,
                result.Output);
            // Some tools write the reason to stdout, and a missing unit used to
            // leave stderr empty; keep both so the card always has something.
            var detail = FirstLine(result.Error);
            if (detail.Length == 0)
            {
                detail = FirstLine(result.Output);
            }

            return new ServerUpdateStartResult(
                false,
                detail.Length > 0
                    ? $"Could not start the update. {detail}"
                    : "Could not start the update. Check that the installer registered jesty-update.service.");
        }

        lock (_gate)
        {
            _runningUntil = DateTimeOffset.UtcNow + RunningWindow;
        }

        return new ServerUpdateStartResult(true, null);
    }

    private static bool UpdateUnitExists()
    {
        foreach (var path in UpdateUnitPaths)
        {
            if (File.Exists(path))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _runningUntil is { } until && DateTimeOffset.UtcNow < until;
            }
        }
    }

    private bool UsesDockerUpdater()
    {
        if (ResolveSourceDirectory() is not null)
        {
            return false;
        }

        if (string.Equals(
            configuration["DOTNET_RUNNING_IN_CONTAINER"],
            "true",
            StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(configuration["JESTY_BUILD_VERSION"])
            || !string.IsNullOrWhiteSpace(configuration["JESTY_BUILD_SHA"]);
    }

    private string? BuildVersion() => FirstNonEmpty(
        configuration["JESTY_BUILD_VERSION"],
        configuration["Update:BuildVersion"]);

    private string? BuildSha() => FirstNonEmpty(
        configuration["JESTY_BUILD_SHA"],
        configuration["Update:BuildSha"]);

    private string DockerChannel()
    {
        var configured = FirstNonEmpty(
            configuration["JESTY_BUILD_CHANNEL"],
            configuration["Update:Channel"]);
        return configured is not null
            && (configured.Equals("release", StringComparison.OrdinalIgnoreCase)
                || configured.Equals("latest", StringComparison.OrdinalIgnoreCase))
            ? "release"
            : "main";
    }

    private string? DockerCurrentRevision()
    {
        var version = BuildVersion();
        var sha = BuildSha();
        if (DockerChannel() == "release")
        {
            return IsPlaceholder(version) ? null : version!.Trim();
        }

        var raw = !IsPlaceholder(sha) ? sha : !IsPlaceholder(version) ? version : null;
        return raw is null ? null : ShortSha(raw);
    }

    private async Task<ServerUpdateStatus> CheckDockerAsync(CancellationToken cancellationToken)
    {
        var currentRevision = DockerCurrentRevision();
        if (currentRevision is null)
        {
            return Unsupported(
                "This Docker image was built without release metadata, so it cannot check for updates. Pull the published image (ghcr.io/davidfilimon/jesty-public) or rebuild with JESTY_BUILD_VERSION and JESTY_BUILD_SHA.");
        }

        var channel = DockerChannel();
        var repository = FirstNonEmpty(configuration["Update:GithubRepository"]) ?? "davidfilimon/jesty-public";
        var branch = FirstNonEmpty(configuration["Update:GithubBranch"]) ?? "main";
        var token = FirstNonEmpty(configuration["Update:GithubToken"]);
        try
        {
            var client = httpClientFactory.CreateClient("server-update");
            string latestRaw;
            string latestRevision;
            bool available;
            if (channel == "release")
            {
                using var request = CreateGithubRequest(
                    $"https://api.github.com/repos/{repository}/releases/latest",
                    token);
                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return DockerUnavailable(
                        currentRevision,
                        channel,
                        $"Could not reach GitHub releases ({(int)response.StatusCode}).");
                }

                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                latestRaw = document.RootElement.TryGetProperty("tag_name", out var tag)
                    ? tag.GetString() ?? string.Empty
                    : string.Empty;
                if (latestRaw.Length == 0)
                {
                    return DockerUnavailable(currentRevision, channel, "GitHub returned no release tag.");
                }

                latestRevision = latestRaw.Trim();
                available = !string.Equals(BuildVersion()?.Trim(), latestRevision, StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                using var request = CreateGithubRequest(
                    $"https://api.github.com/repos/{repository}/commits/{Uri.EscapeDataString(branch)}",
                    token);
                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    return DockerUnavailable(
                        currentRevision,
                        channel,
                        $"Could not reach GitHub commits ({(int)response.StatusCode}).");
                }

                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                latestRaw = document.RootElement.TryGetProperty("sha", out var sha)
                    ? sha.GetString() ?? string.Empty
                    : string.Empty;
                if (latestRaw.Length == 0)
                {
                    return DockerUnavailable(currentRevision, channel, "GitHub returned no commit SHA.");
                }

                latestRevision = ShortSha(latestRaw);
                var currentSha = !IsPlaceholder(BuildSha()) ? BuildSha() : BuildVersion();
                available = !ShaMatches(currentSha, latestRaw);
            }

            lock (_dockerGate)
            {
                _dockerLastCheck = (available, latestRevision);
            }

            return new ServerUpdateStatus(
                Supported: true,
                Available: available,
                CurrentRevision: currentRevision,
                LatestRevision: latestRevision,
                Branch: channel == "release" ? "latest" : "main",
                Reason: null,
                CheckedAt: DateTimeOffset.UtcNow,
                UpdateRunning: IsRunning,
                PartyRunning: parties.HasActiveListeners());
        }
        catch (Exception exception) when (exception is HttpRequestException
            or TaskCanceledException
            or JsonException
            or InvalidOperationException)
        {
            return DockerUnavailable(
                currentRevision,
                channel,
                $"Could not reach GitHub. {FirstLine(exception.Message)}".Trim());
        }
    }

    private ServerUpdateStatus DockerUnavailable(string currentRevision, string channel, string reason) => new(
        Supported: true,
        Available: false,
        CurrentRevision: currentRevision,
        LatestRevision: null,
        Branch: channel == "release" ? "latest" : "main",
        Reason: reason,
        CheckedAt: DateTimeOffset.UtcNow,
        UpdateRunning: IsRunning,
        PartyRunning: parties.HasActiveListeners());

    private static HttpRequestMessage CreateGithubRequest(string url, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private ServerUpdateStartResult StartDockerUpdate()
    {
        var url = FirstNonEmpty(configuration["Update:WatchtowerUrl"]) ?? "http://watchtower:8080";
        var token = FirstNonEmpty(configuration["Update:WatchtowerToken"]);
        if (token is null)
        {
            return new ServerUpdateStartResult(
                false,
                "Docker auto-update is not configured. Add the watchtower service and set Update__WatchtowerToken (WATCHTOWER_TOKEN) on the app container.");
        }

        // Watchtower's POST /v1/update stays open while it pulls the image and
        // may stop this very container before answering. Return immediately
        // (like `systemctl --no-block`), keep the running flag on, and let the
        // background request finish or log if Watchtower is unreachable.
        int generation;
        lock (_gate)
        {
            _runningGeneration += 1;
            generation = _runningGeneration;
            _runningUntil = DateTimeOffset.UtcNow + RunningWindow;
        }

        _ = TriggerWatchtowerUpdateAsync(url, token, generation);
        return new ServerUpdateStartResult(true, null);
    }

    private async Task TriggerWatchtowerUpdateAsync(string url, string token, int generation)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var client = httpClientFactory.CreateClient("server-update-trigger");
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{url.TrimEnd('/')}/v1/update");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(timeout.Token);
                logger.LogError(
                    "Watchtower refused the update with status {StatusCode}: {Body}",
                    (int)response.StatusCode,
                    FirstLine(body));
                ClearRunning(generation);
                return;
            }

            // A 200 can mean Watchtower saw the same digest and did nothing (or
            // the image was still building). If this process is still alive a
            // few seconds later, no restart is coming: clear the flag so the
            // card returns to its normal state instead of sitting on Updating…
            // for the full running window. When Watchtower does recreate the
            // container this process is already gone before the delay ends.
            var verifyDelayMs = configuration.GetValue("Update:WatchtowerVerifyDelayMs", 5000);
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, verifyDelayMs)), timeout.Token);
            ClearRunning(generation);
        }
        catch (Exception exception)
        {
            // Watchtower restarts this container mid-request, so a dropped
            // connection after it received the request is expected. Log it and
            // clear the flag when the old process is still alive.
            logger.LogError(exception, "The Watchtower update request failed.");
            ClearRunning(generation);
        }
    }

    private void ClearRunning(int generation)
    {
        lock (_gate)
        {
            if (_runningGeneration != generation) return;
            _runningUntil = null;
        }
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static bool IsPlaceholder(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        return value.Trim().Equals("local", StringComparison.OrdinalIgnoreCase)
            || value.Trim().Equals("unknown", StringComparison.OrdinalIgnoreCase)
            || value.Trim().Equals("dev", StringComparison.OrdinalIgnoreCase);
    }

    private static string ShortSha(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length > 7 ? trimmed[..7] : trimmed;
    }

    private static bool ShaMatches(string? current, string latest)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            return false;
        }

        var left = current.Trim();
        var right = latest.Trim();
        if (left.Length < 7 || right.Length < 7)
        {
            return left.Equals(right, StringComparison.OrdinalIgnoreCase);
        }

        return left.StartsWith(right, StringComparison.OrdinalIgnoreCase)
            || right.StartsWith(left, StringComparison.OrdinalIgnoreCase);
    }

    private ServerUpdateStatus Unsupported(string reason) => new(
        Supported: false,
        Available: false,
        CurrentRevision: null,
        LatestRevision: null,
        Branch: null,
        Reason: reason,
        CheckedAt: DateTimeOffset.UtcNow,
        UpdateRunning: false,
        PartyRunning: parties.HasActiveListeners());

    private string? ResolveSourceDirectory()
    {
        var configured = configuration["Update:SourceDir"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        // install.sh writes the checkout path next to the published app.
        var marker = Path.Combine(environment.ContentRootPath, "..", "source-dir");
        if (!File.Exists(marker))
        {
            return null;
        }

        try
        {
            var path = File.ReadAllText(marker).Trim();
            return path.Length == 0 ? null : Path.GetFullPath(path);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private async Task<ProcessResult> RunGitAsync(
        string workingDirectory,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        // Prefer running git as the service account. The installer trusts the
        // checkout in the account's safe.directory config, so a normal install
        // reads it without sudo; this also keeps the card working when a stale or
        // missing sudo rule would otherwise fail with "a password is required".
        var direct = await RunGitAsync(null, workingDirectory, arguments, cancellationToken);
        if (direct.ExitCode == 0)
        {
            return direct;
        }

        // The checkout is often writable only by its owner (the fetch), so keep
        // the installer's helper as the fallback.
        var configured = configuration["Update:GitCommand"];
        if (string.IsNullOrWhiteSpace(configured))
        {
            return direct;
        }

        return await RunGitAsync(configured, workingDirectory, arguments, cancellationToken);
    }

    private Task<ProcessResult> RunGitAsync(
        string? configuredCommand,
        string workingDirectory,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        // The service runs as its own user; the checkout usually belongs to the
        // person who installed it, so the installer points the fallback at
        // `sudo -n -u` / the root-owned helper.
        var command = string.IsNullOrWhiteSpace(configuredCommand)
            ? ["git"]
            : configuredCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (command.Length == 0)
        {
            command = ["git"];
        }

        // The checkout often belongs to a different user than the one running git
        // (the installer's owner vs the service account). Trust this checkout for
        // the command instead of failing with git's "dubious ownership" check.
        var repositoryRoot = FindRepositoryRoot(workingDirectory);
        var gitArguments = new List<string>(command[1..])
        {
            "-c", $"safe.directory={repositoryRoot}",
            "-c", $"safe.directory={workingDirectory}",
            "-C", workingDirectory,
        };
        gitArguments.AddRange(arguments);

        return RunAsync(
            command[0],
            [.. gitArguments],
            // `-C` already points git at the checkout, so the process only needs to
            // start somewhere the service user can enter. The checkout often lives in
            // the installer's home, which the unprivileged service cannot traverse, and
            // starting a process there failed with "Permission denied".
            environment.ContentRootPath,
            GitTimeout,
            cancellationToken,
            // A private or missing remote must fail fast instead of waiting for a
            // credential prompt the service has no terminal for.
            new Dictionary<string, string> { ["GIT_TERMINAL_PROMPT"] = "0" });
    }

    /// <summary>Walks up from the checkout to the directory that holds <c>.git</c>.</summary>
    private static string FindRepositoryRoot(string start)
    {
        var directory = new DirectoryInfo(Path.GetFullPath(start));
        while (directory is not null)
        {
            var dotGit = Path.Combine(directory.FullName, ".git");
            if (Directory.Exists(dotGit) || File.Exists(dotGit))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Path.GetFullPath(start);
    }

    private static async Task<ProcessResult> RunAsync(
        string fileName,
        string[] arguments,
        string workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        if (extraEnvironment is not null)
        {
            foreach (var (name, value) in extraEnvironment)
            {
                startInfo.Environment[name] = value;
            }
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return new ProcessResult(-1, string.Empty, exception.Message);
        }

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        var outputTask = process.StandardOutput.ReadToEndAsync(timeoutSource.Token);
        var errorTask = process.StandardError.ReadToEndAsync(timeoutSource.Token);

        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // The process already exited.
            }

            return new ProcessResult(-1, string.Empty, $"{fileName} timed out.");
        }

        return new ProcessResult(process.ExitCode, await outputTask, await errorTask);
    }

    private static string FirstLine(string value)
    {
        var line = value.Trim();
        var index = line.IndexOfAny(['\r', '\n']);
        if (index >= 0)
        {
            line = line[..index].Trim();
        }

        return line.Length > 200 ? line[..200] : line;
    }

    private sealed record ProcessResult(int ExitCode, string Output, string Error);
}
