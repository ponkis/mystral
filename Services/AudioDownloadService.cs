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
        && (string.IsNullOrEmpty(settings.DenoPath) || (IsExecutable(settings.DenoPath)
            && Path.GetFileName(settings.DenoPath).Equals("deno.exe", StringComparison.OrdinalIgnoreCase)));

    private static bool IsExecutable(string path) => !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\")
        && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path);

    public static string Folder(DownloadSettings settings, MediaSnapshot track)
    {
        if (!string.IsNullOrWhiteSpace(settings.Folder)) return settings.Folder;
        var root = Path.Combine(AppMetadata.LocalApplicationDataDirectory, "Downloads");
        return string.IsNullOrWhiteSpace(track.Artist) ? root
            : Path.Combine(root, AudioTagService.SafeName(track.Artist, "", 64));
    }

    internal static ProcessStartInfo CreateStartInfo(DownloadSettings settings, string id, string staging)
    {
        if (!CanDownload(settings) || !YouTubeSearchService.ValidId(id))
            throw new InvalidOperationException(Loc.Get("DownloadSetup"));
        var info = new ProcessStartInfo(settings.YtDlpPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = staging,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        // Deno is discovered on PATH by modern yt-dlp. Older builds reject --js-runtimes.
        if (!string.IsNullOrEmpty(settings.DenoPath))
            info.Environment["PATH"] = Path.GetDirectoryName(settings.DenoPath) + ";" + info.Environment["PATH"];
        foreach (var value in new[]
        {
            "--ignore-config", "--no-plugin-dirs", "--no-cache-dir", "--no-playlist",
            "--match-filters", "!is_live", "--fixup", "never", "--no-overwrites",
            "--format", "bestaudio[ext=m4a][acodec^=mp4a][vcodec=none]",
            "--output", "audio.m4a", "--newline", "--progress", "--no-colors",
            "--progress-template", "download:percent=%(progress._percent_str)s",
            "--", $"https://www.youtube.com/watch?v={id}"
        }) info.ArgumentList.Add(value);
        return info;
    }

    public static async Task<string> DownloadAsync(DownloadSettings settings, string id, string folder,
        string name, IProgress<double> progress, CancellationToken token)
    {
        var staging = Path.Combine(folder, $".mystral-{Guid.NewGuid():N}");
        var info = CreateStartInfo(settings, id, staging);
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            throw new InvalidOperationException(Loc.Get("DownloadSetup"));
        try
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(staging);
            using var process = Process.Start(info) ?? throw new IOException();
            process.StandardInput.Close();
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
                    progress.Report(Math.Clamp(percent, 0, 100));
            }
            await Task.WhenAll(errors, process.WaitForExitAsync()).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var source = Path.Combine(staging, "audio.m4a");
            if (process.ExitCode != 0 || !File.Exists(source) || new FileInfo(source).Length == 0)
                throw new IOException(Loc.Get("DownloadFailed"));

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

    internal static string SaveUnique(string source, string folder, string name)
    {
        var stem = AudioTagService.SafeName(name.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase)
            ? name[..^4] : name, "", 128);
        for (var n = 1; ; n++)
        {
            var target = Path.Combine(folder, n == 1 ? $"{stem}.m4a" : $"{stem} ({n}).m4a");
            try
            {
                File.Move(source, target);
                return target;
            }
            catch (IOException) when (File.Exists(target)) { }
        }
    }

    public static async Task FetchMetadataAsync(MusicBrainzService music, MediaSnapshot track,
        string file, DateTime savedAt, CancellationToken token)
    {
        var query = LastFmMetadataCleaner.CreateQuery(track);
        var data = await music.FetchTrackDataAsync(query.TrackName, query.ArtistName, query.AlbumName, "", track.Duration, token)
            .ConfigureAwait(false) ?? throw new InvalidDataException();
        var tags = new AudioTagService();
        var draft = await tags.ReadAsync(file, token).ConfigureAwait(false);
        draft.Title = data.Title;
        draft.Artist = data.Artist;
        draft.Album = data.Album;
        draft.Genre = data.Genre;
        draft.Year = data.Year;
        draft.TrackNumber = data.TrackNumber;
        draft.TrackTotal = data.TrackTotal;
        if (data.CoverArtwork is { Length: > 0 } art)
        {
            draft.CoverArtwork = await new ImageArtworkLoader().LoadAsync(art, token).ConfigureAwait(false);
            draft.CoverArtworkChanged = true;
        }
        var copy = Path.Combine(Path.GetDirectoryName(file)!, $".mystral-{Guid.NewGuid():N}.m4a");
        try
        {
            await tags.SaveCopyAsync(draft, copy, cancellationToken: token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (File.GetLastWriteTimeUtc(file) != savedAt) throw new IOException();
            File.Replace(copy, file, null);
        }
        finally
        {
            File.Delete(copy);
        }
    }
}
