using System.Diagnostics;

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
    bool UpdateRunning);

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

    public async Task<ServerUpdateStatus> CheckAsync(CancellationToken cancellationToken = default)
    {
        var source = ResolveSourceDirectory();
        if (source is null)
        {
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
            return new ServerUpdateState(false, false, null, null, IsRunning);
        }

        var current = await RunGitAsync(source, ["rev-parse", "--short", "HEAD"], cancellationToken);
        if (current.ExitCode != 0)
        {
            return new ServerUpdateState(false, false, null, null, IsRunning);
        }

        var currentRevision = FirstLine(current.Output);
        var latest = await RunGitAsync(source, ["rev-parse", "--short", "@{u}"], cancellationToken);
        var latestRevision = latest.ExitCode == 0 ? FirstLine(latest.Output) : null;
        return new ServerUpdateState(
            true,
            latestRevision is not null && currentRevision != latestRevision,
            currentRevision,
            latestRevision,
            IsRunning);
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

        if (!status.Available)
        {
            return new ServerUpdateStartResult(false, "This server is already up to date.");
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
