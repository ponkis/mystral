using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Mystral.Configuration;

namespace Mystral.Services;

/// <summary>
/// Extracts and opens Mystral's bundled Microsoft HTML Help (.chm) Burn Guide
/// using the native Windows HTML Help viewer (hh.exe).
/// </summary>
public sealed class BurnHelpService
{
    internal const string EmbeddedResourceName = "Mystral.Resources.Help.MystralBurnGuide.chm";
    private const string CacheFilePrefix = "MystralBurnGuide-";
    private const string CacheFileExtension = ".chm";

    private readonly string _cacheDirectory;
    private readonly Func<Stream?> _resourceStreamFactory;
    private readonly Func<string, bool> _launchHelpViewer;

    public BurnHelpService()
        : this(
            Path.Combine(AppMetadata.TemporaryDirectory, "help"),
            OpenDefaultResourceStream,
            LaunchNativeHtmlHelp)
    {
    }

    internal BurnHelpService(
        string cacheDirectory,
        Func<Stream?>? resourceStreamFactory = null,
        Func<string, bool>? launchHelpViewer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        _cacheDirectory = Path.GetFullPath(cacheDirectory);
        _resourceStreamFactory = resourceStreamFactory ?? OpenDefaultResourceStream;
        _launchHelpViewer = launchHelpViewer ?? LaunchNativeHtmlHelp;
    }

    /// <summary>
    /// Opens the Burn Guide automatically if the user has not seen it yet, then
    /// persists the seen flag silently without disrupting active playback/scrobbling.
    /// </summary>
    public bool TryShowFirstTimeWelcome(AppSettingsService settingsService)
    {
        ArgumentNullException.ThrowIfNull(settingsService);
        if (settingsService.Settings.Behavior.HasSeenBurnWelcomeGuide)
        {
            return false;
        }

        var opened = TryOpenGuide();
        if (opened)
        {
            settingsService.MarkBurnWelcomeGuideSeen();
        }

        return opened;
    }

    /// <summary>
    /// Opens the Burn Guide in the native Windows HTML Help viewer (hh.exe).
    /// </summary>
    public bool TryOpenGuide()
    {
        var chmPath = EnsureExtractedHelpFile();
        if (string.IsNullOrWhiteSpace(chmPath))
        {
            return false;
        }

        try
        {
            return _launchHelpViewer(chmPath);
        }
        catch
        {
            return false;
        }
    }

    internal string? EnsureExtractedHelpFile()
    {
        try
        {
            using var resourceStream = _resourceStreamFactory();
            if (resourceStream is null)
            {
                return null;
            }

            using var buffer = new MemoryStream();
            resourceStream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            if (!HasChmHeader(bytes))
            {
                return null;
            }

            var hash = Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
            Directory.CreateDirectory(_cacheDirectory);
            var targetPath = Path.Combine(_cacheDirectory, $"{CacheFilePrefix}{hash}{CacheFileExtension}");

            if (!File.Exists(targetPath) || new FileInfo(targetPath).Length != bytes.Length)
            {
                var temporaryPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
                try
                {
                    File.WriteAllBytes(temporaryPath, bytes);
                    File.Move(temporaryPath, targetPath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                    {
                        try
                        {
                            File.Delete(temporaryPath);
                        }
                        catch
                        {
                        }
                    }
                }
            }

            CleanupStaleCacheFiles(targetPath);
            return targetPath;
        }
        catch
        {
            return null;
        }
    }

    private void CleanupStaleCacheFiles(string activeFilePath)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_cacheDirectory, $"{CacheFilePrefix}*{CacheFileExtension}"))
            {
                if (string.Equals(file, activeFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // Another hh.exe instance may still hold an older version open.
                }
            }
        }
        catch
        {
        }
    }

    private static Stream? OpenDefaultResourceStream()
    {
        return typeof(BurnHelpService).Assembly.GetManifestResourceStream(EmbeddedResourceName);
    }

    private static bool HasChmHeader(byte[] bytes)
    {
        return bytes.Length >= 4
            && bytes[0] == (byte)'I'
            && bytes[1] == (byte)'T'
            && bytes[2] == (byte)'S'
            && bytes[3] == (byte)'F';
    }

    private static bool LaunchNativeHtmlHelp(string chmPath)
    {
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var hhPath = string.IsNullOrWhiteSpace(windowsDir)
            ? "hh.exe"
            : Path.Combine(windowsDir, "hh.exe");
        if (!File.Exists(hhPath))
        {
            hhPath = "hh.exe";
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = hhPath,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(chmPath);

        using var process = Process.Start(startInfo);
        return process is not null;
    }
}
