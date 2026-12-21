using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

internal sealed record UpdateRelease(string Version, string Url, long Size, string Sha256, bool ManualOnly = false);

internal sealed class AppUpdateService(string directory)
{
    private const string Manifest = "pending-update";
    private const string Releases = "https://api.github.com/repos/ponkis/mystral/releases/latest";
    private readonly DpapiCredentialStore _store = new(directory);
    private readonly string _installer = Path.Combine(directory, "MystralSetup.exe");
    private readonly string _partial = Path.Combine(directory, "MystralSetup.partial");
    internal static AppUpdateService Current { get; } = new(Path.Combine(AppMetadata.LocalApplicationDataDirectory, "updates"));

    // The setup package updates an Inno installation. Never silently convert a
    // portable copy or a development build into a system-wide installation.
    internal static bool Installed => AppMetadata.EnvironmentName == "Production"
        && File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.dat"))
        && File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    internal static bool AutoInstall(BehaviorSettings settings) =>
        settings.CheckForUpdatesOnStartup && settings.AutoDownloadUpdates && settings.InstallUpdatesOnLaunch;

    internal static async Task<UpdateRelease?> CheckAsync(HttpClient client, CancellationToken token)
    {
        using var response = await client.GetAsync(Releases, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var release = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        return ParseRelease(release.RootElement);
    }

    internal static UpdateRelease? ParseRelease(JsonElement release)
    {
        var tag = release.GetProperty("tag_name").GetString() ?? "";
        var version = tag.TrimStart('v', 'V');
        if (!Version.TryParse(version, out _))
            throw new InvalidDataException(Loc.Get("GitHubReleaseDidNotIncludeATag"));
        if (!IsNewerRelease(version, AppMetadata.Version)) return null;

        var expected = $"Mystral-{version}-win-x64-setup.exe";
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != expected) continue;
            var url = asset.GetProperty("browser_download_url").GetString();
            if (!string.Equals(url, $"https://github.com/ponkis/mystral/releases/download/{tag}/{expected}", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.Get("GitHubReleaseInstallerURLWasNotHTTPS"));
            var size = asset.GetProperty("size").GetInt64();
            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            if (size <= 0 || digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal)
                || !digest[7..].All(Uri.IsHexDigit))
                throw new InvalidDataException(Loc.Get("UpdateVerificationFailed"));
            return new(version, url!, size, digest[7..]);
        }
        throw new InvalidDataException(Loc.Get("NoWinX64InstallerWasAttachedTo"));
    }

    internal UpdateRelease? Pending() => Pending(out _);

    internal UpdateRelease? Pending(out Exception? failure)
    {
        failure = null;
        try
        {
            if (_store.Read(Manifest) is { } json)
            {
                var update = JsonSerializer.Deserialize<UpdateRelease>(json);
                if (update == null || !Version.TryParse(update.Version, out _))
                    throw new InvalidDataException(Loc.Get("UpdateVerificationFailed"));
                if (IsNewerRelease(update.Version, AppMetadata.Version))
                {
                    var file = new FileInfo(_installer);
                    if (!file.Exists || file.Length != update.Size)
                        throw new InvalidDataException(Loc.Get("UpdateVerificationFailed"));
                    return update;
                }
            }
        }
        catch (Exception ex) { failure = ex; }
        Discard();
        return null;
    }

    private void Discard()
    {
        try { _store.Delete(Manifest); } catch { }
        TryDelete(_installer);
        TryDelete(_partial);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    internal async Task StageAsync(HttpClient client, UpdateRelease update, Action<long, long?> progress, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        token = timeout.Token;
        using var response = await client.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        Directory.CreateDirectory(directory);
        TryDelete(_partial);
        try
        {
            await using var input = await response.Content.ReadAsStreamAsync(token);
            await using (var output = new FileStream(_partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long bytes = 0;
                progress(0, update.Size);
                var nextProgress = Environment.TickCount64;
                int read;
                while ((read = await input.ReadAsync(buffer, token)) > 0)
                {
                    bytes += read;
                    if (bytes > update.Size) throw new InvalidDataException(Loc.Get("UpdateVerificationFailed"));
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    hash.AppendData(buffer, 0, read);
                    if (Environment.TickCount64 >= nextProgress || bytes == update.Size)
                    {
                        progress(bytes, update.Size);
                        nextProgress = Environment.TickCount64 + 75;
                    }
                }
                if (bytes == 0) throw new IOException(Loc.Get("TheUpdateServerReturnedAnEmptyInstaller"));
                if (bytes != update.Size || response.Content.Headers.ContentLength is long length && bytes != length)
                    throw new IOException(Loc.Get("TheConnectionClosedBeforeTheInstallerFinished"));
                VerifyDigest(update, hash.GetHashAndReset());
            }

            token.ThrowIfCancellationRequested();
            File.Move(_partial, _installer, overwrite: true);
            _store.Write(Manifest, JsonSerializer.Serialize(update));
        }
        finally { TryDelete(_partial); }
    }

    private static void VerifyDigest(UpdateRelease update, byte[] hash)
    {
        if (!Convert.ToHexString(hash).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Loc.Get("UpdateVerificationFailed"));
    }

    internal static string InstallerArguments(bool installed, bool tray) => installed
        ? "/VERYSILENT /NORESTART /MYSTRALRESTART=" + (tray ? "tray" : "player")
        : "";

    internal void Launch(UpdateRelease update, bool tray)
    {
        // Keep the verified file locked against replacement through ShellExecute.
        using var file = File.Open(_installer, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { VerifyDigest(update, SHA256.HashData(file)); }
        catch (InvalidDataException)
        {
            file.Dispose();
            Discard();
            throw;
        }

        // Consume the request before starting setup so a failed installation
        // or declined UAC prompt cannot trap the user in a startup loop.
        _store.Delete(Manifest);
        var arguments = InstallerArguments(Installed, tray);
        try
        {
            using var process = Process.Start(new ProcessStartInfo(_installer, arguments) { UseShellExecute = true })
                ?? throw new InvalidOperationException(Loc.Get("WindowsDidNotStartTheInstaller"));
        }
        catch
        {
            _store.Write(Manifest, JsonSerializer.Serialize(update with { ManualOnly = true }));
            throw;
        }
    }

    internal static string DescribeUpdateDownloadFailure(Exception exception)
    {
        if (exception is TaskCanceledException)
        {
            return Loc.Get("TheDownloadTimedOut");
        }

        var cause = exception;
        while (cause.InnerException is not null)
        {
            cause = cause.InnerException;
        }

        if (cause is TaskCanceledException)
        {
            return Loc.Get("TheDownloadTimedOut");
        }

        return string.IsNullOrWhiteSpace(cause.Message)
            ? Loc.Get("TheConnectionWasInterruptedBeforeTheDownload")
            : cause.Message.Trim();
    }

    internal static bool IsNewerRelease(string latestTag, string currentVersion)
    {
        if (!TryReleaseVersion(latestTag, out var latest, out var latestIsPrerelease)
            || !TryReleaseVersion(currentVersion, out var current, out var currentIsPrerelease))
        {
            return false;
        }

        var versionCompare = latest.CompareTo(current);
        return versionCompare > 0 || (versionCompare == 0 && currentIsPrerelease && !latestIsPrerelease);
    }

    private static bool TryReleaseVersion(string value, out Version version, out bool isPrerelease)
    {
        version = new Version(0, 0, 0, 0);
        isPrerelease = false;
        value = value.Trim().TrimStart('v', 'V');

        var suffixIndex = value.IndexOf('-');
        if (suffixIndex >= 0)
        {
            isPrerelease = true;
            value = value[..suffixIndex];
        }

        if (!Version.TryParse(value, out var parsed))
        {
            return false;
        }

        version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
        return true;
    }
}
