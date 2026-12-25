using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Claims;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Infrastructure.Logging;
using Jesty.Music.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Api;

public sealed record NetworkSetupRequest(
    string? Mode,
    int? Port,
    string? PublicHostname,
    string? TunnelProvider,
    string? TunnelToken,
    string? TailscaleAuthKey,
    string? TailscaleHostname,
    string? TailscaleMode);

public sealed record ConsoleCommandRequest(string? Command);

public sealed record UpdateLibraryLocationRequest(string? Path);

public sealed record NetworkAddressInfo(string Interface, string Address, string Kind);

/// <summary>
/// Endpoints for the self-hosted admin panel: first-run setup, network/tunnel
/// configuration, live statistics and a small maintenance console.
/// </summary>
public static class AdminEndpoints
{
    private static readonly DateTimeOffset StartedAt = ProcessStart();

    public static void MapAdminEndpoints(this WebApplication app)
    {
        var authenticationEnabled = app.Configuration.GetValue("Authentication:Enabled", true);

        app.MapGet("/api/setup/state", async (
            ClaimsPrincipal user,
            MusicDbContext database,
            SetupService setup,
            TunnelService tunnel,
            IServer server,
            IConfiguration configuration,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var needsSetup = !await database.Users.AnyAsync(cancellationToken);
            var isAdmin = !authenticationEnabled || IsAdmin(user);
            var firstRunAllowed = !needsSetup || BootstrapAccess.Allows(
                hasUsers: false,
                configuration.GetValue(BootstrapAccess.AllowRemoteKey, false),
                context.Connection.RemoteIpAddress);
            if ((!needsSetup && !isAdmin) || (needsSetup && !firstRunAllowed))
            {
                return Results.Ok(new
                {
                    needsSetup,
                    authenticationEnabled
                });
            }

            var snapshot = setup.Snapshot();
            var document = setup.Read();
            var addresses = DetectAddresses();
            var desiredHost = document.Mode == NetworkModes.Tunnel ? "127.0.0.1" : "0.0.0.0";
            var currentUrls = server.Features
                .Get<IServerAddressesFeature>()?.Addresses
                .ToArray() ?? [];
            var urlsOverridden = !string.IsNullOrWhiteSpace(
                configuration[WebHostDefaults.ServerUrlsKey]);

            return Results.Ok(new
            {
                needsSetup,
                authenticationEnabled = configuration.GetValue("Authentication:Enabled", true),
                registrationOpen = configuration.GetValue("Registration:Enabled", true),
                currentUrls,
                desiredUrl = $"http://{desiredHost}:{document.Port}",
                urlsOverridden,
                restartRequired = !urlsOverridden
                    && snapshot.UpdatedAt is { } updated
                    && updated > StartedAt,
                addresses,
                hasPublicAddress = addresses.Any(address => address.Kind == "public"),
                network = snapshot,
                tunnel = tunnel.GetStatus(),
                tailscale = await tunnel.GetTailscaleInfoAsync(cancellationToken),
                platform = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                serverVersion = typeof(AdminEndpoints).Assembly.GetName().Version?.ToString()
            });
        }).AllowAnonymous();

        app.MapGet("/api/setup/library", async (
            ClaimsPrincipal user,
            MusicDbContext database,
            IConfiguration configuration,
            IHostEnvironment environment,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var hasUsers = await database.Users.AnyAsync(cancellationToken);
            if (hasUsers && authenticationEnabled && !IsAdmin(user))
            {
                return Results.Json(
                    new { error = "Only an administrator can read the library folder." },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            if (!hasUsers
                && !BootstrapAccess.Allows(
                    hasUsers: false,
                    configuration.GetValue(BootstrapAccess.AllowRemoteKey, false),
                    context.Connection.RemoteIpAddress))
            {
                return Results.Json(
                    new
                    {
                        error = "Open first-run setup from the server itself or through an SSH tunnel to see the library folder."
                    },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return Results.Ok(new
            {
                path = LibraryLocation.CurrentRoot(configuration, environment),
                defaultPath = LibraryLocation.DefaultRoot(environment),
                configurable = true
            });
        }).AllowAnonymous();

        app.MapPut("/api/setup/library", async (
            UpdateLibraryLocationRequest request,
            ClaimsPrincipal user,
            MusicDbContext database,
            IConfiguration configuration,
            IHostEnvironment environment,
            ILoggerFactory loggers,
            CancellationToken cancellationToken) =>
        {
            if (!await CanManageSetupAsync(user, database, authenticationEnabled, cancellationToken))
            {
                return Results.Json(
                    new { error = "Only an administrator can change the library folder." },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            var result = LibraryLocation.TrySave(
                request.Path,
                configuration,
                environment,
                loggers.CreateLogger("Jesty.Setup"));
            if (!result.Ok)
            {
                return result.FailedOnServer
                    ? Results.Json(
                        new { error = result.Error },
                        statusCode: StatusCodes.Status500InternalServerError)
                    : Results.BadRequest(new { error = result.Error });
            }

            return Results.Ok(new
            {
                path = LibraryLocation.CurrentRoot(configuration, environment),
                defaultPath = LibraryLocation.DefaultRoot(environment),
                configurable = true
            });
        }).AllowAnonymous();

        app.MapPut("/api/setup/network", async (
            NetworkSetupRequest? request,
            ClaimsPrincipal user,
            MusicDbContext database,
            SetupService setup,
            IConfiguration configuration,
            CancellationToken cancellationToken) =>
        {
            if (!await CanManageSetupAsync(user, database, authenticationEnabled, cancellationToken))
            {
                return Results.Json(
                    new { error = "Only an administrator can change the server setup." },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            var mode = (request?.Mode ?? string.Empty).Trim().ToLowerInvariant();
            if (!NetworkModes.IsValid(mode))
            {
                return Results.BadRequest(new
                {
                    error = "Choose one of: lan, public, tunnel."
                });
            }

            var port = request?.Port ?? 5080;
            if (port is < 1 or > 65535)
            {
                return Results.BadRequest(new { error = "The port must be between 1 and 65535." });
            }

            var document = setup.Read();
            document.Mode = mode;
            document.Port = port;
            document.PublicHostname = string.IsNullOrWhiteSpace(request?.PublicHostname)
                ? null
                : request!.PublicHostname!.Trim();
            var provider = string.IsNullOrWhiteSpace(request?.TunnelProvider)
                ? TunnelProviders.Cloudflare
                : request!.TunnelProvider!.Trim().ToLowerInvariant();
            if (!TunnelProviders.IsValid(provider))
            {
                return Results.BadRequest(new
                {
                    error = "Choose tunnelProvider cloudflare or tailscale."
                });
            }

            var tailscaleMode = string.IsNullOrWhiteSpace(request?.TailscaleMode)
                ? TailscaleModes.Funnel
                : request!.TailscaleMode!.Trim().ToLowerInvariant();
            if (!TailscaleModes.IsValid(tailscaleMode))
            {
                return Results.BadRequest(new
                {
                    error = "Choose tailscaleMode funnel or serve."
                });
            }

            document.TunnelProvider = provider;
            document.TailscaleMode = tailscaleMode;
            document.TailscaleHostname = string.IsNullOrWhiteSpace(request?.TailscaleHostname)
                ? null
                : request!.TailscaleHostname!.Trim();
            if (request?.TunnelToken is not null)
            {
                document.TunnelToken = string.IsNullOrWhiteSpace(request.TunnelToken)
                    ? null
                    : request.TunnelToken.Trim();
            }

            if (request?.TailscaleAuthKey is not null)
            {
                document.TailscaleAuthKey = string.IsNullOrWhiteSpace(request.TailscaleAuthKey)
                    ? null
                    : request.TailscaleAuthKey.Trim();
            }

            setup.Save(document);

            var urlsOverridden = !string.IsNullOrWhiteSpace(
                configuration[WebHostDefaults.ServerUrlsKey]);
            return Results.Ok(new
            {
                saved = true,
                restartRequired = !urlsOverridden && document.UpdatedAt > StartedAt,
                network = setup.Snapshot()
            });
        }).AllowAnonymous();

        app.MapPost("/api/setup/tunnel/start", async (
            ClaimsPrincipal user,
            MusicDbContext database,
            TunnelService tunnel,
            CancellationToken cancellationToken) =>
        {
            if (!await CanManageSetupAsync(user, database, authenticationEnabled, cancellationToken))
            {
                return Results.Json(
                    new { error = "Only an administrator can change the server setup." },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            try
            {
                return Results.Ok(await tunnel.StartAsync(cancellationToken));
            }
            catch (InvalidOperationException exception)
            {
                return Results.BadRequest(new { error = exception.Message });
            }
        }).AllowAnonymous();

        app.MapPost("/api/setup/tunnel/stop", async (
            ClaimsPrincipal user,
            MusicDbContext database,
            TunnelService tunnel,
            CancellationToken cancellationToken) =>
        {
            if (!await CanManageSetupAsync(user, database, authenticationEnabled, cancellationToken))
            {
                return Results.Json(
                    new { error = "Only an administrator can change the server setup." },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return Results.Ok(await tunnel.StopAsync(cancellationToken));
        }).AllowAnonymous();

        app.MapPost("/api/setup/restart", async (
            ClaimsPrincipal user,
            MusicDbContext database,
            IConfiguration configuration,
            IHostApplicationLifetime lifetime,
            CancellationToken cancellationToken) =>
        {
            if (!await CanManageSetupAsync(user, database, authenticationEnabled, cancellationToken))
            {
                return Results.Json(
                    new { error = "Only an administrator can change the server setup." },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            if (!configuration.GetValue("Setup:AllowRestart", true))
            {
                return Results.BadRequest(new
                {
                    error = "Restarting from the admin panel is disabled (Setup:AllowRestart is false)."
                });
            }

            _ = Task.Run(async () =>
            {
                await Task.Delay(400);
                lifetime.StopApplication();
            }, CancellationToken.None);

            return Results.Ok(new
            {
                message = "Restarting the server. This page will reconnect when it is back."
            });
        }).AllowAnonymous();

        var statsEndpoint = app.MapGet("/api/server/stats", async (
            MusicDbContext database,
            SystemMetricsService metrics,
            GpuMetricsService gpuMetrics,
            TelemetryCounters counters,
            PresenceTracker presence,
            TunnelService tunnel,
            IConfiguration configuration,
            IHostEnvironment environment,
            CancellationToken cancellationToken) =>
        {
            var samples = metrics.Snapshot();
            var latest = samples.LastOrDefault();
            var gpu = gpuMetrics.Snapshot();
            var tunnelStatus = tunnel.GetStatus();
            var musicRoot = Path.GetFullPath(
                configuration["Music:Root"] ?? "music",
                environment.ContentRootPath);

            var disks = new[] { SystemMetricsService.ReadDisk("/"), SystemMetricsService.ReadDisk(musicRoot) }
                .Where(disk => disk is not null)
                .Select(disk => disk!)
                .GroupBy(disk => disk.Path)
                .Select(group => group.First())
                .ToArray();

            return Results.Ok(new
            {
                now = DateTimeOffset.UtcNow,
                uptimeSeconds = (long)(DateTimeOffset.UtcNow - StartedAt).TotalSeconds,
                process = new
                {
                    cpuPercent = latest?.CpuPercent ?? 0,
                    workingSetMb = latest?.WorkingSetMb ?? 0,
                    threads = latest?.Threads ?? 0,
                    gcMb = Math.Round(GC.GetTotalMemory(false) / 1024d / 1024d, 1),
                    processorCount = Environment.ProcessorCount
                },
                system = new
                {
                    memory = SystemMetricsService.ReadSystemMemory(),
                    load = SystemMetricsService.ReadLoadAverage()
                },
                gpu = new
                {
                    available = gpu.Available,
                    name = gpu.Name,
                    usagePercent = gpu.UsagePercent,
                    memoryUsedMb = gpu.MemoryUsedMb,
                    memoryTotalMb = gpu.MemoryTotalMb
                },
                disks,
                library = new
                {
                    songs = await database.Songs.CountAsync(cancellationToken),
                    users = await database.Users.CountAsync(cancellationToken),
                    playlists = await database.Playlists.CountAsync(cancellationToken),
                    plays = await database.PlayEvents.CountAsync(cancellationToken),
                    online = presence.Snapshot().Count
                },
                requests = counters.Snapshot(),
                series = new
                {
                    cpu = samples.Select(sample => new { t = sample.Timestamp, v = sample.CpuPercent }),
                    memoryMb = samples.Select(sample => new { t = sample.Timestamp, v = sample.WorkingSetMb }),
                    gpu = gpu.Samples.Select(sample => new { t = sample.Timestamp, v = sample.UsagePercent }),
                    vramMb = gpu.Samples.Select(sample => new { t = sample.Timestamp, v = sample.MemoryUsedMb })
                },
                tunnel = tunnelStatus.State,
                tunnelHost = tunnelStatus.PublicHostname,
                tunnelProvider = tunnelStatus.Provider
            });
        });
        RequireAdmin(statsEndpoint, authenticationEnabled);

        var logsEndpoint = app.MapGet("/api/server/logs/live", (
            InMemoryLogStore logs,
            int? limit) =>
        {
            return Results.Ok(logs.Snapshot(Math.Clamp(limit ?? 200, 1, 500)));
        });
        RequireAdmin(logsEndpoint, authenticationEnabled);

        var consoleEndpoint = app.MapPost("/api/server/console", async (
            ConsoleCommandRequest? request,
            MusicDbContext database,
            LocalMusicScanner scanner,
            TunnelService tunnel,
            SetupService setup,
            InMemoryLogStore logs,
            CancellationToken cancellationToken) =>
        {
            var raw = (request?.Command ?? string.Empty).Trim();
            if (raw.Length == 0)
            {
                return Results.BadRequest(new { error = "Type a command. Try: help" });
            }

            var parts = raw.Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var command = parts[0].ToLowerInvariant();
            var lines = new List<string>();

            switch (command)
            {
                case "help":
                    lines.AddRange(
                    [
                        "Available commands:",
                        "  status                 quick overview",
                        "  scan                   rescan the music folder",
                        "  tunnel status          show the tunnel state",
                        "  tunnel start|stop      control the configured tunnel",
                        "  logs [count]           last log lines (default 20)",
                        "  setup                  show the saved network setup",
                        "  help                   this list"
                    ]);
                    break;

                case "status":
                    var songs = await database.Songs.CountAsync(cancellationToken);
                    var users = await database.Users.CountAsync(cancellationToken);
                    lines.Add($"songs={songs} users={users}");
                    var overview = tunnel.GetStatus();
                    lines.Add($"tunnel={overview.State} provider={overview.Provider}");
                    lines.Add($"uptime={(long)(DateTimeOffset.UtcNow - StartedAt).TotalSeconds}s");
                    break;

                case "scan":
                    await LibrarySync.Gate.WaitAsync(cancellationToken);
                    try
                    {
                        var result = await scanner.ScanAsync(cancellationToken);
                        lines.Add(
                            $"discovered={result.DiscoveredCount} added={result.AddedCount} " +
                            $"updated={result.UpdatedCount} removed={result.RemovedCount}");
                    }
                    finally
                    {
                        LibrarySync.Gate.Release();
                    }

                    break;

                case "tunnel":
                    if (parts.Length < 2)
                    {
                        lines.Add($"state={tunnel.GetStatus().State}");
                        lines.Add("usage: tunnel start|stop|status");
                        break;
                    }

                    switch (parts[1].ToLowerInvariant())
                    {
                        case "start":
                            try
                            {
                                var started = await tunnel.StartAsync(cancellationToken);
                                lines.Add($"tunnel={started.State}");
                            }
                            catch (InvalidOperationException exception)
                            {
                                lines.Add($"error={exception.Message}");
                            }

                            break;
                        case "stop":
                            try
                            {
                                var stopped = await tunnel.StopAsync(cancellationToken);
                                lines.Add($"tunnel={stopped.State}");
                            }
                            catch (InvalidOperationException exception)
                            {
                                lines.Add($"error={exception.Message}");
                            }

                            break;
                        case "status":
                            var status = tunnel.GetStatus();
                            lines.Add($"state={status.State}");
                            lines.Add($"provider={status.Provider}");
                            if (status.PublicHostname is { Length: > 0 } host)
                            {
                                lines.Add($"host={host}");
                            }
                            if (status.LastError is { Length: > 0 } error)
                            {
                                lines.Add($"error={error}");
                            }
                            lines.AddRange(status.RecentOutput.TakeLast(10).Select(line => $"  {line}"));
                            break;
                        default:
                            lines.Add("usage: tunnel start|stop|status");
                            break;
                    }

                    break;

                case "logs":
                    var count = parts.Length > 1 && int.TryParse(parts[1], out var parsed)
                        ? Math.Clamp(parsed, 1, 200)
                        : 20;
                    lines.AddRange(logs.Snapshot(count)
                        .Select(entry =>
                            $"{entry.TimestampUtc:HH:mm:ss} {entry.Level,-11} {entry.Category}: {entry.Message}"));
                    break;

                case "setup":
                    lines.Add($"mode={setup.Snapshot().Mode}");
                    lines.Add($"file={setup.FilePath}");
                    break;

                default:
                    lines.Add($"Unknown command '{command}'. Type 'help'.");
                    break;
            }

            return Results.Ok(new { command = raw, output = lines });
        });
        RequireAdmin(consoleEndpoint, authenticationEnabled);

        var updateStatusEndpoint = app.MapGet("/api/server/update", async (
            ServerUpdateService updates,
            CancellationToken cancellationToken) =>
        {
            return Results.Ok(await updates.CheckAsync(cancellationToken));
        });
        RequireAdmin(updateStatusEndpoint, authenticationEnabled);

        var updateStateEndpoint = app.MapGet("/api/server/update/state", async (
            ServerUpdateService updates,
            CancellationToken cancellationToken) =>
        {
            return Results.Ok(await updates.CheckStateAsync(cancellationToken));
        });
        RequireAdmin(updateStateEndpoint, authenticationEnabled);

        var updateEndpoint = app.MapPost("/api/server/update", async (
            ServerUpdateService updates,
            CancellationToken cancellationToken) =>
        {
            var result = await updates.StartAsync(cancellationToken);
            return result.Started
                ? Results.Accepted("/api/server/update", new
                {
                    message = "Updating the server. It restarts on its own when the new build is ready."
                })
                : Results.Conflict(new { error = result.Error });
        });
        RequireAdmin(updateEndpoint, authenticationEnabled);
    }

    private static void RequireAdmin(
        RouteHandlerBuilder endpoint,
        bool authenticationEnabled)
    {
        if (authenticationEnabled)
        {
            endpoint.RequireAuthorization("Admin");
        }
        else
        {
            endpoint.AllowAnonymous();
        }
    }

    private static DateTimeOffset ProcessStart()
    {
        try
        {
            return new DateTimeOffset(Process.GetCurrentProcess().StartTime.ToUniversalTime());
        }
        catch
        {
            return DateTimeOffset.UtcNow;
        }
    }

    private static bool IsAdmin(ClaimsPrincipal user) =>
        user.HasClaim("role", UserRoles.Admin)
        || user.HasClaim(ClaimTypes.Role, UserRoles.Admin);

    private static async Task<bool> CanManageSetupAsync(
        ClaimsPrincipal user,
        MusicDbContext database,
        bool authenticationEnabled,
        CancellationToken cancellationToken)
    {
        if (!authenticationEnabled || IsAdmin(user))
        {
            return true;
        }

        // Before the first account exists the panel is the only way to create
        // one, so setup changes must be possible without a token.
        return !await database.Users.AnyAsync(cancellationToken);
    }

    private static NetworkAddressInfo[] DetectAddresses()
    {
        var addresses = new List<NetworkAddressInfo>();
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus != OperationalStatus.Up
                || network.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            foreach (var unicast in network.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }

                var address = unicast.Address.ToString();
                addresses.Add(new NetworkAddressInfo(
                    network.Name,
                    address,
                    IsPrivate(address) ? "private" : "public"));
            }
        }

        return addresses.ToArray();
    }

    private static bool IsPrivate(string address)
    {
        if (!IPAddress.TryParse(address, out var parsed))
        {
            return true;
        }

        if (parsed.IsIPv4MappedToIPv6)
        {
            parsed = parsed.MapToIPv4();
        }

        if (parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            var ipv6 = parsed.GetAddressBytes();
            return parsed.IsIPv6LinkLocal
                || parsed.IsIPv6SiteLocal
                || parsed.IsIPv6Multicast
                || (ipv6[0] & 0xFE) == 0xFC
                || IPAddress.IsLoopback(parsed);
        }

        var bytes = parsed.GetAddressBytes();
        return bytes[0] == 10
            || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 169 && bytes[1] == 254)
            || IPAddress.IsLoopback(parsed);
    }
}
