using System.Text.Json;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Remembers the folder the server imports music into. It lives in its own JSON
/// file next to the network setup so an administrator can change it from the app
/// without editing appsettings.json on disk, and it is layered on top of the
/// configuration at startup so every service reads the same value.
/// </summary>
public static class LibraryLocation
{
    public const string RootKey = "Music:Root";

    public static string ResolveSettingsPath(IConfiguration configuration)
    {
        var configured = configuration["Library:SettingsFilePath"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured, AppContext.BaseDirectory);
        }

        var setupPath = SetupService.ResolveFilePath(configuration);
        var directory = Path.GetDirectoryName(setupPath);
        return string.IsNullOrWhiteSpace(directory)
            ? "library.json"
            : Path.Combine(directory, "library.json");
    }

    /// <summary>The folder used when the administrator never chose one.</summary>
    public static string DefaultRoot(IHostEnvironment environment) =>
        Path.TrimEndingDirectorySeparator(
            Path.GetFullPath("music", environment.ContentRootPath));

    /// <summary>The folder imports and scans use right now.</summary>
    public static string CurrentRoot(IConfiguration configuration, IHostEnvironment environment) =>
        Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(
                configuration[RootKey] ?? "music",
                environment.ContentRootPath));

    /// <summary>True when <paramref name="path"/> is the root or sits inside it.</summary>
    public static bool IsWithin(string path, string root)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return fullPath.Equals(fullRoot, comparison)
            || fullPath.StartsWith(
                fullRoot + Path.DirectorySeparatorChar,
                comparison);
    }

    /// <summary>Writes the choice and reloads the configuration in place.</summary>
    public static void Save(
        IConfiguration configuration,
        string path,
        ILogger? logger = null)
    {
        Directory.CreateDirectory(path);
        var settingsPath = ResolveSettingsPath(configuration);
        var directory = Path.GetDirectoryName(settingsPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var document = new Dictionary<string, object>
        {
            ["Music"] = new Dictionary<string, object> { ["Root"] = path }
        };
        var temporary = $"{settingsPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(
            temporary,
            JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, settingsPath, overwrite: true);

        (configuration as IConfigurationRoot)?.Reload();
        logger?.LogInformation("Server library folder changed to {Path}.", path);
    }

    /// <summary>
    /// Validates and saves a library folder chosen from the setup panel. The
    /// server accepts absolute paths that are writable and outside the public
    /// web folder; a missing folder is created first.
    /// </summary>
    public static LibraryLocationSaveResult TrySave(
        string? rawPath,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger? logger)
    {
        var raw = (rawPath ?? string.Empty).Trim();
        if (raw.Length is 0 or > 1024 || !Path.IsPathRooted(raw))
        {
            return new(false, false, "Enter an absolute folder path.");
        }

        string full;
        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new(false, false, "That is not a valid folder path.");
        }

        var volumeRoot = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(volumeRoot)
            && string.Equals(
                Path.TrimEndingDirectorySeparator(volumeRoot),
                full,
                StringComparison.OrdinalIgnoreCase))
        {
            return new(false, false, "Choose a folder on the volume, not the volume itself.");
        }

        // Everything under wwwroot is served without authentication; the music
        // library must never become a static file share by accident.
        var staticRoot = Path.Combine(environment.ContentRootPath, "wwwroot");
        if (IsWithin(full, staticRoot))
        {
            return new(false, false, "Choose a folder outside the server's public web folder.");
        }

        try
        {
            Directory.CreateDirectory(full);
            var probe = Path.Combine(full, $".jesty-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(
                false,
                false,
                $"The server cannot write to that folder: {exception.Message}");
        }

        try
        {
            Save(configuration, full, logger);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(
                false,
                true,
                $"Could not save the library folder: {exception.Message}");
        }

        return new(true, false, null);
    }
}

/// <summary>Outcome of a library folder change from the setup panel.</summary>
public sealed record LibraryLocationSaveResult(bool Ok, bool FailedOnServer, string? Error);
