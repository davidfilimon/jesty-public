using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Api;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Infrastructure.Logging;
using Jesty.Music.Api.Services;
using System.IO.Compression;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// The administrator can move the library folder from the app. The choice lives
// in its own file so appsettings.json is never rewritten, and it is layered on
// top of the other sources so every service sees it.
builder.Configuration.AddJsonFile(
    LibraryLocation.ResolveSettingsPath(builder.Configuration),
    optional: true,
    reloadOnChange: false);

// The setup panel stores the chosen network mode in a small JSON file. Apply it
// at launch unless the operator passed an explicit URL (--urls or
// ASPNETCORE_URLS), which always wins.
var setupFilePath = SetupService.ResolveFilePath(builder.Configuration);
var storedSetup = SetupService.TryLoad(setupFilePath);
var explicitUrls = builder.Configuration[WebHostDefaults.ServerUrlsKey]
    ?? Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
if (string.IsNullOrWhiteSpace(explicitUrls) && storedSetup is not null)
{
    var bindHost = storedSetup.Mode == NetworkModes.Tunnel ? "127.0.0.1" : "0.0.0.0";
    builder.WebHost.UseUrls($"http://{bindHost}:{storedSetup.Port}");
}

var authenticationEnabled = builder.Configuration.GetValue("Authentication:Enabled", true);
// When accounts are disabled the server runs as one local admin so handlers that
// read the caller's id keep working; playback tickets still authenticate via JWT.
var localAdminId = Guid.Parse("00000000-0000-0000-0000-000000000001");
var localAdminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
    new[]
    {
        new Claim(ClaimTypes.NameIdentifier, localAdminId.ToString()),
        new Claim(ClaimTypes.Name, "local"),
        new Claim("role", UserRoles.Admin),
        new Claim(ClaimTypes.Role, UserRoles.Admin)
    },
    authenticationType: "LocalAdmin"));
var signingKey = builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey))
{
    if (authenticationEnabled)
    {
        throw new InvalidOperationException(
            "Set Jwt__SigningKey to at least 32 random bytes when authentication is enabled.");
    }

    signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
    builder.Configuration["Jwt:SigningKey"] = signingKey;
}

if (Encoding.UTF8.GetByteCount(signingKey) < 32)
{
    throw new InvalidOperationException("Jwt__SigningKey must be at least 32 bytes long.");
}

// One multipart upload can carry several songs. Upload endpoints set their own
// RequestSizeLimit (250 MB for imports, 3 MB for images), so the global limit
// stays small; a large JSON body on any other route is a mistake or abuse.
builder.WebHost.ConfigureKestrel(options =>
    options.Limits.MaxRequestBodySize = 4_000_000);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException(
        "Set ConnectionStrings__Default to the local PostgreSQL connection string.");

// Operator escape hatch for a forgotten password. It runs before the web host
// starts and exits, so it also works while the service is stopped.
if (PasswordResetCommand.IsRequested(args))
{
    Environment.ExitCode = await PasswordResetCommand.RunAsync(args, connectionString, Console.Out);
    return;
}

builder.Services.AddDbContext<MusicDbContext>(options =>
    options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<PresenceTracker>();
builder.Services.AddSingleton<PartyService>();
builder.Services.AddScoped<LocalMusicScanner>();
builder.Services.AddScoped<LocalMusicImporter>();
builder.Services.AddScoped<LocalMusicDeleter>();
builder.Services.AddSingleton<ISyncDiskSpace, SystemSyncDiskSpace>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<UserLibraryService>();
builder.Services.AddScoped(serviceProvider => new LibraryQueryService(
    serviceProvider.GetRequiredService<MusicDbContext>(),
    LibraryLocation.CurrentRoot(
        serviceProvider.GetRequiredService<IConfiguration>(),
        serviceProvider.GetRequiredService<IHostEnvironment>())));
builder.Services.AddSingleton<LibrarySearchIndex>();
builder.Services.AddScoped<LibrarySearchService>();
builder.Services.AddScoped<UserProfileService>();
builder.Services.AddScoped<MessagingService>();
builder.Services.AddScoped<SongEditor>();
builder.Services.AddScoped<RecommendationService>();
builder.Services.AddScoped<TasteProfileService>();
builder.Services.AddScoped<SmartPlaylistService>();
builder.Services.AddScoped<RecapService>();
builder.Services.AddSingleton<ScrobbleQueue>();
builder.Services.AddHttpClient(ListenBrainzScrobbler.ClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHostedService<ListenBrainzScrobbler>();
builder.Services.AddScoped<ReleaseNotificationService>();
builder.Services.AddSingleton<IPushSender, ApnsPushSender>();
builder.Services.AddHostedService<ReleaseRefreshService>();
builder.Services.AddHostedService<SharedPlaylistCleanupService>();
builder.Services.AddHostedService<LocalLibraryWatcher>();
builder.Services.AddSingleton<AudioAnalysisService>();
builder.Services.AddSingleton<ArtistOriginLookupService>();
builder.Services.AddHostedService<OriginBackfillService>();
builder.Services.AddSingleton<GenreLookupService>();
builder.Services.AddSingleton<ArtistService>();
builder.Services.AddSingleton<SongFileOrganizer>();
builder.Services.AddSingleton<ServerSyncService>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<SetupService>();
builder.Services.AddSingleton<TelemetryCounters>();
builder.Services.AddSingleton<InMemoryLogStore>();
builder.Services.AddSingleton<ILoggerProvider, InMemoryLoggerProvider>();
builder.Services.AddSingleton<SystemMetricsService>();
builder.Services.AddSingleton<GpuMetricsService>();
builder.Services.AddSingleton<ServerUpdateService>();
builder.Services.AddHostedService(services => services.GetRequiredService<SystemMetricsService>());
builder.Services.AddHostedService(services => services.GetRequiredService<GpuMetricsService>());
builder.Services.AddSingleton<TunnelService>();
builder.Services.AddHostedService(services => services.GetRequiredService<TunnelService>());
builder.Services.Configure<MongoLogOptions>(builder.Configuration.GetSection("Mongo"));
builder.Services.AddSingleton<MongoLogStore>();
builder.Services.AddHostedService(services => services.GetRequiredService<MongoLogStore>());
builder.Services.AddSingleton<ILoggerProvider, MongoLoggerProvider>();
builder.Services.AddHttpClient<LyricsService>(client =>
{
    client.BaseAddress = new Uri("https://lrclib.net");
    client.Timeout = TimeSpan.FromSeconds(8);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
});
builder.Services.AddHttpClient("deezer", client =>
{
    client.BaseAddress = new Uri("https://api.deezer.com");
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    ConnectCallback = OutboundUrlPolicy.ConnectPublicAsync
});

builder.Services.AddHttpClient("wikidata", client =>
{
    client.BaseAddress = new Uri("https://www.wikidata.org");
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
});

// Peers are arbitrary URLs, so the address is supplied per request.
builder.Services.AddHttpClient(nameof(ServerSyncService), client =>
{
    client.Timeout = TimeSpan.FromMinutes(10);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    // A peer URL is admin-supplied, but a redirect must never carry the sync key
    // to another host or reach an internal address.
    AllowAutoRedirect = false,
    ConnectCallback = OutboundUrlPolicy.ConnectPublicAsync
});
builder.Services.AddHttpClient("apns", client =>
{
    // APNs only speaks HTTP/2; the HTTP client should not fall back to 1.1.
    client.DefaultRequestVersion = System.Net.HttpVersion.Version20;
    client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddHttpClient("server-update", client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
});
// Watchtower holds its update request open while pulling the image and can
// restart this container before answering, so the background call gets room.
builder.Services.AddHttpClient("server-update-trigger", client =>
{
    client.Timeout = TimeSpan.FromMinutes(5);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
});
builder.Services.AddHttpClient<RadioService>(client =>
{
    // The all.* host is the directory's DNS round-robin over its mirrors.
    client.BaseAddress = new Uri("https://all.api.radio-browser.info");
    client.Timeout = TimeSpan.FromSeconds(12);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
});
builder.Services.AddHttpClient(RadioDjService.TtsHttpClientName, client =>
{
    // RadioDjService enforces RadioDj:TimeoutSeconds per request via CancellationTokenSource;
    // keep HttpClient.Timeout infinite so values above 45s (e.g. CPU synthesis or GPU wake) work.
    client.Timeout = Timeout.InfiniteTimeSpan;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
});
builder.Services.AddHttpClient(RadioDjService.LlmHttpClientName, client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Jesty/1.0 (+https://github.com/davidfilimon/jesty-public)");
});
builder.Services.AddSingleton<RadioDjService>();
builder.Services.AddScoped<RadioDjUserVoiceService>();
// Proxies are resolved from configuration and the current setup mode on every
// request, so enabling a tunnel from the admin panel takes effect immediately
// instead of waiting for a restart. Only listed proxies are trusted, otherwise
// clients could fake their IP.
var configuredForwardedProxies = builder.Configuration
    .GetSection("ForwardedHeaders:KnownProxies")
    .Get<string[]>() ?? [];
builder.Services.AddSingleton<PlaybackTokenService>();
builder.Services.AddSingleton<CoverUrlService>();
builder.Services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy
            // The desktop client is served from a loopback origin with a random
            // local port, and Tauri uses its own scheme on macOS/Linux/Windows.
            .SetIsOriginAllowed(origin => CorsOriginPolicy.IsAllowedOrigin(origin, allowedOrigins))
            .AllowAnyHeader()
            .AllowAnyMethod()));
// Large library responses (thousands of songs) are mostly repeated JSON keys;
// Brotli/Gzip cuts them by roughly an order of magnitude on remote connections.
// Audio and image ranges are excluded by the MIME type allowlist.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
    [
        "application/json",
        "application/problem+json"
    ]);
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
    options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options =>
    options.Level = CompressionLevel.Fastest);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Always answer with a readable reason; a bare 429 tells the user nothing.
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        // Tell the client how long to wait so it backs off instead of retrying.
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
        }

        await context.HttpContext.Response.WriteAsJsonAsync(
            new { error = "Too many attempts. Wait a minute and try again." },
            cancellationToken);
    };
    // Only password guessing needs a tight limit, and it is per client address.
    options.AddPolicy("auth", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Refreshing is not guessable work: the token is 256 random bits, and every
    // client that is already signed in refreshes in the background (phones and
    // open tabs refresh on the same timer). Sharing the
    // password limit with it locked people out of the app they were using.
    options.AddPolicy("token", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Uploads are the only request that writes hundreds of megabytes to disk, so
    // throttle them per client to stop a signed-in account filling the drive.
    options.AddPolicy("upload", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 6,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Messages are authenticated but cheap to spam, and each one can send a push.
    options.AddPolicy("messages", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Avatars and covers are small, but they write bytes into PostgreSQL.
    options.AddPolicy("media", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Party codes are short, so joining and requesting songs gets its own ceiling.
    options.AddPolicy("party", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Peer sync transfers can legitimately make many file requests in a burst, but
    // still get a ceiling so a leaked key cannot hammer the server without bound.
    options.AddPolicy("sync", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 1200,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    // Device registration is cheap and writes a row; throttle token churn.
    options.AddPolicy("push", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "jesty-server",
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "jesty-local-clients",
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var segments = context.Request.Path.Value?
                    .Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (segments is { Length: 4 }
                    && segments[0] == "api"
                    && segments[1] == "songs"
                    && Guid.TryParse(segments[2], out var songId)
                    && segments[3] is "stream" or "artwork")
                {
                    // The cookie is used when the UI is served from the same site as the API;
                    // the song-scoped ticket in the query string covers a UI talking to another server.
                    if (context.Request.Cookies.TryGetValue(
                            PlaybackTokenService.CookieName(songId),
                            out var token))
                    {
                        context.Token = token;
                    }
                    else if (context.Request.Query.TryGetValue("ticket", out var ticket))
                    {
                        context.Token = ticket.ToString();
                    }
                }

                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddAuthorization(options =>
{
    var userAccessPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireAssertion(context =>
            !context.User.HasClaim("scope", PlaybackTokenService.StreamScope)
            && !context.User.HasClaim("scope", PlaybackTokenService.CoverScope))
        .Build();
    options.AddPolicy("UserAccess", userAccessPolicy);
    options.AddPolicy("Admin", new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireAssertion(context =>
            !context.User.HasClaim("scope", PlaybackTokenService.StreamScope)
            && !context.User.HasClaim("scope", PlaybackTokenService.CoverScope)
            && context.User.Claims.Any(claim =>
                (claim.Type == "role" || claim.Type == ClaimTypes.Role)
                && claim.Value == UserRoles.Admin))
        .Build());
    options.AddPolicy("MediaStream", policy => policy
        .RequireAuthenticatedUser()
        .RequireClaim("scope", PlaybackTokenService.StreamScope));

    if (authenticationEnabled)
    {
        options.FallbackPolicy = userAccessPolicy;
    }
});

var app = builder.Build();
// Must run before the first-run guard, rate limiting, authentication and cookie
// handling so they see the client's real address and the proxy's HTTPS scheme.
app.Use(async (context, next) =>
{
    var setup = context.RequestServices.GetRequiredService<SetupService>();
    var knownProxies = ForwardedHeaderPolicy.ResolveKnownProxies(
        configuredForwardedProxies,
        setup.CurrentMode);
    if (knownProxies.Count > 0
        && ForwardedHeaderPolicy.IsTrustedProxy(context.Connection.RemoteIpAddress, knownProxies))
    {
        var client = ForwardedHeaderPolicy.ResolveClientAddress(
            context.Request.Headers["X-Forwarded-For"].ToString(),
            knownProxies);
        if (client is not null)
        {
            context.Connection.RemoteIpAddress = client;
        }

        var scheme = ForwardedHeaderPolicy.ResolveScheme(
            context.Request.Headers["X-Forwarded-Proto"].ToString());
        if (scheme is not null)
        {
            context.Request.Scheme = scheme;
        }
    }

    await next(context);
});

app.UseResponseCompression();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// Every failure leaves the API with a JSON body that says what went wrong, so
// clients never have to show a bare status code to the user.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (statusCode, message) = exception switch
    {
        BadHttpRequestException badRequest => (
            badRequest.StatusCode,
            $"The request could not be read: {badRequest.Message}"),
        ArgumentException argument => (
            StatusCodes.Status400BadRequest,
            argument.Message),
        _ => (
            StatusCodes.Status500InternalServerError,
            "The server hit an unexpected problem. Please try again; if it keeps happening, check the server logs.")
    };

    var logger = context.RequestServices
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger("Jesty.UnhandledException");
    logger.LogError(exception, "Unhandled error for {Method} {Path} (trace {TraceId})",
        context.Request.Method, context.Request.Path, context.TraceIdentifier);

    context.Response.StatusCode = statusCode;
    await context.Response.WriteAsJsonAsync(new
    {
        error = message,
        traceId = context.TraceIdentifier
    });
}));
app.UseStatusCodePages(async statusCodeContext =>
{
    var response = statusCodeContext.HttpContext.Response;
    await response.WriteAsJsonAsync(new
    {
        error = ApiErrors.ExplainStatusCode(response.StatusCode),
        traceId = statusCodeContext.HttpContext.TraceIdentifier
    });
});

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Content-Security-Policy"] =
        "default-src 'self'; "
        + "script-src 'self'; "
        + "style-src 'self' 'unsafe-inline'; "
        + "img-src 'self' data: blob: https:; "
        + "media-src 'self' blob: http: https:; "
        + "connect-src 'self'; "
        + "font-src 'self' data:; "
        + "worker-src 'self' blob:; "
        + "manifest-src 'self'; "
        + "frame-ancestors 'none'; "
        + "base-uri 'self'; "
        + "form-action 'self'; "
        + "object-src 'none'";
    if (context.Request.Path.StartsWithSegments("/api")
        && !context.Request.Path.Value!.EndsWith("/stream", StringComparison.Ordinal))
    {
        headers["Cache-Control"] = "no-store";
    }

    await next();
});

// First-run guard: before the first account exists, only the server itself may
// create that account or change the network setup. Otherwise whoever reaches a
// freshly installed server first could claim the administrator role. Use an SSH
// tunnel (ssh -L 5080:127.0.0.1:5080) for a headless install, or opt out with
// Setup__AllowRemoteFirstAdmin=true on a trusted network.
app.Use(async (context, next) =>
{
    if (BootstrapAccess.IsBootstrapPath(
        context.Request.Path.Value ?? string.Empty,
        context.Request.Method))
    {
        var database = context.RequestServices.GetRequiredService<MusicDbContext>();
        var hasUsers = await database.Users.AnyAsync(context.RequestAborted);
        var allowRemote = context.RequestServices
            .GetRequiredService<IConfiguration>()
            .GetValue(BootstrapAccess.AllowRemoteKey, false);
        if (!BootstrapAccess.Allows(
            hasUsers,
            allowRemote,
            context.Connection.RemoteIpAddress))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "Create the first administrator from the server itself, or through an SSH tunnel. Remote first-run setup is disabled."
            });
            return;
        }
    }

    await next();
});
// /admin always goes to the admin panel. The bare host serves the bundled web
// UI when present (Docker image, packaged deployments) and otherwise falls back
// to the admin panel for installs that only run the API, so existing servers
// keep their old landing page.
var hasBundledWebUi = app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists;
app.Use(async (context, next) =>
{
    if (context.Request.Path == "/admin"
        || (context.Request.Path == "/" && !hasBundledWebUi))
    {
        context.Response.Redirect("/admin/");
        return;
    }

    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
if (!authenticationEnabled)
{
    app.Use(async (context, next) =>
    {
        // No token and accounts turned off: treat the request as the local admin.
        // A playback ticket request arrives already authenticated and is untouched.
        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.User = localAdminPrincipal;
        }

        await next();
    });
}
app.UseAuthorization();

await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
    await database.Database.MigrateAsync();
    if (!await database.ServerSettings.AnyAsync())
    {
        database.ServerSettings.Add(new ServerSettings
        {
            Id = ServerSettings.SingletonId,
            RequireInvite = app.Configuration.GetValue("Registration:RequireInvite", true)
        });
        await database.SaveChangesAsync();
    }

    if (!authenticationEnabled
        && !await database.Users.AnyAsync(user => user.Id == localAdminId))
    {
        database.Users.Add(new UserAccount
        {
            Id = localAdminId,
            Username = "local",
            Email = null,
            Role = UserRoles.Admin,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();
    }
}

app.MapGet("/health", async (
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var databaseAvailable = await database.Database.CanConnectAsync(cancellationToken);
    return databaseAvailable
        ? Results.Ok(new { status = "ok", database = "ok" })
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

app.MapAdminEndpoints();

static string? DeviceLabel(string? userAgent)
{
    if (string.IsNullOrWhiteSpace(userAgent))
    {
        return null;
    }

    var trimmed = userAgent.Trim();
    return trimmed.Length <= 200 ? trimmed : trimmed[..200];
}

app.MapPost("/api/auth/register", async (
    RegisterRequest request,
    HttpContext context,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    try
    {
        if (string.IsNullOrWhiteSpace(request.DeviceName))
        {
            request = request with
            {
                DeviceName = DeviceLabel(context.Request.Headers.UserAgent.ToString())
            };
        }

        var tokens = await authentication.RegisterAsync(request, cancellationToken);
        return tokens is null
            ? Results.Conflict(new { error = "Username or email is already registered." })
            : Results.Ok(tokens);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).AllowAnonymous().RequireRateLimiting("auth");

app.MapGet("/api/auth/registration", async (
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await authentication.GetRegistrationStatusAsync(cancellationToken));
}).AllowAnonymous();

app.MapPost("/api/invites", async (
    CreateInviteRequest request,
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        var invite = await authentication.CreateInviteAsync(
            userId.Value,
            request,
            cancellationToken);
        return Results.Ok(invite);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("Admin");

app.MapGet("/api/invites", async (
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await authentication.ListInvitesAsync(cancellationToken));
}).RequireAuthorization("Admin");

app.MapDelete("/api/invites/{id:guid}", async (
    Guid id,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    return await authentication.RevokeInviteAsync(id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("Admin");

app.MapGet("/api/server/settings", async (
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await authentication.GetServerSettingsAsync(cancellationToken));
}).RequireAuthorization("Admin");

app.MapPut("/api/server/settings", async (
    UpdateServerSettingsRequest request,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await authentication.UpdateServerSettingsAsync(
        request.RequireInvite,
        cancellationToken));
}).RequireAuthorization("Admin");

app.MapGet("/api/server/library-location", (
    IConfiguration configuration,
    IHostEnvironment environment) =>
{
    return Results.Ok(new
    {
        path = LibraryLocation.CurrentRoot(configuration, environment),
        defaultPath = LibraryLocation.DefaultRoot(environment),
        configurable = true
    });
}).RequireAuthorization("Admin");

// The library root lets every client tell a loose track (filed directly under
// Music:Root) from one in an album folder. The path is no secret: each song
// already carries its absolute file path.
app.MapGet("/api/library/root", (
    IConfiguration configuration,
    IHostEnvironment environment) =>
{
    return Results.Ok(new { path = LibraryLocation.CurrentRoot(configuration, environment) });
}).RequireAuthorization("UserAccess");

// Tells clients whether to load the whole library into memory or page/search it
// on the server. The threshold is configurable and the mode can be forced with
// ?mode=paged or ?mode=full so a large-mode client can be tested on any library.
app.MapGet("/api/library/meta", async (
    string? mode,
    ClaimsPrincipal user,
    IConfiguration configuration,
    LibraryQueryService library,
    CancellationToken cancellationToken) =>
{
    var threshold = Math.Max(
        1,
        configuration.GetValue<int?>("Library:PagedThreshold")
            ?? LibraryQueryService.DefaultPagedThreshold);
    // The per-user stamps let a client reload only the shelf that changed
    // (likes, ratings, playlists, messages, profile, Home) after a resume.
    var userId = user.GetUserId();
    return Results.Ok(await library.GetMetaAsync(
        threshold,
        mode,
        cancellationToken,
        userId));
}).RequireAuthorization("UserAccess");

// The artist page's photo and discography. The client merges this with the songs
// it already has, so nothing is written to the library.
app.MapGet("/api/artists", async (
    string? name,
    ArtistService artists,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(name))
    {
        return Results.BadRequest(new { error = "An artist name is required." });
    }

    var profile = await artists.GetAsync(name, cancellationToken);
    return profile is null ? Results.NotFound() : Results.Ok(profile);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/artists/search", async (
    string? q,
    int? limit,
    LibraryQueryService libraryQuery,
    ArtistService artists,
    CancellationToken cancellationToken) =>
{
    var results = await libraryQuery.SearchArtistsAsync(q, limit ?? 8, cancellationToken);
    if (results.Length == 0)
    {
        return Results.Ok(results);
    }

    // Enrich the suggestion rows with the same Deezer photo the artist page uses,
    // but never let a slow or unreachable Deezer hold up typing in the search bar.
    using var photoCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    photoCts.CancelAfter(TimeSpan.FromMilliseconds(800));
    var enriched = await Task.WhenAll(results.Select(async result =>
    {
        try
        {
            return result with
            {
                PictureUrl = await artists.GetPictureAsync(result.Name, photoCts.Token),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return result;
        }
    }));
    return Results.Ok(enriched);
}).RequireAuthorization("UserAccess");

// One round trip for the search bar: relevance-ranked songs plus the top
// artists, albums and accounts. The songs are ranked from the in-memory
// LibrarySearchIndex instead of scanning the songs table per keystroke.
app.MapGet("/api/search", async (
    string? q,
    int? limit,
    bool? liked,
    ClaimsPrincipal user,
    LibrarySearchService search,
    CancellationToken cancellationToken) =>
{
    var results = await search.SearchAsync(
        q,
        limit ?? LibrarySearchService.DefaultSongLimit,
        user.GetUserId(),
        liked == true,
        cancellationToken);
    return Results.Ok(results);
}).RequireAuthorization("UserAccess");

app.MapPut("/api/server/library-location", (
    UpdateLibraryLocationRequest request,
    IConfiguration configuration,
    IHostEnvironment environment,
    LibrarySearchIndex searchIndex,
    ILogger<Program> logger) =>
{
    var result = LibraryLocation.TrySave(request.Path, configuration, environment, logger);
    if (!result.Ok)
    {
        return result.FailedOnServer
            ? Results.Json(
                new { error = result.Error },
                statusCode: StatusCodes.Status500InternalServerError)
            : Results.BadRequest(new { error = result.Error });
    }
    // The search snapshot resolves paths below the library root, so moving the
    // folder must rebuild it.
    searchIndex.Invalidate();

    return Results.Ok(new
    {
        path = LibraryLocation.CurrentRoot(configuration, environment),
        defaultPath = LibraryLocation.DefaultRoot(environment),
        configurable = true
    });
}).RequireAuthorization("Admin");

/* ------------------------------------------------------ Server sync --- */

app.MapGet("/api/sync/config", async (
    MusicDbContext database,
    ServerSyncService sync,
    CancellationToken cancellationToken) =>
{
    var settings = await database.ServerSettings.SingleAsync(cancellationToken);
    if (string.IsNullOrWhiteSpace(settings.SyncKey))
    {
        // The key only exists once an admin looks at the panel, so a fresh server
        // accepts no peer until the admin decides to share it.
        settings.SyncKey = ServerSyncKeys.Create();
        await database.SaveChangesAsync(cancellationToken);
    }

    var peers = await database.ServerPeers
        .AsNoTracking()
        .OrderBy(peer => peer.Name)
        .Select(peer => new ServerPeerInfo(
            peer.Id,
            peer.Name,
            peer.BaseUrl,
            peer.CreatedAt,
            peer.LastSyncAt,
            peer.LastSyncError))
        .ToListAsync(cancellationToken);
    return Results.Ok(new SyncConfig(settings.SyncKey, peers, sync.GetCurrent()));
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

app.MapPost("/api/sync/key/rotate", async (
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var settings = await database.ServerSettings.SingleAsync(cancellationToken);
    settings.SyncKey = ServerSyncKeys.Create();
    await database.SaveChangesAsync(cancellationToken);
    return Results.Ok(new { syncKey = settings.SyncKey });
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

// One line that another server can paste to start pulling from this one.
app.MapGet("/api/sync/pairing", async (
    HttpContext context,
    MusicDbContext database,
    TunnelService tunnel,
    CancellationToken cancellationToken) =>
{
    var settings = await database.ServerSettings.SingleAsync(cancellationToken);
    if (string.IsNullOrWhiteSpace(settings.SyncKey))
    {
        settings.SyncKey = ServerSyncKeys.Create();
        await database.SaveChangesAsync(cancellationToken);
    }

    var url = PublicConnectUrl(context, tunnel);
    return Results.Ok(new SyncPairing(
        ServerPairing.Create(url, settings.SyncKey, Environment.MachineName),
        url,
        settings.SyncKey));
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

app.MapPost("/api/sync/peers/pair", async (
    PairServerRequest request,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    if (ServerPairing.TryParse(request.Code) is not { } details)
    {
        return Results.BadRequest(new { error = "That pairing code is not valid." });
    }

    if (await database.ServerPeers.AnyAsync(peer => peer.BaseUrl == details.Url, cancellationToken))
    {
        return Results.Conflict(new { error = "That server is already added." });
    }

    var name = request.Name?.Trim();
    if (string.IsNullOrWhiteSpace(name))
    {
        name = details.Name;
    }

    if (string.IsNullOrWhiteSpace(name))
    {
        name = new Uri(details.Url).Host;
    }

    var added = new ServerPeer
    {
        Id = Guid.NewGuid(),
        Name = name.Length > 100 ? name[..100] : name,
        BaseUrl = details.Url,
        SyncKey = details.Key,
        CreatedAt = DateTimeOffset.UtcNow
    };
    database.ServerPeers.Add(added);
    await database.SaveChangesAsync(cancellationToken);
    return Results.Ok(new ServerPeerInfo(
        added.Id,
        added.Name,
        added.BaseUrl,
        added.CreatedAt,
        added.LastSyncAt,
        added.LastSyncError));
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

app.MapPost("/api/sync/peers", async (
    AddServerPeerRequest request,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var raw = (request.Url ?? string.Empty).Trim().TrimEnd('/');
    if (!OutboundUrlPolicy.TryParsePeerUrl(raw, out var uri) || uri is null)
    {
        return Results.BadRequest(new { error = "Enter another server's public address, for example https://music.example.com." });
    }

    var key = (request.Key ?? string.Empty).Trim();
    if (key.Length < 16)
    {
        return Results.BadRequest(new { error = "Paste the sync key from the other server." });
    }

    if (await database.ServerPeers.AnyAsync(peer => peer.BaseUrl == raw, cancellationToken))
    {
        return Results.Conflict(new { error = "That server is already added." });
    }

    var name = (request.Name ?? string.Empty).Trim();
    if (name.Length == 0)
    {
        name = uri.Host;
    }

    var added = new ServerPeer
    {
        Id = Guid.NewGuid(),
        Name = name.Length > 100 ? name[..100] : name,
        BaseUrl = raw,
        SyncKey = key,
        CreatedAt = DateTimeOffset.UtcNow
    };
    database.ServerPeers.Add(added);
    await database.SaveChangesAsync(cancellationToken);
    return Results.Ok(new ServerPeerInfo(
        added.Id,
        added.Name,
        added.BaseUrl,
        added.CreatedAt,
        added.LastSyncAt,
        added.LastSyncError));
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

app.MapDelete("/api/sync/peers/{id:guid}", async (
    Guid id,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    return await ServerSyncService.RemovePeerAsync(database, id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

app.MapGet("/api/sync/peers/{id:guid}/plan", async (
    Guid id,
    ServerSyncService sync,
    CancellationToken cancellationToken) =>
{
    var plan = await sync.PlanAsync(id, cancellationToken);
    return plan is null ? Results.NotFound() : Results.Ok(plan);
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

app.MapPost("/api/sync/peers/{id:guid}/run", async (
    Guid id,
    MusicDbContext database,
    ServerSyncService sync,
    CancellationToken cancellationToken) =>
{
    if (!await database.ServerPeers.AnyAsync(peer => peer.Id == id, cancellationToken))
    {
        return Results.NotFound();
    }

    if (!sync.TryStart(id, out var status, out var error))
    {
        return Results.Conflict(new { error, status });
    }

    return Results.Accepted("/api/sync/status", status);
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

app.MapGet("/api/sync/status", (ServerSyncService sync) => Results.Ok(sync.GetCurrent()))
    .RequireAuthorization("Admin")
    .RequireRateLimiting("sync");

app.MapPost("/api/sync/cancel", (ServerSyncService sync) =>
{
    sync.Cancel();
    return Results.Accepted("/api/sync/status", sync.GetCurrent());
}).RequireAuthorization("Admin").RequireRateLimiting("sync");

// Peer-facing: another server that knows the key reads the library and the
// public playlists, then copies the files it does not have.
app.MapGet("/api/sync/manifest", async (
    HttpContext context,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var settings = await database.ServerSettings
        .AsNoTracking()
        .SingleOrDefaultAsync(cancellationToken);
    if (!ServerSyncKeys.Matches(settings?.SyncKey, context.Request.Headers[ServerSyncService.KeyHeader]))
    {
        return Results.Unauthorized();
    }

    var songs = await database.Songs
        .AsNoTracking()
        .OrderBy(song => song.Artist)
        .ThenBy(song => song.Title)
        .ToListAsync(cancellationToken);
    var playlists = await database.Playlists
        .AsNoTracking()
        .Where(playlist => playlist.IsPublic)
        .OrderBy(playlist => playlist.Name)
        .Select(playlist => new
        {
            playlist.Id,
            playlist.Name,
            playlist.UpdatedAt,
            HasCover = playlist.CoverData != null,
            SongIds = playlist.Songs
                .OrderBy(track => track.Position)
                .Select(track => track.SongId)
                .ToList()
        })
        .ToListAsync(cancellationToken);

    return Results.Ok(new SyncManifest(
        Environment.MachineName,
        songs.Select(song => new SyncManifestSong(
            song.Id,
            song.Title,
            song.Artist,
            song.Album,
            song.Genre,
            song.Year,
            song.Format,
            song.SizeBytes,
            song.DurationSeconds,
            song.ModifiedAt)).ToList(),
        playlists.Select(playlist => new SyncManifestPlaylist(
            playlist.Id,
            playlist.Name,
            playlist.UpdatedAt,
            playlist.SongIds,
            playlist.HasCover)).ToList()));
}).AllowAnonymous().RequireRateLimiting("sync");

app.MapGet("/api/sync/playlists/{id:guid}/cover", async (
    Guid id,
    HttpContext context,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var settings = await database.ServerSettings
        .AsNoTracking()
        .SingleOrDefaultAsync(cancellationToken);
    if (!ServerSyncKeys.Matches(settings?.SyncKey, context.Request.Headers[ServerSyncService.KeyHeader]))
    {
        return Results.Unauthorized();
    }

    var cover = await database.Playlists
        .AsNoTracking()
        .Where(playlist => playlist.Id == id
            && playlist.IsPublic
            && playlist.CoverData != null
            && playlist.CoverContentType != null)
        .Select(playlist => new { playlist.CoverContentType, playlist.CoverData })
        .SingleOrDefaultAsync(cancellationToken);
    var coverType = ServerSyncService.NormalizePlaylistCoverContentType(cover?.CoverContentType);
    return cover is null || coverType is null
        ? Results.NotFound()
        : Results.File(
            cover.CoverData!,
            coverType,
            enableRangeProcessing: false);
}).AllowAnonymous().RequireRateLimiting("sync");

app.MapGet("/api/sync/songs/{id:guid}/file", async (
    Guid id,
    HttpContext context,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var settings = await database.ServerSettings
        .AsNoTracking()
        .SingleOrDefaultAsync(cancellationToken);
    if (!ServerSyncKeys.Matches(settings?.SyncKey, context.Request.Headers[ServerSyncService.KeyHeader]))
    {
        return Results.Unauthorized();
    }

    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (song is null || !File.Exists(song.FilePath))
    {
        return Results.NotFound();
    }

    return ServeSharedReadFile(
        song.FilePath,
        "application/octet-stream",
        Path.GetFileName(song.FilePath),
        enableRangeProcessing: false);
}).AllowAnonymous().RequireRateLimiting("sync");

app.MapGet("/api/sync/shared-playlists", async (
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var imported = await database.SharedPlaylistImports
        .AsNoTracking()
        .Where(item => item.UserId == userId)
        .Select(item => new { item.SharedPlaylistId, item.LocalPlaylistId })
        .ToListAsync(cancellationToken);
    var importedByPlaylist = imported.ToDictionary(item => item.SharedPlaylistId, item => item.LocalPlaylistId);
    var dismissed = (await database.SharedPlaylistDismissals
        .AsNoTracking()
        .Where(item => item.UserId == userId)
        .Select(item => item.SharedPlaylistId)
        .ToListAsync(cancellationToken))
        .ToHashSet();

    var playlists = await database.SharedPlaylists
        .AsNoTracking()
        .OrderBy(playlist => playlist.Name)
        .Select(playlist => new
        {
            playlist.Id,
            playlist.Name,
            PeerName = playlist.Peer.Name,
            SongCount = playlist.Songs.Count,
            Available = playlist.Songs.Count(track => track.PeerSong.LocalSongId != null)
        })
        .ToListAsync(cancellationToken);

    return Results.Ok(playlists
        .Select(playlist => new SharedPlaylistInfo(
            playlist.Id,
            playlist.Name,
            playlist.PeerName,
            playlist.SongCount,
            playlist.Available,
            importedByPlaylist.ContainsKey(playlist.Id),
            importedByPlaylist.GetValueOrDefault(playlist.Id),
            dismissed.Contains(playlist.Id)))
        .ToList());
}).RequireAuthorization("UserAccess").RequireRateLimiting("sync");

app.MapGet("/api/sync/shared-playlists/{id:guid}", async (
    Guid id,
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var shared = await database.SharedPlaylists
        .AsNoTracking()
        .Include(playlist => playlist.Peer)
        .Include(playlist => playlist.Songs)
        .ThenInclude(track => track.PeerSong)
        .SingleOrDefaultAsync(playlist => playlist.Id == id, cancellationToken);
    if (shared is null)
    {
        return Results.NotFound();
    }

    var imported = await database.SharedPlaylistImports
        .AsNoTracking()
        .SingleOrDefaultAsync(
            item => item.SharedPlaylistId == id && item.UserId == userId,
            cancellationToken);
    var dismissed = await database.SharedPlaylistDismissals
        .AsNoTracking()
        .AnyAsync(item => item.SharedPlaylistId == id && item.UserId == userId, cancellationToken);

    var localIds = shared.Songs
        .Select(track => track.PeerSong.LocalSongId)
        .Where(songId => songId is not null)
        .Select(songId => songId!.Value)
        .ToHashSet();
    var durations = await database.Songs
        .AsNoTracking()
        .Where(song => localIds.Contains(song.Id))
        .Select(song => new { song.Id, song.DurationSeconds })
        .ToDictionaryAsync(song => song.Id, song => song.DurationSeconds, cancellationToken);

    var tracks = shared.Songs
        .OrderBy(track => track.Position)
        .Select(track => new SharedPlaylistTrack(
            track.PeerSong.LocalSongId,
            track.PeerSong.Title,
            track.PeerSong.Artist,
            track.PeerSong.Album,
            track.PeerSong.LocalSongId is { } songId ? durations.GetValueOrDefault(songId) : null,
            track.PeerSong.LocalSongId is not null))
        .ToList();

    return Results.Ok(new SharedPlaylistDetails(
        shared.Id,
        shared.Name,
        shared.Peer.Name,
        tracks.Count,
        tracks.Count(track => track.Available),
        imported is not null,
        imported?.LocalPlaylistId,
        dismissed,
        tracks));
}).RequireAuthorization("UserAccess").RequireRateLimiting("sync");

app.MapPost("/api/sync/shared-playlists/{id:guid}/dismiss", async (
    Guid id,
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    if (!await database.SharedPlaylists.AnyAsync(playlist => playlist.Id == id, cancellationToken))
    {
        return Results.NotFound();
    }

    var existing = await database.SharedPlaylistDismissals
        .SingleOrDefaultAsync(
            item => item.SharedPlaylistId == id && item.UserId == userId,
            cancellationToken);
    if (existing is null)
    {
        database.SharedPlaylistDismissals.Add(new SharedPlaylistDismissal
        {
            Id = Guid.NewGuid(),
            SharedPlaylistId = id,
            UserId = userId.Value,
            DismissedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync(cancellationToken);
    }

    return Results.NoContent();
}).RequireAuthorization("UserAccess").RequireRateLimiting("sync");

app.MapDelete("/api/sync/shared-playlists/{id:guid}/dismiss", async (
    Guid id,
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var existing = await database.SharedPlaylistDismissals
        .SingleOrDefaultAsync(
            item => item.SharedPlaylistId == id && item.UserId == userId,
            cancellationToken);
    if (existing is not null)
    {
        database.SharedPlaylistDismissals.Remove(existing);
        await database.SaveChangesAsync(cancellationToken);
    }

    return Results.NoContent();
}).RequireAuthorization("UserAccess").RequireRateLimiting("sync");

app.MapPost("/api/sync/shared-playlists/{id:guid}/import", async (
    Guid id,
    ClaimsPrincipal user,
    ServerSyncService sync,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var result = await sync.ImportSharedPlaylistAsync(id, userId.Value, cancellationToken);
    return result is null ? Results.NotFound() : Results.Ok(result);
}).RequireAuthorization("UserAccess").RequireRateLimiting("sync");

/* -------------------------------------------------- Connect a phone --- */

// Where a phone should point: the public tunnel host when one is running,
// otherwise the server's LAN address. The admin panel usually opens through
// 127.0.0.1, which a phone cannot reach, so the request host is only a fallback.
app.MapGet("/api/server/connect", async (
    HttpContext context,
    MusicDbContext database,
    IConfiguration configuration,
    IHostEnvironment environment,
    TunnelService tunnel,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    var settings = await database.ServerSettings
        .AsNoTracking()
        .SingleAsync(cancellationToken);
    var url = PublicConnectUrl(context, tunnel);
    string? inviteCode = null;
    if (settings.RequireInvite)
    {
        var userId = user.GetUserId();
        if (userId is null)
        {
            return Results.Unauthorized();
        }

        inviteCode = await EnsureConnectInviteAsync(database, userId.Value, cancellationToken);
    }

    return Results.Ok(new ServerConnectInfo(url, inviteCode, settings.RequireInvite));
}).RequireAuthorization("Admin");

app.MapGet("/api/server/connect/qr.png", async (
    HttpContext context,
    MusicDbContext database,
    IConfiguration configuration,
    IHostEnvironment environment,
    TunnelService tunnel,
    ClaimsPrincipal user,
    CancellationToken cancellationToken) =>
{
    var settings = await database.ServerSettings
        .AsNoTracking()
        .SingleAsync(cancellationToken);
    var url = PublicConnectUrl(context, tunnel);
    string? inviteCode = null;
    if (settings.RequireInvite)
    {
        var userId = user.GetUserId();
        if (userId is null)
        {
            return Results.Unauthorized();
        }

        inviteCode = await EnsureConnectInviteAsync(database, userId.Value, cancellationToken);
    }

    var payload = inviteCode is null
        ? $"jesty://connect?url={Uri.EscapeDataString(url)}"
        : $"jesty://connect?url={Uri.EscapeDataString(url)}&invite={Uri.EscapeDataString(inviteCode)}";
    using var generator = new QRCoder.QRCodeGenerator();
    using var data = generator.CreateQrCode(payload, QRCoder.QRCodeGenerator.ECCLevel.Q);
    var png = new QRCoder.PngByteQRCode(data).GetGraphic(8);
    context.Response.Headers.CacheControl = "no-store";
    return Results.File(png, "image/png");
}).RequireAuthorization("Admin");

app.MapGet("/api/server/logs", async (
    MongoLogStore logs,
    int? limit,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await logs.GetRecentAsync(
            Math.Clamp(limit ?? 200, 1, 1_000),
            cancellationToken));
    }
    catch (InvalidOperationException exception)
    {
        return Results.Json(
            new { error = exception.Message },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization("Admin");

app.MapPost("/api/presence", async (
    PresenceRequest? request,
    ClaimsPrincipal user,
    AuthService authentication,
    PresenceTracker presence,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var clientId = request?.ClientId;
    var isPlaying = request?.IsPlaying ?? false;
    await authentication.RecordPresenceAsync(
        userId.Value,
        request?.SongId,
        clientId,
        isPlaying,
        request?.RadioName,
        request?.RadioDetail,
        request?.DeviceName,
        request?.CanTransfer ?? false,
        cancellationToken);

    // Tell the client to pause when another of its devices has playback now.
    var normalizedClientId = PresenceTracker.NormalizeClientId(clientId);
    var activeClientId = presence.GetActiveClientId(userId.Value);
    var shouldPause = isPlaying
        && activeClientId is not null
        && !string.Equals(activeClientId, normalizedClientId, StringComparison.Ordinal);
    return Results.Ok(new PresenceAck(shouldPause));
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/presence", (
    string? clientId,
    ClaimsPrincipal user,
    PresenceTracker presence) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    presence.RemoveClient(userId.Value, clientId);
    return Results.NoContent();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/devices", async (
    string? clientId,
    ClaimsPrincipal user,
    PresenceTracker presence,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var devices = presence.GetDevices(userId.Value);
    var songIds = devices
        .Where(device => device.SongId is not null)
        .Select(device => device.SongId!.Value)
        .Distinct()
        .ToArray();
    var songs = songIds.Length == 0
        ? new Dictionary<Guid, Song>()
        : await database.Songs
            .AsNoTracking()
            .Where(song => songIds.Contains(song.Id))
            .ToDictionaryAsync(song => song.Id, cancellationToken);

    string? SongValue(DeviceSession device, Func<Song, string?> pick) =>
        device.SongId is { } songId && songs.TryGetValue(songId, out var song)
            ? pick(song)
            : null;

    var normalizedClientId = PresenceTracker.NormalizeClientId(clientId);
    var activeClientId = presence.GetActiveClientId(userId.Value);
    var mine = devices.FirstOrDefault(device =>
        string.Equals(device.ClientId, normalizedClientId, StringComparison.Ordinal));
    var shouldPause = mine is { IsPlaying: true }
        && activeClientId is not null
        && !string.Equals(activeClientId, normalizedClientId, StringComparison.Ordinal);
    var command = presence.TakeCommand(userId.Value, normalizedClientId);

    return Results.Ok(new DevicesResponse(
        devices.Select(device => new DeviceInfo(
            device.ClientId,
            device.DeviceName,
            device.SongId,
            SongValue(device, song => song.Title),
            SongValue(device, song => song.Artist),
            device.RadioName,
            device.IsPlaying,
            device.LastSeenAt,
            device.CanTransfer)).ToArray(),
        activeClientId,
        shouldPause,
        command));
}).RequireAuthorization("UserAccess");

app.MapPost("/api/devices/transfer", (
    DeviceTransferRequest request,
    ClaimsPrincipal user,
    PresenceTracker presence) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var target = PresenceTracker.NormalizeClientId(request.TargetClientId);
    if (string.IsNullOrWhiteSpace(request.TargetClientId))
    {
        return Results.BadRequest(new { error = "Choose a device." });
    }

    var device = presence.GetDevices(userId.Value).FirstOrDefault(item =>
        string.Equals(item.ClientId, target, StringComparison.Ordinal));
    if (device is null)
    {
        return Results.NotFound(new { error = "That device is no longer online." });
    }

    if (!device.CanTransfer)
    {
        return Results.BadRequest(new { error = "That device cannot receive playback." });
    }

    double? position = null;
    if (request.PositionSeconds is { } requestedPosition)
    {
        if (!double.IsFinite(requestedPosition))
        {
            return Results.BadRequest(new { error = "The playback position is invalid." });
        }

        position = Math.Clamp(requestedPosition, 0, 86_400);
    }

    presence.QueueCommand(
        userId.Value,
        target,
        new DeviceCommand(
            request.IsPlaying ? "play" : "pause",
            request.SongId,
            position));
    return Results.NoContent();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/server/activity", async (
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await authentication.GetActivityAsync(cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapGet("/api/account/profile", async (
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var profile = await authentication.GetAccountProfileAsync(userId.Value, cancellationToken);
    return profile is null ? Results.NotFound() : Results.Ok(profile);
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/account", async (
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await authentication.DeleteAccountAsync(userId.Value, cancellationToken) switch
    {
        AccountDeletionResult.Deleted => Results.NoContent(),
        AccountDeletionResult.LastAdmin => Results.Conflict(new
        {
            error = "Create another administrator before deleting this account."
        }),
        _ => Results.NotFound()
    };
}).RequireAuthorization("UserAccess");

app.MapGet("/api/account/scrobbling", async (
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var token = await database.Users
        .AsNoTracking()
        .Where(candidate => candidate.Id == userId.Value)
        .Select(candidate => candidate.ListenBrainzToken)
        .FirstOrDefaultAsync(cancellationToken);
    return Results.Ok(new ScrobblingSettings(!string.IsNullOrWhiteSpace(token)));
}).RequireAuthorization("UserAccess");

app.MapGet("/api/account/taste", async (
    ClaimsPrincipal user,
    TasteProfileService tastes,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    return userId is null
        ? Results.Unauthorized()
        : Results.Ok(await tastes.GetAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapPut("/api/account/taste", async (
    UpdateTasteProfileRequest request,
    ClaimsPrincipal user,
    TasteProfileService tastes,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        return Results.Ok(await tastes.SaveAsync(userId.Value, request, cancellationToken));
    }
    catch (InvalidOperationException)
    {
        return Results.NotFound();
    }
}).RequireAuthorization("UserAccess");

app.MapPut("/api/account/scrobbling", async (
    UpdateScrobblingRequest request,
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var account = await database.Users.SingleOrDefaultAsync(
        candidate => candidate.Id == userId.Value,
        cancellationToken);
    if (account is null)
    {
        return Results.NotFound();
    }

    var token = request.ListenBrainzToken?.Trim();
    if (token is { Length: > 200 })
    {
        return Results.BadRequest(new { error = "That ListenBrainz token is too long." });
    }

    if (token is { Length: > 0 } && token.Any(character => character < 0x21 || character > 0x7E))
    {
        return Results.BadRequest(new { error = "That ListenBrainz token contains unsupported characters." });
    }

    account.ListenBrainzToken = string.IsNullOrEmpty(token) ? null : token;
    await database.SaveChangesAsync(cancellationToken);
    return Results.Ok(new ScrobblingSettings(account.ListenBrainzToken is not null));
}).RequireAuthorization("UserAccess");

app.MapPut("/api/account/profile/email", async (
    UpdateEmailRequest request,
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        var result = await authentication.UpdateEmailAsync(
            userId.Value,
            request.Email,
            cancellationToken);
        return result switch
        {
            EmailUpdateResult.EmailInUse =>
                Results.Conflict(new { error = "Email is already registered." }),
            EmailUpdateResult.UserNotFound => Results.NotFound(),
            _ => Results.NoContent()
        };
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("UserAccess");

app.MapPut("/api/account/profile/password", async (
    ChangePasswordRequest request,
    HttpContext context,
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        if (string.IsNullOrWhiteSpace(request.DeviceName))
        {
            request = request with
            {
                DeviceName = DeviceLabel(context.Request.Headers.UserAgent.ToString())
            };
        }

        var tokens = await authentication.ChangePasswordAsync(
            userId.Value,
            request,
            cancellationToken);
        return tokens is null
            ? Results.BadRequest(new { error = "Current password is incorrect." })
            : Results.Ok(tokens);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("UserAccess").RequireRateLimiting("auth");

const long maxAvatarBytes = 2 * 1024 * 1024;
var allowedAvatarTypes = new[] { "image/png", "image/jpeg", "image/webp", "image/gif" };

app.MapPut("/api/account/avatar", async (
    HttpRequest request,
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    if (!request.HasFormContentType)
    {
        return Results.BadRequest(new { error = "Upload an image file." });
    }

    var form = await request.ReadFormAsync(cancellationToken);
    var file = form.Files.Count > 0 ? form.Files[0] : null;
    if (file is null || file.Length == 0)
    {
        return Results.BadRequest(new { error = "Choose an image file." });
    }

    if (file.Length > maxAvatarBytes)
    {
        return Results.BadRequest(new { error = "The image must be 2 MB or smaller." });
    }

    var contentType = (file.ContentType ?? string.Empty).ToLowerInvariant();
    if (!allowedAvatarTypes.Contains(contentType))
    {
        return Results.BadRequest(new { error = "Use a PNG, JPEG, WebP, or GIF image." });
    }

    using var buffer = new MemoryStream();
    await file.CopyToAsync(buffer, cancellationToken);
    var data = buffer.ToArray();
    if (!MediaSignatures.ImageMatches(contentType, data))
    {
        return Results.BadRequest(new { error = "The uploaded file is not a valid image." });
    }

    var updated = await authentication.SetAvatarAsync(
        userId.Value,
        contentType,
        data,
        cancellationToken);
    return updated ? Results.NoContent() : Results.NotFound();
})
.RequireAuthorization("UserAccess")
.RequireRateLimiting("media")
.WithMetadata(new RequestSizeLimitAttribute(3_000_000));

app.MapDelete("/api/account/avatar", async (
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await authentication.ClearAvatarAsync(userId.Value, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/account/avatar/{userId:guid}", async (
    Guid userId,
    HttpContext context,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var avatar = await authentication.GetAvatarAsync(userId, cancellationToken);
    return avatar is null
        ? MissingImage(context)
        : CachedImage(avatar.Value.Data, avatar.Value.ContentType, context);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/auth/login", async (
    LoginRequest request,
    HttpContext context,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.DeviceName))
    {
        request = request with
        {
            DeviceName = DeviceLabel(context.Request.Headers.UserAgent.ToString())
        };
    }

    var tokens = await authentication.LoginAsync(request, cancellationToken);
    return tokens is null ? Results.Unauthorized() : Results.Ok(tokens);
}).AllowAnonymous().RequireRateLimiting("auth");

app.MapPost("/api/auth/refresh", async (
    RefreshRequest request,
    HttpContext context,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.DeviceName))
    {
        request = request with
        {
            DeviceName = DeviceLabel(context.Request.Headers.UserAgent.ToString())
        };
    }

    var tokens = await authentication.RefreshAsync(request, cancellationToken);
    return tokens is null ? Results.Unauthorized() : Results.Ok(tokens);
}).AllowAnonymous().RequireRateLimiting("token");

app.MapGet("/api/auth/sessions", async (
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    Guid? current = Guid.TryParse(user.FindFirst("sid")?.Value, out var sessionId)
        ? sessionId
        : null;
    return Results.Ok(
        await authentication.ListSessionsAsync(userId.Value, current, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/auth/sessions/{id:guid}", async (
    Guid id,
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var revoked = await authentication.RevokeSessionAsync(userId.Value, id, cancellationToken);
    return revoked ? Results.NoContent() : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapPost("/api/auth/logout", async (
    LogoutRequest request,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    await authentication.RevokeRefreshTokenAsync(request, cancellationToken);
    return Results.NoContent();
}).AllowAnonymous().RequireRateLimiting("token");

// Admins help a listener who forgot their password: the server generates a one-time
// password and signs every session of that account out. The admin's own password is
// changed from the account settings or the server console.
app.MapGet("/api/admin/users", async (
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await authentication.ListUsersAsync(cancellationToken));
}).RequireAuthorization("Admin");

app.MapPost("/api/admin/users/{id:guid}/reset-password", async (
    Guid id,
    ClaimsPrincipal user,
    AuthService authentication,
    CancellationToken cancellationToken) =>
{
    var actorId = user.GetUserId();
    if (actorId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        var result = await authentication.ResetUserPasswordAsync(
            actorId.Value,
            id,
            cancellationToken);
        return result is null
            ? Results.NotFound(new { error = "That account no longer exists." })
            : Results.Ok(result);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("Admin");

app.MapGet("/api/songs", async (
    int? page,
    int? pageSize,
    string? q,
    string? sort,
    string? direction,
    string? artist,
    string? album,
    MusicDbContext database,
    LibraryQueryService library,
    CancellationToken cancellationToken) =>
{
    var paged = page is not null
        || pageSize is not null
        || !string.IsNullOrWhiteSpace(q)
        || !string.IsNullOrWhiteSpace(sort)
        || !string.IsNullOrWhiteSpace(direction)
        || !string.IsNullOrWhiteSpace(artist)
        || !string.IsNullOrWhiteSpace(album);
    if (paged)
    {
        return Results.Ok(await library.QueryAsync(
            new LibrarySongsQuery(
                q,
                sort,
                direction,
                page ?? 1,
                pageSize ?? 100,
                artist,
                album),
            cancellationToken));
    }

    // Older clients and small libraries still use the full response.
    var songs = await database.Songs
        .AsNoTracking()
        .OrderBy(song => song.Artist)
        .ThenBy(song => song.Title)
        .ToArrayAsync(cancellationToken);
    return Results.Ok(songs);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/songs/{id:guid}", async (
    Guid id,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(song => song.Id == id, cancellationToken);
    return song is null ? Results.NotFound() : Results.Ok(song);
}).RequireAuthorization("UserAccess");

IResult ServeEmbeddedCover(
    Song song,
    ILogger<Program> logger,
    HttpContext context,
    bool publicCache = false)
{
    if (!File.Exists(song.FilePath))
    {
        return MissingImage(context);
    }

    try
    {
        using var audioFile = TagLib.File.Create(song.FilePath);
        var picture = audioFile.Tag.Pictures.FirstOrDefault();
        var contentType = picture?.MimeType?.ToLowerInvariant();
        if (picture is null
            || picture.Data.Data.Length == 0
            // An embedded picture is read into memory for every request; a crafted
            // file must not turn that into an easy way to exhaust the server.
            || picture.Data.Data.Length > 2 * 1024 * 1024
            || contentType is not ("image/jpeg" or "image/png" or "image/webp" or "image/gif"))
        {
            return MissingImage(context);
        }

        return CachedImage(picture.Data.Data, contentType, context, publicCache);
    }
    catch (Exception exception) when (
        exception is TagLib.CorruptFileException
            or TagLib.UnsupportedFormatException
            or IOException
            or UnauthorizedAccessException)
    {
        logger.LogWarning(exception, "Could not read cover art from {AudioFile}.", song.FilePath);
        return MissingImage(context);
    }
}

static IResult CachedImage(
    byte[] data,
    string contentType,
    HttpContext context,
    bool publicCache = false)
{
    // Store the image but always revalidate: an updated avatar or cover gets a
    // new ETag and the client receives 304 (no body) while it is unchanged.
    context.Response.Headers["Cache-Control"] = publicCache
        ? "public, max-age=3600"
        : "private, no-cache";
    if (!publicCache)
    {
        context.Response.Headers["Vary"] = "Authorization";
    }
    var hash = Convert.ToHexString(SHA256.HashData(data));
    var safeType = ServerSyncService.NormalizePlaylistCoverContentType(contentType)
        ?? "application/octet-stream";
    return Results.File(
        data,
        safeType,
        entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{hash}\""));
}

static IResult MissingImage(HttpContext context)
{
    context.Response.Headers["Cache-Control"] = "private, no-cache";
    return Results.NotFound();
}

// Album artwork filled in by the Deezer lookup wins over the embedded picture,
// which is often just the video thumbnail or missing entirely.
async Task<IResult?> ServeStoredCoverAsync(
    Guid songId,
    MusicDbContext database,
    HttpContext context,
    CancellationToken cancellationToken,
    bool publicCache = false)
{
    var cover = await database.SongCovers
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.SongId == songId, cancellationToken);
    return cover is null
        ? null
        : CachedImage(cover.Data, cover.ContentType, context, publicCache);
}

app.MapGet("/api/songs/{id:guid}/cover", async (
    Guid id,
    HttpContext context,
    MusicDbContext database,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (song is null)
    {
        return MissingImage(context);
    }

    var stored = await ServeStoredCoverAsync(id, database, context, cancellationToken);
    return stored ?? ServeEmbeddedCover(song, logger, context);
}).RequireAuthorization("UserAccess");

// Same cover art, but authenticated with the song-scoped playback ticket so
// browsers can use it as Media Session artwork without custom headers.
app.MapGet("/api/songs/{id:guid}/artwork", async (
    Guid id,
    ClaimsPrincipal user,
    HttpContext context,
    MusicDbContext database,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirst("song_id")?.Value, out var ticketSongId)
        || ticketSongId != id)
    {
        return Results.Forbid();
    }

    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (song is null)
    {
        return MissingImage(context);
    }

    var stored = await ServeStoredCoverAsync(id, database, context, cancellationToken);
    return stored ?? ServeEmbeddedCover(song, logger, context);
}).RequireAuthorization("MediaStream");

// Resolves an image URL Discord can fetch from the public internet. Prefers the
// Deezer CDN URL, otherwise signs a public cover route when the server is
// reachable from outside, and resolves the Deezer URL on demand for LAN setups.
app.MapGet("/api/songs/{id:guid}/cover-url", async (
    Guid id,
    HttpContext context,
    ClaimsPrincipal user,
    MusicDbContext database,
    CoverUrlService coverUrls,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (song is null)
    {
        return Results.NotFound();
    }

    context.Response.Headers.CacheControl = "no-store";
    var url = await coverUrls.ResolveForDiscordAsync(context, song, cancellationToken);
    return Results.Ok(new { url });
}).RequireAuthorization("UserAccess");

// The cover URL handed to Discord, authenticated with a compact signed song
// token instead of a session so Discord's media proxy can fetch it while the
// URL stays below Discord's 256-character asset limit.
app.MapGet("/api/songs/{id:guid}/cover-public", async (
    Guid id,
    HttpContext context,
    MusicDbContext database,
    PlaybackTokenService coverTokens,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    var token = context.Request.Query["token"].ToString();
    if (!coverTokens.ValidateCoverTicket(token, id))
    {
        return Results.Unauthorized();
    }

    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (song is null)
    {
        return MissingImage(context);
    }

    var stored = await ServeStoredCoverAsync(
        id, database, context, cancellationToken, publicCache: true);
    return stored ?? ServeEmbeddedCover(song, logger, context, publicCache: true);
}).AllowAnonymous().RequireRateLimiting("sync");

app.MapGet("/api/songs/{id:guid}/lyrics", async (
    Guid id,
    MusicDbContext database,
    LyricsService lyrics,
    CancellationToken cancellationToken) =>
{
    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (song is null)
    {
        return Results.NotFound();
    }

    var result = await lyrics.GetAsync(song, cancellationToken);
    return result is null ? Results.NotFound() : Results.Ok(result);
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/songs/{id:guid}", async (
    Guid id,
    LocalMusicDeleter deleter,
    LibrarySearchIndex searchIndex,
    CancellationToken cancellationToken) =>
{
    try
    {
        var deleted = await deleter.DeleteAsync(id, cancellationToken);
        if (deleted)
        {
            searchIndex.Invalidate();
        }

        return deleted ? Results.NoContent() : Results.NotFound();
    }
    catch (InvalidOperationException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
        return Results.Problem(exception.Message, statusCode: StatusCodes.Status500InternalServerError);
    }
}).RequireAuthorization("Admin");

app.MapPost("/api/songs/{id:guid}/playback", async (
    Guid id,
    ClaimsPrincipal user,
    MusicDbContext database,
    PlaybackTokenService playbackTokens,
    HttpContext context,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (song is null || !File.Exists(song.FilePath))
    {
        return Results.NotFound();
    }

    var features = await database.SongFeatures
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.SongId == id, cancellationToken);
    var (token, response) = playbackTokens.CreateTicket(userId.Value, id);
    response = response with
    {
        GainDb = LoudnessNormalizer.GainDb(features?.IntegratedLoudness, features?.Peak)
    };
    context.Response.Cookies.Append(
        PlaybackTokenService.CookieName(id),
        token,
        new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            // Scope the ticket to both /stream and /artwork for this song.
            Path = $"/api/songs/{id}",
            Expires = response.ExpiresAt,
            IsEssential = true
        });
    return Results.Ok(response);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/songs/{id:guid}/stream", async (
    Guid id,
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    if (!Guid.TryParse(user.FindFirst("song_id")?.Value, out var ticketSongId)
        || ticketSongId != id)
    {
        return Results.Forbid();
    }

    var song = await database.Songs
        .AsNoTracking()
        .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
    if (song is null || !File.Exists(song.FilePath))
    {
        return Results.NotFound();
    }

    return ServeSharedReadFile(
        song.FilePath,
        AudioContentType(song.Format),
        fileDownloadName: null,
        enableRangeProcessing: true);
}).RequireAuthorization("MediaStream");

app.MapGet("/api/songs/liked", async (
    int? page,
    int? pageSize,
    string? q,
    string? sort,
    string? direction,
    string? artist,
    string? album,
    ClaimsPrincipal user,
    UserLibraryService library,
    LibraryQueryService query,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }
    var paged = page is not null
        || pageSize is not null
        || !string.IsNullOrWhiteSpace(q)
        || !string.IsNullOrWhiteSpace(sort)
        || !string.IsNullOrWhiteSpace(direction)
        || !string.IsNullOrWhiteSpace(artist)
        || !string.IsNullOrWhiteSpace(album);
    if (paged)
    {
        return Results.Ok(await query.QueryLikedAsync(
            userId.Value,
            new LibrarySongsQuery(q, sort, direction, page ?? 1, pageSize ?? 100, artist, album),
            cancellationToken));
    }
    return Results.Ok(await library.GetLikedSongsAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapPut("/api/songs/{id:guid}/like", async (
    Guid id,
    ClaimsPrincipal user,
    UserLibraryService library,
    LibrarySearchIndex searchIndex,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var liked = await library.LikeSongAsync(userId.Value, id, cancellationToken);
    if (liked)
    {
        searchIndex.InvalidateUser(userId.Value);
    }

    return liked ? Results.NoContent() : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/songs/{id:guid}/like", async (
    Guid id,
    ClaimsPrincipal user,
    UserLibraryService library,
    LibrarySearchIndex searchIndex,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    await library.UnlikeSongAsync(userId.Value, id, cancellationToken);
    searchIndex.InvalidateUser(userId.Value);
    return Results.NoContent();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/ratings", async (
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    return userId is null
        ? Results.Unauthorized()
        : Results.Ok(await library.GetRatingsAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapPut("/api/songs/{id:guid}/rating", async (
    Guid id,
    RateSongRequest request,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    if (request.Rating is < 1 or > 5)
    {
        return Results.BadRequest(new { error = "A rating must be between 1 and 5." });
    }

    return await library.RateSongAsync(userId.Value, id, request.Rating, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/songs/{id:guid}/rating", async (
    Guid id,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    await library.ClearRatingAsync(userId.Value, id, cancellationToken);
    return Results.NoContent();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/smart-playlists", async (
    ClaimsPrincipal user,
    SmartPlaylistService smartPlaylists,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    return userId is null
        ? Results.Unauthorized()
        : Results.Ok(await smartPlaylists.GetSummariesAsync(userId.Value, null, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapGet("/api/smart-playlists/{id}", async (
    string id,
    ClaimsPrincipal user,
    SmartPlaylistService smartPlaylists,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var playlist = await smartPlaylists.GetAsync(userId.Value, id, null, cancellationToken);
    return playlist is null ? Results.NotFound() : Results.Ok(playlist);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/smart-playlists", async (
    UserSmartPlaylistRequest request,
    ClaimsPrincipal user,
    SmartPlaylistService smartPlaylists,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var playlist = await smartPlaylists.CreateAsync(userId.Value, request, cancellationToken);
    return playlist is null
        ? Results.BadRequest(new { error = "Give the smart playlist a name." })
        : Results.Ok(playlist);
}).RequireAuthorization("UserAccess");

app.MapPut("/api/smart-playlists/{id:guid}", async (
    Guid id,
    UserSmartPlaylistRequest request,
    ClaimsPrincipal user,
    SmartPlaylistService smartPlaylists,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var playlist = await smartPlaylists.UpdateAsync(userId.Value, id, request, cancellationToken);
    return playlist is null
        ? Results.NotFound(new { error = "That smart playlist no longer exists." })
        : Results.Ok(playlist);
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/smart-playlists/{id:guid}", async (
    Guid id,
    ClaimsPrincipal user,
    SmartPlaylistService smartPlaylists,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await smartPlaylists.DeleteAsync(userId.Value, id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/recap", async (
    int? year,
    ClaimsPrincipal user,
    RecapService recap,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var selectedYear = year ?? DateTimeOffset.UtcNow.Year;
    if (selectedYear is < 2000 or > 2100)
    {
        return Results.BadRequest(new { error = "The year is out of range." });
    }

    return Results.Ok(await recap.GetAsync(userId.Value, selectedYear, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapGet("/api/playlists", async (
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    return userId is null
        ? Results.Unauthorized()
        : Results.Ok(await library.GetPlaylistsAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapPost("/api/playlists", async (
    CreatePlaylistRequest request,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        var playlist = await library.CreatePlaylistAsync(userId.Value, request, cancellationToken);
        return Results.Created($"/api/playlists/{playlist.Id:D}", playlist);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("UserAccess");

app.MapGet("/api/playlists/{id:guid}", async (
    Guid id,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var playlist = await library.GetPlaylistAsync(userId.Value, id, cancellationToken);
    return playlist is null ? Results.NotFound() : Results.Ok(playlist);
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/playlists/{id:guid}", async (
    Guid id,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await library.DeletePlaylistAsync(userId.Value, id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapPut("/api/playlists/{id:guid}/songs/{songId:guid}", async (
    Guid id,
    Guid songId,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken,
    bool allowDuplicate = false) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var result = await library.AddSongAsync(
        userId.Value,
        id,
        songId,
        allowDuplicate,
        cancellationToken);
    return result switch
    {
        PlaylistSongResult.NotFound => Results.NotFound(),
        PlaylistSongResult.AlreadyPresent => Results.Conflict(new
        {
            error = "This song is already in the playlist.",
            code = "duplicate_playlist_song"
        }),
        _ => Results.NoContent()
    };
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/playlists/{id:guid}/songs/{songId:guid}", async (
    Guid id,
    Guid songId,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await library.RemoveSongAsync(userId.Value, id, songId, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/playlists/{id:guid}/members", async (
    Guid id,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var members = await library.GetMembersAsync(userId.Value, id, cancellationToken);
    return members is null
        ? Results.NotFound(new { error = "This playlist is not in your library." })
        : Results.Ok(members);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/playlists/{id:guid}/members", async (
    Guid id,
    AddPlaylistMemberRequest? request,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        var result = await library.AddMemberAsync(
            userId.Value,
            id,
            request?.Username,
            cancellationToken);
        return result switch
        {
            PlaylistMemberResult.PlaylistNotFound => Results.NotFound(
                new { error = "Only the person who created a playlist can invite people to it." }),
            PlaylistMemberResult.UserNotFound => Results.NotFound(
                new { error = $"No account named \"{request?.Username}\" exists on this server." }),
            PlaylistMemberResult.OwnerCannotBeAdded => Results.BadRequest(
                new { error = "You already own this playlist." }),
            PlaylistMemberResult.AlreadyMember => Results.Conflict(
                new { error = "That person is already in this playlist." }),
            _ => Results.NoContent()
        };
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/playlists/{id:guid}/members/{memberId:guid}", async (
    Guid id,
    Guid memberId,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await library.RemoveMemberAsync(userId.Value, id, memberId, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound(new { error = "That person is not in this playlist." });
}).RequireAuthorization("UserAccess");

app.MapPut("/api/playlists/{id:guid}/visibility", async (
    Guid id,
    UpdatePlaylistVisibilityRequest? request,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null || request is null)
    {
        return Results.Unauthorized();
    }

    return await library.SetVisibilityAsync(userId.Value, id, request.IsPublic, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound(new { error = "Only the owner can change a playlist's visibility." });
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/playlists/{id:guid}/membership", async (
    Guid id,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await library.LeavePlaylistAsync(userId.Value, id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound(new { error = "You are not a member of this playlist." });
}).RequireAuthorization("UserAccess");

const long maxPlaylistCoverBytes = 2 * 1024 * 1024;
var allowedPlaylistCoverTypes = new[] { "image/png", "image/jpeg", "image/webp", "image/gif" };

app.MapPut("/api/playlists/{id:guid}/cover", async (
    Guid id,
    HttpRequest request,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    if (!request.HasFormContentType)
    {
        return Results.BadRequest(new { error = "Upload an image file." });
    }

    var form = await request.ReadFormAsync(cancellationToken);
    var file = form.Files.Count > 0 ? form.Files[0] : null;
    if (file is null || file.Length == 0)
    {
        return Results.BadRequest(new { error = "Choose an image file." });
    }

    if (file.Length > maxPlaylistCoverBytes)
    {
        return Results.BadRequest(new { error = "The image must be 2 MB or smaller." });
    }

    var contentType = (file.ContentType ?? string.Empty).ToLowerInvariant();
    if (!allowedPlaylistCoverTypes.Contains(contentType))
    {
        return Results.BadRequest(new { error = "Use a PNG, JPEG, WebP, or GIF image." });
    }

    using var buffer = new MemoryStream();
    await file.CopyToAsync(buffer, cancellationToken);
    var data = buffer.ToArray();
    if (!MediaSignatures.ImageMatches(contentType, data))
    {
        return Results.BadRequest(new { error = "The uploaded file is not a valid image." });
    }

    var updated = await library.SetPlaylistCoverAsync(
        userId.Value,
        id,
        contentType,
        data,
        cancellationToken);
    return updated ? Results.NoContent() : Results.NotFound();
})
.RequireAuthorization("UserAccess")
.RequireRateLimiting("media")
.WithMetadata(new RequestSizeLimitAttribute(3_000_000));

app.MapDelete("/api/playlists/{id:guid}/cover", async (
    Guid id,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await library.ClearPlaylistCoverAsync(userId.Value, id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/playlists/{id:guid}/cover", async (
    Guid id,
    ClaimsPrincipal user,
    HttpContext context,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var cover = await library.GetPlaylistCoverAsync(userId.Value, id, cancellationToken);
    return cover is null
        ? MissingImage(context)
        : CachedImage(cover.Value.Data, cover.Value.ContentType, context);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/collections/covers", async (
    ClaimsPrincipal user,
    HttpContext context,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    // The client keys its image cache by these timestamps, so a proxy or the
    // browser must not serve a stale answer after a cover changes.
    context.Response.Headers.CacheControl = "no-store";
    var state = await library.GetCollectionCoverStateAsync(userId.Value, cancellationToken);
    return Results.Ok(new CollectionCoverState(
        state.Library,
        state.LibraryUpdatedAt,
        state.Liked,
        state.LikedUpdatedAt));
}).RequireAuthorization("UserAccess");

// The library is shared by the whole server, so only an administrator can
// change its cover. Every listener can still see it.
app.MapPut("/api/collections/library/cover", async (
    HttpRequest request,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var (error, contentType, data) = await ReadCollectionCoverAsync(request, cancellationToken);
    if (error is not null)
    {
        return error;
    }

    await library.SetCollectionCoverAsync(
        UserLibraryService.LibraryCoverScope,
        Guid.Empty,
        contentType,
        data,
        cancellationToken);
    return Results.NoContent();
})
.RequireAuthorization("Admin")
.RequireRateLimiting("media")
.WithMetadata(new RequestSizeLimitAttribute(3_000_000));

app.MapDelete("/api/collections/library/cover", async (
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    await library.ClearCollectionCoverAsync(
        UserLibraryService.LibraryCoverScope,
        Guid.Empty,
        cancellationToken);
    return Results.NoContent();
}).RequireAuthorization("Admin");

app.MapGet("/api/collections/library/cover", async (
    HttpContext context,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var cover = await library.GetCollectionCoverAsync(
        UserLibraryService.LibraryCoverScope,
        Guid.Empty,
        cancellationToken);
    return cover is null
        ? MissingImage(context)
        : CachedImage(cover.Value.Data, cover.Value.ContentType, context);
}).RequireAuthorization("UserAccess");

// Each listener has their own liked collection and its own cover.
app.MapPut("/api/collections/liked/cover", async (
    HttpRequest request,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var (error, contentType, data) = await ReadCollectionCoverAsync(request, cancellationToken);
    if (error is not null)
    {
        return error;
    }

    await library.SetCollectionCoverAsync(
        UserLibraryService.LikedCoverScope,
        userId.Value,
        contentType,
        data,
        cancellationToken);
    return Results.NoContent();
})
.RequireAuthorization("UserAccess")
.RequireRateLimiting("media")
.WithMetadata(new RequestSizeLimitAttribute(3_000_000));

app.MapDelete("/api/collections/liked/cover", async (
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    await library.ClearCollectionCoverAsync(
        UserLibraryService.LikedCoverScope,
        userId.Value,
        cancellationToken);
    return Results.NoContent();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/collections/liked/cover", async (
    ClaimsPrincipal user,
    HttpContext context,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var cover = await library.GetCollectionCoverAsync(
        UserLibraryService.LikedCoverScope,
        userId.Value,
        cancellationToken);
    return cover is null
        ? MissingImage(context)
        : CachedImage(cover.Value.Data, cover.Value.ContentType, context);
}).RequireAuthorization("UserAccess");

async Task<(IResult? Error, string ContentType, byte[] Data)> ReadCollectionCoverAsync(
    HttpRequest request,
    CancellationToken cancellationToken)
{
    if (!request.HasFormContentType)
    {
        return (Results.BadRequest(new { error = "Upload an image file." }), string.Empty, []);
    }

    var form = await request.ReadFormAsync(cancellationToken);
    var file = form.Files.Count > 0 ? form.Files[0] : null;
    if (file is null || file.Length == 0)
    {
        return (Results.BadRequest(new { error = "Choose an image file." }), string.Empty, []);
    }

    if (file.Length > maxPlaylistCoverBytes)
    {
        return (Results.BadRequest(new { error = "The image must be 2 MB or smaller." }), string.Empty, []);
    }

    var contentType = (file.ContentType ?? string.Empty).ToLowerInvariant();
    if (!allowedPlaylistCoverTypes.Contains(contentType))
    {
        return (Results.BadRequest(new { error = "Use a PNG, JPEG, WebP, or GIF image." }), string.Empty, []);
    }

    using var buffer = new MemoryStream();
    await file.CopyToAsync(buffer, cancellationToken);
    var data = buffer.ToArray();
    if (!MediaSignatures.ImageMatches(contentType, data))
    {
        return (Results.BadRequest(new { error = "The uploaded file is not a valid image." }), string.Empty, []);
    }

    return (null, contentType, data);
}

app.MapPost("/api/parties", async (
    HttpRequest request,
    ClaimsPrincipal user,
    MusicDbContext database,
    PartyService parties,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var account = await database.Users
        .AsNoTracking()
        .SingleOrDefaultAsync(candidate => candidate.Id == userId.Value, cancellationToken);
    var clientId = PresenceTracker.NormalizeClientId(
        request.Headers["X-Jesty-Party-Client"].ToString());
    return account is null
        ? Results.Unauthorized()
        : Results.Ok(parties.Create(
            account.Id,
            account.Username,
            account.AvatarData != null,
            clientId));
}).RequireAuthorization("UserAccess").RequireRateLimiting("party");

app.MapGet("/api/parties/current", (HttpRequest request, ClaimsPrincipal user, PartyService parties) =>
{
    var userId = user.GetUserId();
    var clientId = PresenceTracker.NormalizeClientId(
        request.Headers["X-Jesty-Party-Client"].ToString());
    return userId is null
        ? Results.Unauthorized()
        : Results.Ok(parties.GetCurrent(userId.Value, clientId));
}).RequireAuthorization("UserAccess");

app.MapPost("/api/parties/join", async (
    PartyJoinRequest request,
    ClaimsPrincipal user,
    MusicDbContext database,
    PartyService parties,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var code = (request.Code ?? string.Empty).Trim();
    if (code.Length is < 4 or > 12)
    {
        return Results.BadRequest(new { error = "Enter the party code." });
    }

    var account = await database.Users
        .AsNoTracking()
        .SingleOrDefaultAsync(candidate => candidate.Id == userId.Value, cancellationToken);
    if (account is null)
    {
        return Results.Unauthorized();
    }

    var party = parties.Join(
        code,
        account.Id,
        account.Username,
        account.AvatarData != null,
        out var error);
    return party is null ? Results.BadRequest(new { error }) : Results.Ok(party);
}).RequireAuthorization("UserAccess").RequireRateLimiting("party");

app.MapGet("/api/parties/{id:guid}", (
    Guid id,
    HttpRequest request,
    ClaimsPrincipal user,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var clientId = PresenceTracker.NormalizeClientId(
        request.Headers["X-Jesty-Party-Client"].ToString());
    var party = parties.Get(id, userId.Value, clientId);
    return party is null ? Results.NotFound() : Results.Ok(party);
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/parties/{id:guid}", (
    Guid id,
    HttpRequest request,
    ClaimsPrincipal user,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var clientId = PresenceTracker.NormalizeClientId(
        request.Headers["X-Jesty-Party-Client"].ToString());
    parties.Leave(id, userId.Value, clientId);
    return Results.NoContent();
}).RequireAuthorization("UserAccess");

app.MapPut("/api/parties/{id:guid}/state", (
    Guid id,
    PartyPlaybackUpdate update,
    HttpRequest request,
    ClaimsPrincipal user,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var clientId = PresenceTracker.NormalizeClientId(
        request.Headers["X-Jesty-Party-Client"].ToString());
    var party = parties.UpdateState(id, userId.Value, clientId, update, out var error);
    if (party is null)
    {
        // A party that expired or went away with a server restart is a 404, so a
        // host client stops publishing instead of retrying forever.
        return error == PartyService.GoneMessage
            ? Results.NotFound(new { error })
            : Results.BadRequest(new { error });
    }
    return Results.Ok(party);
}).RequireAuthorization("UserAccess");

app.MapPut("/api/parties/{id:guid}/host-only-audio", (
    Guid id,
    PartyHostOnlyAudioUpdate update,
    HttpRequest request,
    ClaimsPrincipal user,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var clientId = PresenceTracker.NormalizeClientId(
        request.Headers["X-Jesty-Party-Client"].ToString());
    var party = parties.SetHostOnlyAudio(id, userId.Value, clientId, update.Enabled, out var error);
    if (party is null)
    {
        return error == PartyService.GoneMessage
            ? Results.NotFound(new { error })
            : Results.BadRequest(new { error });
    }
    return Results.Ok(party);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/parties/{id:guid}/requests", (
    Guid id,
    PartySongRequestInput request,
    ClaimsPrincipal user,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var mode = (request.Mode ?? string.Empty).Trim().ToLowerInvariant();
    var party = parties.RequestSong(id, userId.Value, request.SongId, mode, out var error);
    return party is null ? Results.BadRequest(new { error }) : Results.Ok(party);
}).RequireAuthorization("UserAccess").RequireRateLimiting("party");

app.MapPost("/api/parties/{id:guid}/requests/{requestId:guid}/ack", (
    Guid id,
    Guid requestId,
    HttpRequest request,
    ClaimsPrincipal user,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var clientId = PresenceTracker.NormalizeClientId(
        request.Headers["X-Jesty-Party-Client"].ToString());
    var party = parties.Acknowledge(id, userId.Value, clientId, requestId, out var error);
    return party is null ? Results.BadRequest(new { error }) : Results.Ok(party);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/parties/{id:guid}/commands", (
    Guid id,
    PartyCommandInput input,
    ClaimsPrincipal user,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var party = parties.RequestCommand(id, userId.Value, input, out var error);
    return party is null ? Results.BadRequest(new { error }) : Results.Ok(party);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/parties/{id:guid}/commands/{commandId:guid}/ack", (
    Guid id,
    Guid commandId,
    HttpRequest request,
    ClaimsPrincipal user,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var clientId = PresenceTracker.NormalizeClientId(
        request.Headers["X-Jesty-Party-Client"].ToString());
    var party = parties.AcknowledgeCommand(id, userId.Value, clientId, commandId, out var error);
    return party is null ? Results.BadRequest(new { error }) : Results.Ok(party);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/users/search", async (
    string? q,
    UserProfileService profiles,
    CancellationToken cancellationToken) =>
{
    var query = (q ?? string.Empty).Trim();
    if (query.Length < 2)
    {
        return Results.Ok(Array.Empty<UserSearchResult>());
    }
    if (query.Length > 64)
    {
        query = query[..64];
    }

    return Results.Ok(await profiles.SearchAsync(query, cancellationToken: cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapGet("/api/users/{userId:guid}/profile", async (
    Guid userId,
    ClaimsPrincipal user,
    UserProfileService profiles,
    CancellationToken cancellationToken) =>
{
    var viewerId = user.GetUserId();
    var profile = await profiles.GetAsync(userId, cancellationToken, viewerId);
    return profile is null ? Results.NotFound() : Results.Ok(profile);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/messages/threads", async (
    ClaimsPrincipal user,
    MessagingService messages,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return Results.Ok(await messages.GetThreadsAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapGet("/api/messages", async (
    Guid? withUserId,
    DateTimeOffset? before,
    int? limit,
    ClaimsPrincipal user,
    MessagingService messages,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }
    if (withUserId is null)
    {
        return Results.BadRequest(new { error = "Choose a conversation." });
    }

    var conversation = await messages.GetConversationAsync(
        userId.Value, withUserId.Value, before, limit ?? 50, cancellationToken);
    return conversation is null ? Results.NotFound() : Results.Ok(conversation);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/messages", async (
    SendMessageRequest request,
    ClaimsPrincipal user,
    MessagingService messages,
    MusicDbContext database,
    IPushSender push,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var message = await messages.SendAsync(userId.Value, request, cancellationToken);
    if (message is null)
    {
        return Results.BadRequest(new { error = "Choose a friend and a song, artist, album or message." });
    }

    // A short APNs alert so the recipient sees a new card; a tapped push opens the
    // chat with the sender. Without an APNs key this is skipped and the badge still
    // updates in the app.
    if (push.IsConfigured)
    {
        var devices = await database.PushDevices
            .Where(device => device.UserId == request.RecipientUserId)
            .ToListAsync(cancellationToken);
        if (devices.Count > 0)
        {
            var data = new Dictionary<string, string>
            {
                ["kind"] = "message",
                ["userId"] = message.Sender.UserId.ToString(),
                ["username"] = message.Sender.Username
            };
            var preview = message.Kind switch
            {
                "song" => $"🎵 {message.Song?.Title ?? "A song"}",
                "album" => $"💿 {message.Album ?? "An album"}",
                "artist" => $"🎤 {message.Artist ?? "An artist"}",
                "playlist" => $"📃 {message.PlaylistName ?? "A playlist"}",
                _ => message.Text ?? "Sent you a message"
            };
            foreach (var device in devices)
            {
                var result = await push.SendAsync(
                    device.Token, message.Sender.Username, preview, data, cancellationToken);
                if (result == PushSendResult.InvalidToken)
                {
                    database.PushDevices.Remove(device);
                }
            }
            await database.SaveChangesAsync(cancellationToken);
        }
    }

    return Results.Ok(message);
}).RequireAuthorization("UserAccess").RequireRateLimiting("messages");

app.MapPost("/api/messages/read", async (
    MarkMessagesReadRequest request,
    ClaimsPrincipal user,
    MessagingService messages,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    await messages.MarkReadAsync(userId.Value, request.WithUserId, cancellationToken);
    return Results.NoContent();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/messages/unread", async (
    ClaimsPrincipal user,
    MessagingService messages,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var count = await messages.GetUnreadCountAsync(userId.Value, cancellationToken);
    return Results.Ok(new MessageUnreadCount(count));
}).RequireAuthorization("UserAccess");

// A playlist shared in a message can be opened and copied by the two accounts in
// that conversation, even when the playlist is private.
app.MapGet("/api/messages/{messageId:guid}/playlist", async (
    Guid messageId,
    ClaimsPrincipal user,
    MessagingService messages,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var reference = await messages.GetSharedPlaylistReferenceAsync(
        messageId, userId.Value, cancellationToken);
    if (reference is null)
    {
        return Results.NotFound();
    }

    var details = await library.GetPlaylistAsSharedAsync(
        reference.Value.OwnerId,
        reference.Value.PlaylistId,
        userId.Value,
        cancellationToken);
    return details is null ? Results.NotFound() : Results.Ok(details);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/messages/{messageId:guid}/playlist/copy", async (
    Guid messageId,
    ClaimsPrincipal user,
    MessagingService messages,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var reference = await messages.GetSharedPlaylistReferenceAsync(
        messageId, userId.Value, cancellationToken);
    if (reference is null)
    {
        return Results.NotFound();
    }

    try
    {
        var copy = await library.CopyPlaylistAsync(
            userId.Value,
            reference.Value.OwnerId,
            reference.Value.PlaylistId,
            null,
            cancellationToken,
            allowPrivate: true);
        return copy is null ? Results.NotFound() : Results.Ok(copy);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("UserAccess");

// The playlist's own cover, readable by the two accounts in the conversation even
// when the playlist is private. Falls back to a 404 so the client can show the
// first track's artwork instead.
app.MapGet("/api/messages/{messageId:guid}/playlist/cover", async (
    Guid messageId,
    ClaimsPrincipal user,
    HttpContext context,
    MessagingService messages,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var reference = await messages.GetSharedPlaylistReferenceAsync(
        messageId, userId.Value, cancellationToken);
    if (reference is null)
    {
        return Results.NotFound();
    }

    var cover = await library.GetSharedPlaylistCoverAsync(
        reference.Value.OwnerId, reference.Value.PlaylistId, cancellationToken);
    return cover is null
        ? MissingImage(context)
        : CachedImage(cover.Value.Data, cover.Value.ContentType, context);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/users/{userId:guid}/playlists/{playlistId:guid}", async (
    Guid userId,
    Guid playlistId,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var playlist = await library.GetPlaylistForOwnerAsync(userId, playlistId, cancellationToken);
    return playlist is null ? Results.NotFound() : Results.Ok(playlist);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/users/{userId:guid}/playlists/{playlistId:guid}/cover", async (
    Guid userId,
    Guid playlistId,
    HttpContext context,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var cover = await library.GetPlaylistCoverForOwnerAsync(userId, playlistId, cancellationToken);
    return cover is null
        ? MissingImage(context)
        : CachedImage(cover.Value.Data, cover.Value.ContentType, context);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/users/{userId:guid}/playlists/{playlistId:guid}/copy", async (
    Guid userId,
    Guid playlistId,
    CopyPlaylistRequest? request,
    ClaimsPrincipal user,
    UserLibraryService library,
    CancellationToken cancellationToken) =>
{
    var requesterId = user.GetUserId();
    if (requesterId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        var copy = await library.CopyPlaylistAsync(
            requesterId.Value,
            userId,
            playlistId,
            request?.Name,
            cancellationToken);
        return copy is null
            ? Results.NotFound(new { error = "That playlist could not be found." })
            : Results.Created($"/api/playlists/{copy.Id:D}", copy);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("UserAccess");

app.MapPost("/api/songs/scan", async (
    LocalMusicScanner scanner,
    MusicDbContext database,
    SongFileOrganizer organizer,
    AudioAnalysisService analysis,
    GenreLookupService genres,
    LibrarySearchIndex searchIndex,
    CancellationToken cancellationToken,
    bool? ifCountChanged = null) =>
{
    // Hold the same gate the uploader uses so a scan cannot run over a half-written
    // file, and two scans cannot race the same paths.
    await LibrarySync.Gate.WaitAsync(cancellationToken);
    try
    {
        var result = ifCountChanged is true
            ? await scanner.ScanIfCountChangedAsync(cancellationToken)
            : await scanner.ScanAsync(cancellationToken);
        // A full rescan also files the tracks that already have an album name but
        // still sit loose in the library root. The routine count check skips it so
        // opening the app does not walk each file's folder.
        if (ifCountChanged is not true)
        {
            var loose = await database.Songs.ToListAsync(cancellationToken);
            var filed = organizer.FileLooseSongs(loose);
            if (filed.Count > 0)
            {
                try
                {
                    await database.SaveChangesAsync(cancellationToken);
                }
                catch
                {
                    // The row still names the old path, so put the files back.
                    foreach (var moved in filed)
                    {
                        organizer.MoveBack(moved.Song, moved.OriginalPath);
                    }

                    throw;
                }
            }
        }
        // Whatever ran the scan (admin button, opening a client, background
        // watcher or server sync), new or changed tracks get the same follow-up
        // jobs as an upload instead of waiting for another scan to notice.
        searchIndex.Invalidate();
        LibraryScanFollowUp.Request(result, analysis, genres);
        return Results.Ok(result);
    }
    finally
    {
        LibrarySync.Gate.Release();
    }
}).RequireAuthorization("Admin");

// Admin-only: runs the offline feature extractor and imports its JSON output.
app.MapGet("/api/library/analysis", (AudioAnalysisService analysis) =>
{
    return Results.Ok(analysis.GetCurrent());
}).RequireAuthorization("Admin");

app.MapPost("/api/library/analysis", (
    AudioAnalysisService analysis) =>
{
    if (!analysis.TryStart(out var status, out var error))
    {
        return Results.Conflict(new { error, status });
    }

    return Results.Accepted("/api/library/analysis", status);
}).RequireAuthorization("Admin");

app.MapPost("/api/library/analysis/cancel", (AudioAnalysisService analysis) =>
{
    if (!analysis.TryCancel(out var status, out var error))
    {
        return Results.Conflict(new { error, status });
    }

    return Results.Ok(status);
}).RequireAuthorization("Admin");

app.MapGet("/api/library/genres", (GenreLookupService genres) =>
{
    return Results.Ok(genres.GetCurrent());
}).RequireAuthorization("Admin");

// Read-only progress for every listener: the import button is blocked while
// metadata is being filled in, so a regular user needs to see that before
// uploading instead of getting a 409 after the whole file is sent.
app.MapGet("/api/library/status", (AudioAnalysisService analysis, GenreLookupService genres) =>
{
    return Results.Ok(new
    {
        analysis = analysis.GetCurrent(),
        genres = genres.GetCurrent()
    });
}).RequireAuthorization("UserAccess");

app.MapPost("/api/library/genres", (
    GenreLookupService genres) =>
{
    if (!genres.TryStart(out var status, out var error))
    {
        return Results.Conflict(new { error, status });
    }

    return Results.Accepted("/api/library/genres", status);
}).RequireAuthorization("Admin");

app.MapPost("/api/songs/import", async (
    HttpRequest request,
    LocalMusicImporter importer,
    GenreLookupService genres,
    LibrarySearchIndex searchIndex,
    CancellationToken cancellationToken) =>
{
    // Importing while the metadata job walks the library would queue another run
    // over the same songs; the client shows the same rule and keeps the button off.
    if (genres.GetCurrent() is { Running: true })
    {
        return Results.Conflict(new
        {
            error = "Library metadata is being filled in. Wait for it to finish, then import."
        });
    }
    if (!request.HasFormContentType)
    {
        return Results.BadRequest(new { error = "Upload audio files using multipart form data." });
    }

    var form = await request.ReadFormAsync(cancellationToken);
    if (form.Files.Count == 0)
    {
        return Results.BadRequest(new { error = "Choose at least one audio file." });
    }

    var uploads = form.Files
        .Select(file => new LocalAudioUpload(file.FileName, file.Length, file.OpenReadStream()))
        .ToArray();
    try
    {
        var imported = await importer.ImportAsync(uploads, cancellationToken);
        searchIndex.Invalidate();
        return Results.Ok(imported);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    finally
    {
        foreach (var upload in uploads)
        {
            await upload.Content.DisposeAsync();
        }
    }
})
.RequireAuthorization("UserAccess")
.RequireRateLimiting("upload")
.WithMetadata(
    new RequestSizeLimitAttribute(250_000_000),
    new RequestFormLimitsAttribute { MultipartBodyLengthLimit = 250_000_000 });

app.MapPut("/api/songs/{id:guid}", async (
    Guid id,
    UpdateSongRequest request,
    SongEditor editor,
    LibrarySearchIndex searchIndex,
    CancellationToken cancellationToken) =>
{
    try
    {
        var song = await editor.UpdateAsync(id, request, cancellationToken);
        if (song is not null)
        {
            searchIndex.Invalidate();
        }

        return song is null ? Results.NotFound() : Results.Ok(song);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("Admin");

app.MapPost("/api/songs/{id:guid}/played", async (
    Guid id,
    HttpRequest request,
    ClaimsPrincipal user,
    RecommendationService recommendations,
    LibrarySearchIndex searchIndex,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    // The body is optional: a client that only counts the play still works.
    PlayStartRequest? context = null;
    if (request.HasJsonContentType() && request.ContentLength is > 0)
    {
        context = await request.ReadFromJsonAsync<PlayStartRequest>(cancellationToken);
    }

    var recorded = await recommendations.RecordPlayAsync(userId.Value, id, context, cancellationToken);
    if (recorded)
    {
        searchIndex.InvalidateUser(userId.Value);
    }

    return recorded ? Results.NoContent() : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapPost("/api/songs/{id:guid}/listened", async (
    Guid id,
    PlayResultRequest result,
    ClaimsPrincipal user,
    RecommendationService recommendations,
    LibrarySearchIndex searchIndex,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var recorded = await recommendations.RecordResultAsync(userId.Value, id, result, cancellationToken);
    if (recorded)
    {
        searchIndex.InvalidateUser(userId.Value);
    }

    return recorded ? Results.NoContent() : Results.NotFound();
}).RequireAuthorization("UserAccess");

app.MapGet("/api/home", async (
    string? preset,
    double? familiarity,
    bool? hideRecent,
    bool? likedArtistsOnly,
    string? genre,
    int? yearFrom,
    int? yearTo,
    double? energy,
    double? valence,
    string? origin,
    string? refresh,
    ClaimsPrincipal user,
    RecommendationService recommendations,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var filters = new RecommendationFilters(
        preset,
        familiarity,
        hideRecent ?? false,
        likedArtistsOnly ?? false,
        genre,
        yearFrom,
        yearTo,
        energy,
        valence,
        origin);
    return Results.Ok(await recommendations.GetHomeAsync(
        userId.Value, filters, cancellationToken, refresh));
}).RequireAuthorization("UserAccess");

// Keeps playback going when a queue runs out. Reads only, so it skips the tight
// auth policy; the song ids in the body come from the client's own queue.
app.MapPost("/api/recommendations", async (
    RadioRequest request,
    ClaimsPrincipal user,
    RecommendationService recommendations,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return Results.Ok(await recommendations.GetRadioAsync(
        userId.Value,
        request.Exclude,
        request.Count,
        request.Filters,
        request.SeedSongId,
        request.StationStartedAt,
        cancellationToken));
}).RequireAuthorization("UserAccess");

// Direct "more like this song" list. It uses only the seed's content, so a
// familiar track and one the listener has never played are ranked the same way,
// while blocked artists and "Not for me" reactions still stay hidden.
app.MapGet("/api/songs/{id:guid}/similar", async (
    Guid id,
    int? count,
    string? exclude,
    ClaimsPrincipal user,
    RecommendationService recommendations,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    // A radio tail asks for more similar tracks after the first page; the ids
    // already queued are skipped before ranking so the tuner does not stop at 50.
    var excluded = string.IsNullOrWhiteSpace(exclude)
        ? null
        : exclude
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => Guid.TryParse(value, out var parsed) ? parsed : (Guid?)null)
            .Where(value => value is not null)
            .Select(value => value!.Value)
            .ToHashSet();

    return Results.Ok(await recommendations.GetSimilarAsync(
        userId.Value,
        id,
        count ?? 20,
        cancellationToken,
        excluded));
}).RequireAuthorization("UserAccess");

// Explicit "more like this" / "not for me" reactions. They persist so the next
// Home and radio loads can use them, and they are part of the online evaluation.
app.MapPost("/api/recommendations/feedback", async (
    RecommendationFeedbackRequest request,
    ClaimsPrincipal user,
    RecommendationService recommendations,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await recommendations.RecordFeedbackAsync(
        userId.Value,
        request.SongId,
        request.Kind,
        cancellationToken)
        ? Results.NoContent()
        : Results.BadRequest(new
        {
            error = "Kind must be 'more' or 'less' and the song must exist."
        });
}).RequireAuthorization("UserAccess");

// Artists a listener never wants recommended again. Blocking one removes every
// track they are credited on from the Home shelf and the radio.
app.MapGet("/api/recommendations/blocked-artists", async (
    ClaimsPrincipal user,
    RecommendationService recommendations,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return Results.Ok(await recommendations.GetBlockedArtistsAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapPost("/api/recommendations/blocked-artists", async (
    BlockArtistRequest request,
    ClaimsPrincipal user,
    RecommendationService recommendations,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await recommendations.BlockArtistAsync(userId.Value, request.Artist, cancellationToken)
        ? Results.NoContent()
        : Results.BadRequest(new { error = "Choose an artist to block." });
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/recommendations/blocked-artists", async (
    [FromQuery] string? artist,
    ClaimsPrincipal user,
    RecommendationService recommendations,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return await recommendations.UnblockArtistAsync(userId.Value, artist, cancellationToken)
        ? Results.NoContent()
        : Results.BadRequest(new { error = "Choose an artist to unblock." });
}).RequireAuthorization("UserAccess");

// New albums by the artists on this listener's history, looked up on Deezer and
// cached per artist. It is informational: nothing is imported by the server.
app.MapGet("/api/notifications/releases", async (
    ClaimsPrincipal user,
    ReleaseNotificationService releases,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return Results.Ok(await releases.GetForUserAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

// The "seen" marker behind the bell is shared by every device, so clearing the
// badge on the phone also clears it on the web and desktop.
app.MapGet("/api/notifications/releases/seen", async (
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var state = await database.ReleaseNotificationStates
        .AsNoTracking()
        .FirstOrDefaultAsync(row => row.UserId == userId.Value, cancellationToken);
    return Results.Ok(new ReleaseSeenState(state?.LastSeenReleaseDate));
}).RequireAuthorization("UserAccess");

app.MapPost("/api/notifications/releases/seen", async (
    MarkReleasesSeenRequest? request,
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var today = DateOnly.FromDateTime(DateTime.UtcNow);
    // Trust a client date only within a day of the server's, so a wrong clock
    // cannot mark everything read (or keep it unread) forever.
    var requested = request?.Date;
    var date = requested is { } value
        && value >= today.AddDays(-1)
        && value <= today.AddDays(1)
            ? value
            : today;

    var state = await database.ReleaseNotificationStates
        .FirstOrDefaultAsync(row => row.UserId == userId.Value, cancellationToken);
    if (state is null)
    {
        var created = new ReleaseNotificationState
        {
            UserId = userId.Value,
            LastSeenReleaseDate = date,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        database.ReleaseNotificationStates.Add(created);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return Results.Ok(new ReleaseSeenState(created.LastSeenReleaseDate));
        }
        catch (DbUpdateException)
        {
            // Another device created the row first; discard ours and update the
            // stored one instead.
            database.Entry(created).State = EntityState.Detached;
            state = await database.ReleaseNotificationStates
                .FirstOrDefaultAsync(row => row.UserId == userId.Value, cancellationToken);
        }
    }

    if (state is not null)
    {
        // The marker never moves backwards.
        if (state.LastSeenReleaseDate is null || date > state.LastSeenReleaseDate)
        {
            state.LastSeenReleaseDate = date;
        }

        state.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
    }

    return Results.Ok(new ReleaseSeenState(state?.LastSeenReleaseDate));
}).RequireAuthorization("UserAccess");

// APNs registration. The same phone may sign in as someone else, so the latest
// account wins the token; a stale token is removed when APNs rejects it.
app.MapPost("/api/notifications/devices", async (
    PushDeviceRequest request,
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var token = request.Token?.Trim();
    if (token is null || !ApnsPushSender.IsValidDeviceToken(token))
    {
        return Results.BadRequest(new { error = "A valid APNs device token is required." });
    }

    var platform = string.IsNullOrWhiteSpace(request.Platform)
        ? "ios"
        : request.Platform.Trim().ToLowerInvariant();
    if (platform.Length > 16)
    {
        platform = platform[..16];
    }

    var now = DateTimeOffset.UtcNow;
    var device = await database.PushDevices
        .FirstOrDefaultAsync(row => row.Token == token, cancellationToken);
    if (device is null)
    {
        database.PushDevices.Add(new PushDevice
        {
            Id = Guid.NewGuid(),
            UserId = userId.Value,
            Token = token,
            Platform = platform,
            CreatedAt = now,
            UpdatedAt = now
        });
    }
    else if (device.UserId != userId.Value)
    {
        // A token alone is not proof of ownership: an account that learned another
        // phone's token must not be able to redirect its notifications.
        return Results.Conflict(new
        {
            error = "This device is already registered to another account."
        });
    }
    else
    {
        device.Platform = platform;
        device.UpdatedAt = now;
    }

    await database.SaveChangesAsync(cancellationToken);
    return Results.NoContent();
}).RequireAuthorization("UserAccess").RequireRateLimiting("push");

app.MapDelete("/api/notifications/devices/{token}", async (
    string token,
    ClaimsPrincipal user,
    MusicDbContext database,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var device = await database.PushDevices.FirstOrDefaultAsync(
        row => row.Token == token && row.UserId == userId.Value, cancellationToken);
    if (device is not null)
    {
        database.PushDevices.Remove(device);
        await database.SaveChangesAsync(cancellationToken);
    }

    return Results.NoContent();
}).RequireAuthorization("UserAccess");

// Internet radio is not stored: the server only searches the public directory so
// the Pi's network is the one that reaches it, and the client streams directly.
app.MapGet("/api/radio/search", async (
    string? q,
    string? country,
    string? tag,
    int? limit,
    RadioService radio,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await radio.SearchAsync(q, country, tag, limit ?? 36, cancellationToken));
    }
    catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
    {
        return Results.Json(
            new { error = "Could not reach the radio directory. Check the server's internet connection." },
            statusCode: StatusCodes.Status502BadGateway);
    }
}).RequireAuthorization("UserAccess");

app.MapGet("/api/radio/countries", async (
    RadioService radio,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await radio.GetCountriesAsync(cancellationToken));
    }
    catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
    {
        return Results.Json(
            new { error = "Could not reach the radio directory. Check the server's internet connection." },
            statusCode: StatusCodes.Status502BadGateway);
    }
}).RequireAuthorization("UserAccess");

app.MapGet("/api/radio-dj/status", async (
    bool? refresh,
    RadioDjService radioDj,
    CancellationToken cancellationToken) =>
    Results.Ok(await radioDj.GetStatusAsync(cancellationToken, refresh == true)))
    .RequireAuthorization("UserAccess");

app.MapGet("/api/radio-dj/voice", async (
    ClaimsPrincipal user,
    RadioDjUserVoiceService voices,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return Results.Ok(await voices.GetStatusAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapPost("/api/radio-dj/voice", async (
    HttpRequest request,
    ClaimsPrincipal user,
    RadioDjUserVoiceService voices,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    if (!request.HasFormContentType)
    {
        return Results.BadRequest(new { error = "Upload the voice recording as form data." });
    }

    try
    {
        var form = await request.ReadFormAsync(cancellationToken);
        var file = form.Files.GetFile("audio") ?? form.Files.FirstOrDefault();
        var status = await voices.SaveAsync(userId.Value, file, form["refText"].ToString(), cancellationToken);
        return Results.Ok(status);
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
})
.RequireAuthorization("UserAccess")
.RequireRateLimiting("upload")
.WithMetadata(
    new RequestSizeLimitAttribute(16_500_000),
    new RequestFormLimitsAttribute { MultipartBodyLengthLimit = 16_500_000 });

app.MapPut("/api/radio-dj/voice", async (
    UpdateRadioDjVoicePreferenceRequest request,
    ClaimsPrincipal user,
    RadioDjUserVoiceService voices,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    try
    {
        return Results.Ok(await voices.SetUseCustomAsync(userId.Value, request.UseCustom, cancellationToken));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("UserAccess");

app.MapDelete("/api/radio-dj/voice", async (
    ClaimsPrincipal user,
    RadioDjUserVoiceService voices,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    return Results.Ok(await voices.DeleteAsync(userId.Value, cancellationToken));
}).RequireAuthorization("UserAccess");

app.MapGet("/api/admin/radio-dj", (RadioDjService radioDj) =>
    Results.Ok(radioDj.GetAdminSettings()))
    .RequireAuthorization("Admin");

app.MapPut("/api/admin/radio-dj", (
    AdminRadioDjSettingsUpdate request,
    RadioDjService radioDj) =>
{
    try
    {
        return Results.Ok(radioDj.UpdateAdminSettings(request));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
}).RequireAuthorization("Admin");

app.MapPost("/api/radio-dj/intro", async (
    RadioDjIntroRequest request,
    ClaimsPrincipal user,
    MusicDbContext database,
    RadioDjService radioDj,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    if (request.NextSongId == Guid.Empty)
    {
        return Results.BadRequest(new { error = "A next song id is required." });
    }

    var result = await radioDj.GenerateIntroAsync(userId.Value, request, database, cancellationToken);
    return result is null ? Results.NotFound() : Results.Ok(result);
}).RequireAuthorization("UserAccess");

app.MapPost("/api/radio-dj/preview", async (
    RadioDjPreviewRequest request,
    ClaimsPrincipal user,
    MusicDbContext database,
    RadioDjService radioDj,
    CancellationToken cancellationToken) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    var result = await radioDj.GeneratePreviewAsync(userId.Value, request, database, cancellationToken);
    return Results.Ok(result);
}).RequireAuthorization("UserAccess");

app.MapGet("/api/radio-dj/clips/{clipId:guid}", (
    Guid clipId,
    ClaimsPrincipal user,
    RadioDjService radioDj,
    PartyService parties) =>
{
    var userId = user.GetUserId();
    if (userId is null)
    {
        return Results.Unauthorized();
    }

    if (!radioDj.TryGetClip(clipId, out var ownerId, out var bytes, out var contentType)
        || (ownerId != userId.Value && !parties.ShareActiveParty(userId.Value, ownerId)))
    {
        return Results.NotFound();
    }

    return Results.File(bytes, contentType, enableRangeProcessing: true);
}).RequireAuthorization("UserAccess");

app.Run();

static string PublicConnectUrl(HttpContext context, TunnelService tunnel)
{
    var status = tunnel.GetStatus();
    if (!string.IsNullOrWhiteSpace(status.PublicHostname))
    {
        var host = status.PublicHostname.Trim().TrimEnd('/');
        return host.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || host.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? host
            : $"https://{host}";
    }

    var port = context.Request.Host.Port;
    if (port is null
        && context.Features.Get<IServerAddressesFeature>() is { } feature)
    {
        foreach (var address in feature.Addresses)
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Port > 0)
            {
                port = uri.Port;
                break;
            }
        }
    }

    return LanAddress() is { } lan
        ? $"http://{lan}:{port ?? 5080}"
        : $"{context.Request.Scheme}://{context.Request.Host}";
}

static string? LanAddress()
{
    try
    {
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus != OperationalStatus.Up
                || network.NetworkInterfaceType is NetworkInterfaceType.Loopback
                    or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            foreach (var address in network.GetIPProperties().UnicastAddresses)
            {
                if (address.Address.AddressFamily == AddressFamily.InterNetwork
                    && !IPAddress.IsLoopback(address.Address))
                {
                    return address.Address.ToString();
                }
            }
        }
    }
    catch (NetworkInformationException)
    {
        // No usable network: the request host stays the fallback.
    }

    return null;
}

// One reusable invite for the phone QR, so scanning repeatedly does not litter
// the invite list with codes nobody used.
static async Task<string?> EnsureConnectInviteAsync(
    MusicDbContext database,
    Guid createdByUserId,
    CancellationToken cancellationToken)
{
    var now = DateTimeOffset.UtcNow;
    var existing = await database.InviteCodes
        .Where(invite => invite.Note == "Phone connect"
            && invite.ExpiresAt != null && invite.ExpiresAt > now
            && invite.MaxUses != null && invite.UseCount < invite.MaxUses)
        .OrderByDescending(invite => invite.CreatedAt)
        .FirstOrDefaultAsync(cancellationToken);
    if (existing is not null)
    {
        return existing.Code;
    }

    const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    string code;
    do
    {
        var builder = new StringBuilder(8);
        for (var index = 0; index < 8; index++)
        {
            builder.Append(alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]);
        }

        code = builder.ToString();
    }
    while (await database.InviteCodes.AnyAsync(invite => invite.Code == code, cancellationToken));

    database.InviteCodes.Add(new InviteCode
    {
        Id = Guid.NewGuid(),
        Code = code,
        Note = "Phone connect",
        CreatedByUserId = createdByUserId,
        CreatedAt = now,
        ExpiresAt = now.AddHours(24),
        MaxUses = 20
    });
    await database.SaveChangesAsync(cancellationToken);
    return code;
}

// Open media with delete sharing so removing or moving the song from the
// library succeeds even while a player is streaming it (notably on Windows).
static IResult ServeSharedReadFile(
    string path,
    string contentType,
    string? fileDownloadName,
    bool enableRangeProcessing)
{
    try
    {
        var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read | FileShare.Delete,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous);
        return Results.File(
            stream,
            contentType,
            fileDownloadName,
            enableRangeProcessing: enableRangeProcessing);
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
        return Results.NotFound();
    }
}

static string AudioContentType(string format) => format.ToLowerInvariant() switch
{
    "wav" => "audio/wav",
    "mp3" => "audio/mpeg",
    "flac" => "audio/flac",
    "m4a" => "audio/mp4",
    "aac" => "audio/aac",
    "ogg" => "audio/ogg",
    "opus" => "audio/opus",
    _ => "application/octet-stream"
};
