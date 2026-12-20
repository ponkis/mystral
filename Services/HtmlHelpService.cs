using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Mystral.Configuration;

namespace Mystral.Services;

internal enum HelpGuide { Burn, Download }

/// <summary>Extracts the bundled guides and opens them in Windows HTML Help.</summary>
internal sealed class HtmlHelpService
{
    private readonly HelpGuide _guide;
    private readonly string _cacheFilePrefix;
    private const string CacheFileExtension = ".chm";

    private readonly string _cacheDirectory;
    private readonly Func<Stream?> _resourceStreamFactory;
    private readonly Func<string, bool> _launchHelpViewer;

    internal HtmlHelpService(HelpGuide guide, string? cacheDirectory = null,
        Func<Stream?>? resourceStreamFactory = null, Func<string, bool>? launchHelpViewer = null)
    {
        _guide = guide;
        var name = $"Mystral{guide}Guide";
        _cacheFilePrefix = name + "-";
        _cacheDirectory = Path.GetFullPath(cacheDirectory ?? Path.Combine(AppMetadata.TemporaryDirectory, "help"));
        _resourceStreamFactory = resourceStreamFactory ?? (() =>
            typeof(HtmlHelpService).Assembly.GetManifestResourceStream($"Mystral.Resources.Help.{name}.chm"));
        _launchHelpViewer = launchHelpViewer ?? LaunchNativeHtmlHelp;
    }

    public bool TryShowFirstTimeWelcome(AppSettingsService settingsService)
    {
        var behavior = settingsService.Settings.Behavior;
        var seen = _guide == HelpGuide.Burn ? behavior.HasSeenBurnWelcomeGuide : behavior.HasSeenDownloadWelcomeGuide;
        return !seen && TryOpenGuide(settingsService);
    }

    public bool TryOpenGuide(AppSettingsService? settingsService = null)
    {
        var chmPath = EnsureExtractedHelpFile();
        if (string.IsNullOrWhiteSpace(chmPath))
        {
            return false;
        }

        try
        {
            if (!_launchHelpViewer(chmPath)) return false;
            settingsService?.MarkWelcomeGuideSeen(_guide);
            return true;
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
            var targetPath = Path.Combine(_cacheDirectory, $"{_cacheFilePrefix}{hash}{CacheFileExtension}");

            if (!File.Exists(targetPath) || new FileInfo(targetPath).Length != bytes.Length
                || !File.ReadAllBytes(targetPath).AsSpan().SequenceEqual(bytes))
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
            foreach (var file in Directory.EnumerateFiles(_cacheDirectory, $"{_cacheFilePrefix}*{CacheFileExtension}"))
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
