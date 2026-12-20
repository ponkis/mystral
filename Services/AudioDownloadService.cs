using System.Diagnostics;
using System.Globalization;
using System.IO;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

internal static class AudioDownloadService
{
    private static int _busy;

    internal static bool CanDownload(DownloadSettings settings) =>
        settings.LookupEnabled && settings.TermsAccepted && IsExecutable(settings.YtDlpPath)
        && IsExecutable(settings.FFmpegPath, "ffmpeg.exe")
        && IsExecutable(settings.DenoPath, "deno.exe") && !settings.DenoPath.Contains(';');

    private static bool IsExecutable(string path, string? tool = null) => !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\")
        && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && (tool is null || Path.GetFileName(path).Equals(tool, StringComparison.OrdinalIgnoreCase))
        && File.Exists(path);

    internal static (string FFmpeg, string Deno) DetectTools()
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Select(p => p.Trim().Trim('"'))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".deno", "bin"))
            .Append(@"C:\ffmpeg").Append(@"C:\ffmpeg\bin")
            .Where(p => Path.IsPathFullyQualified(p) && !p.StartsWith(@"\\")).ToArray();
        string Locate(string name) => paths.Select(dir => Path.Combine(dir, name))
            .FirstOrDefault(p => IsExecutable(p, name)) ?? "";
        return (Locate("ffmpeg.exe"), Locate("deno.exe"));
    }

    public static string DefaultFolder => Path.Combine(AppMetadata.LocalApplicationDataDirectory, "Downloads");

    public static MediaSnapshot NormalizeTrack(MediaSnapshot track)
    {
        // Some media sessions report “Artist — Album” with AlbumTitle empty.
        var artist = track.Artist;
        var album = track.Album;
        var separator = artist.LastIndexOf(" — ", StringComparison.Ordinal);
        if (separator < 0) separator = artist.LastIndexOf(" – ", StringComparison.Ordinal);
        if (separator > 0 && separator + 3 < artist.Length)
        {
            var suffix = artist[(separator + 3)..].Trim();
            if (string.IsNullOrWhiteSpace(album)) album = suffix;
            if (MusicBrainzService.AlbumTitleMatches(suffix, album)) artist = artist[..separator].Trim();
        }
        return artist == track.Artist && album == track.Album
            ? track : track with { Artist = artist, Album = album };
    }

    public static string Folder(DownloadSettings settings, MediaSnapshot track)
    {
        var root = string.IsNullOrWhiteSpace(settings.Folder) ? DefaultFolder : settings.Folder;
        var artist = NormalizeTrack(track).Artist;
        return !settings.IsLibrary || string.IsNullOrWhiteSpace(artist) ? root
            : Path.Combine(root, AudioTagService.SafeName(artist, "", 64));
    }

    public static string FileName(MediaSnapshot track)
    {
        var song = NormalizeTrack(track);
        return AudioTagService.SafeName(string.IsNullOrWhiteSpace(song.Artist)
            ? song.Title : $"{song.Artist} — {song.Title}", "", 128);
    }

    private static ProcessStartInfo Tool(string path, string staging, params string[] arguments)
    {
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = staging,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        foreach (var value in arguments) info.ArgumentList.Add(value);
        return info;
    }

    internal static ProcessStartInfo CreateStartInfo(DownloadSettings settings, string id, string staging)
    {
        if (!CanDownload(settings) || !YouTubeSearchService.ValidId(id))
            throw new InvalidOperationException(Loc.Get("DownloadSetup"));
        var info = Tool(settings.YtDlpPath, staging,
            "--ignore-config", "--no-plugin-dirs", "--no-cache-dir", "--no-playlist",
            "--match-filters", "!is_live", "--fixup", "never", "--no-overwrites",
            "--ffmpeg-location", settings.FFmpegPath, "--format", "bestaudio[vcodec=none]",
            "--output", "source.media", "--newline", "--progress", "--no-colors",
            "--progress-template", "download:percent=%(progress._percent_str)s",
            "--", $"https://www.youtube.com/watch?v={id}");
        info.Environment["PATH"] = Path.GetDirectoryName(settings.DenoPath) + ";" + info.Environment["PATH"];
        return info;
    }

    internal static ProcessStartInfo Converter(DownloadSettings settings, string staging)
    {
        string[] codec = settings.SaveAsWav ? ["-c:a", "pcm_s16le"]
            : ["-c:a", "libmp3lame", "-b:a", "320k", "-id3v2_version", "3"];
        return Tool(settings.FFmpegPath, staging,
            ["-nostdin", "-v", "error", "-n", "-protocol_whitelist", "file", "-i", "source.media",
             "-map", "0:a:0", "-vn", "-map_metadata", "-1", .. codec, "audio" + settings.Extension]);
    }

    private static async Task RunAsync(ProcessStartInfo info, IProgress<double>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(info) ?? throw new IOException();
        process.StandardInput.Close();
        progress?.Report(0);
        using var cancel = token.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (line.StartsWith("percent=", StringComparison.Ordinal)
                && double.TryParse(line[8..].Trim().TrimEnd('%'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var percent))
                progress?.Report(Math.Clamp(percent, 0, 100) * .95);
        }
        await Task.WhenAll(errors, process.WaitForExitAsync()).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(Loc.Get(progress == null ? "ConversionFailed" : "DownloadFailed"));
    }

    public static async Task<string> DownloadAsync(DownloadSettings settings, string id, string folder,
        string name, IProgress<double> progress, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(folder) || File.Exists(folder))
            throw new DirectoryNotFoundException();
        var staging = Path.Combine(folder, $".mystral-{Guid.NewGuid():N}");
        var info = CreateStartInfo(settings, id, staging);
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            throw new InvalidOperationException(Loc.Get("DownloadBusy"));
        try
        {
            await Task.Run(() => Directory.CreateDirectory(staging), token).ConfigureAwait(false);
            await RunAsync(info, progress, token).ConfigureAwait(false);
            if (!File.Exists(Path.Combine(staging, "source.media")))
                throw new InvalidOperationException(Loc.Get("DownloadFailed"));
            progress.Report(96);
            await RunAsync(Converter(settings, staging), null, token).ConfigureAwait(false);
            var source = Path.Combine(staging, "audio" + settings.Extension);
            if (!File.Exists(source) || new FileInfo(source).Length == 0)
                throw new InvalidOperationException(Loc.Get("ConversionFailed"));
            token.ThrowIfCancellationRequested();
            return SaveUnique(source, folder, name);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            try { Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static string TargetPath(string folder, string name, string extension, int number = 1)
    {
        name = name.Trim();
        var stem = AudioTagService.SafeName(name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name, "", 128);
        return Path.Combine(folder, (number == 1 ? stem : $"{stem} ({number})") + extension);
    }

    internal static string SaveUnique(string source, string folder, string name)
    {
        var extension = Path.GetExtension(source);
        for (var n = 1; n <= 10000; n++)
        {
            var target = TargetPath(folder, name, extension, n);
            if (File.Exists(target) || Directory.Exists(target)) continue;
            try
            {
                File.Move(source, target);
                return target;
            }
            catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { }
        }
        throw new IOException();
    }
}
