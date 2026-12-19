using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;
using Mystral.Models;

namespace Mystral.Services;

internal static class BurnDiscService
{
    public const string Patterns = "*.mp3;*.mp2;*.mp1;*.flac;*.m4a;*.m4b;*.aac;*.ogg;*.oga;*.opus;*.wav;*.aif;*.aiff;*.wma;*.asf;*.ape;*.wv;*.mpc;*.mpp;*.webm;*.dsf;*.aa;*.aax";
    public static string Filter => Loc.Get("AudioFiles") + "|" + Patterns + "|" + Loc.Get("AllFiles") + "|*.*";
    private const string Manifest = "Mystral.cd.json";

    public static string[] FindTracks(string folder)
    {
        var extensions = Patterns.Split(';').Select(p => p[1..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Directory.EnumerateFiles(folder)
            .Where(p => extensions.Contains(Path.GetExtension(p)))
            .Take(GlobeBurnShareRequest.MaximumTrackCount + 1).ToArray();
    }

    private sealed record SavedTrack(string File, bool SharedArtwork);
    private sealed record SavedDisc(int Version, string Album, string Artist, string Genre, string Year,
        int AlbumRating, int ArtistRating, SavedTrack[] Tracks);

    // A manifest can describe only the set already selected by the user. Never
    // open audio paths supplied by JSON or use them as output paths.
    public static void RestoreFolder(BurnDisc disc, string folder)
    {
        try
        {
            var path = Path.Combine(folder, Manifest);
            if (!IsRegularFile(path, 8 * 1024 * 1024)) return;
            var info = JsonSerializer.Deserialize<SavedDisc>(File.ReadAllBytes(path));
            if (info is not { Version: 1, Tracks: not null, Album: not null, Artist: not null, Genre: not null, Year: not null }
                || info.Tracks.Length != disc.Tracks.Count || info.Tracks.Any(t => t?.File == null)) return;
            var entries = info.Tracks.ToDictionary(t => t.File, StringComparer.OrdinalIgnoreCase);
            if (disc.Tracks.Any(t => !entries.ContainsKey(Path.GetFileName(t.SourcePath)))) return;

            var saved = new BurnTrackDraft
            {
                SourcePath = "", Album = info.Album, Artist = info.Artist, Genre = info.Genre, Year = info.Year,
                ArtistRating = info.ArtistRating, AlbumRating = info.AlbumRating
            };
            AudioTagService.ValidateDraft(saved);
            ArtworkAsset? ReadImage(string file)
            {
                var image = Path.Combine(folder, file);
                return IsRegularFile(image, 32 * 1024 * 1024)
                    ? ImageArtworkLoader.Load(File.ReadAllBytes(image), default) : null;
            }
            var cover = ReadImage("Folder.png") is { } image ? ImageArtworkLoader.CropCover(image) : null;
            var print = ReadImage("Disc.png");
            var cd = disc.Details;
            cd.Album = saved.Album;
            cd.Artist = saved.Artist;
            cd.Year = saved.Year;
            cd.Genre = saved.Genre;
            cd.ArtistRating = saved.ArtistRating;
            cd.AlbumRating = saved.AlbumRating;
            var shared = disc.Tracks.Where(t => entries[Path.GetFileName(t.SourcePath)].SharedArtwork).ToList();
            cd.CoverArtwork = cover ?? shared.FirstOrDefault(t => t.CoverArtwork != null)?.CoverArtwork;
            cd.DiscArtwork = print ?? shared.FirstOrDefault(t => t.DiscArtwork != null)?.DiscArtwork;
            foreach (var t in disc.Tracks)
                disc.SetSharedArtwork(t, entries[Path.GetFileName(t.SourcePath)].SharedArtwork);
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidDataException
            or ArgumentException or UnauthorizedAccessException)
        {
            // A damaged or outdated sidecar must not block importing the audio.
        }
    }

    private static bool IsRegularFile(string path, long limit)
    {
        var file = new FileInfo(path);
        return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.Length <= limit;
    }

    public static void Validate(BurnDisc disc)
    {
        AudioTagService.ValidateDraft(disc.Details);
        foreach (var track in disc.Tracks)
        {
            try { AudioTagService.ValidateDraft(track); }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException(Loc.Get("TrackError", track.TrackNumber, Path.GetFileName(track.SourcePath), ex.Message), ex);
            }
        }
    }

    public static async Task<string> SaveAsync(BurnDisc disc, AudioTagService tags, string parent,
        IProgress<double>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Validate(disc);
        disc.PrepareForSave();
        var cd = disc.Details;
        var name = AudioTagService.SafeName(cd.Album.Length == 0 ? "My CD" : cd.Album, "", 100);
        var target = Path.Combine(parent, name);
        for (int suffix = 2; Path.Exists(target); suffix++)
            target = Path.Combine(parent, $"{name} ({suffix})");

        var staging = Path.Combine(parent, $".mystral-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            var files = new List<string>();
            var tracks = new List<object>();
            foreach (var t in disc.Tracks)
            {
                token.ThrowIfCancellationRequested();
                var title = t.Title.Length > 0 ? t.Title : Path.GetFileNameWithoutExtension(t.SourcePath);
                var file = $"{files.Count + 1:D2} - " + AudioTagService.SafeName(title, Path.GetExtension(t.SourcePath), 150);
                try
                {
                    await tags.SaveCopyAsync(t, Path.Combine(staging, file), cancellationToken: token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new IOException(Loc.Get("CouldNotBurn", file, ex.Message), ex);
                }
                files.Add(file);
                tracks.Add(new { File = file, t.TrackNumber, t.Title, t.Artist, t.Album, t.Genre, t.Year, t.Duration,
                    t.Rating, t.ArtistRating, t.AlbumRating, SharedArtwork = disc.SharesArtwork(t) });
                progress?.Report((double)files.Count / disc.Tracks.Count);
            }

            WriteImage(cd.CoverArtwork, Path.Combine(staging, "Folder.png"));
            WriteImage(cd.DiscArtwork, Path.Combine(staging, "Disc.png"));
            var manifest = new { Version = 1, cd.Album, cd.Artist, cd.Year, cd.Genre, cd.Duration,
                cd.AlbumRating, cd.ArtistRating, Tracks = tracks };
            await File.WriteAllTextAsync(Path.Combine(staging, Manifest),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), token).ConfigureAwait(false);
            await File.WriteAllLinesAsync(Path.Combine(staging, "Play.m3u8"), files, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, target);
            return target;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static void WriteImage(ArtworkAsset? art, string path)
    {
        if (art is null) return;
        using var stream = File.Create(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(art.Preview, null, null, null));
        encoder.Save(stream);
    }
}
