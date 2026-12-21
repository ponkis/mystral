using System.IO;
using System.Windows.Media.Imaging;
using Mystral.Models;

namespace Mystral.Services;

internal sealed record LibraryTrack(string SourcePath, DateTime SavedAt, string Title, string Artist,
    string Album, TimeSpan Duration, BitmapSource? Cover)
{
    public string Length => $"{(int)Duration.TotalMinutes}:{Duration.Seconds:00}";

    public bool Matches(string query) =>
        Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Artist.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Album.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Path.GetFileName(SourcePath).Contains(query, StringComparison.CurrentCultureIgnoreCase);

    public void CheckUnchanged()
    {
        if (File.GetLastWriteTimeUtc(SourcePath) != SavedAt
            || File.GetAttributes(SourcePath).HasFlag(FileAttributes.ReparsePoint)
            || File.GetAttributes(Path.GetDirectoryName(SourcePath)!).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException(Loc.Get("LibraryChanged"));
    }
}

internal static class DownloadLibrary
{
    internal static string Root(DownloadSettings settings) =>
        string.IsNullOrWhiteSpace(settings.Folder) ? AudioDownloadService.DefaultFolder : settings.Folder;

    // Mystral writes either directly to the root or one artist directory below it.
    internal static (List<LibraryTrack> Tracks, int Skipped) Scan(DownloadSettings settings, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        List<LibraryTrack> tracks = [];
        int skipped = 0;
        var root = Root(settings);
        if (!Path.IsPathFullyQualified(root)) throw new DirectoryNotFoundException();
        if (root == AudioDownloadService.DefaultFolder && !Directory.Exists(root)) return (tracks, skipped);
        var options = new EnumerationOptions { IgnoreInaccessible = false };
        var folder = new DirectoryInfo(root);
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new DirectoryNotFoundException();
        ScanFolder(folder);
        if (settings.IsLibrary)
        {
            foreach (var artist in folder.EnumerateDirectories("*", options))
            {
                token.ThrowIfCancellationRequested();
                if (artist.Name.StartsWith(".mystral-", StringComparison.OrdinalIgnoreCase)
                    || artist.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                try { ScanFolder(artist); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { skipped++; }
            }
        }
        tracks.Sort((a, b) => b.SavedAt.CompareTo(a.SavedAt));
        return (tracks, skipped);

        void ScanFolder(DirectoryInfo directory)
        {
            foreach (var file in directory.EnumerateFiles("*", options))
            {
                token.ThrowIfCancellationRequested();
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    || file.Name.StartsWith(".mystral-", StringComparison.OrdinalIgnoreCase)
                    || file.Name.EndsWith(".mystral" + file.Extension, StringComparison.OrdinalIgnoreCase)
                    || !(file.Extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
                        || file.Extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))) continue;
                try { tracks.Add(Read(file)); }
                catch (Exception ex) when (ex is not OperationCanceledException) { skipped++; }
            }
        }
    }

    // A batch draft contains only shared overrides. Keep each song's identity,
    // lyrics, track numbers, ratings and original picture unless explicitly changed.
    internal static bool ApplySharedEdits(BurnTrackDraft draft, BurnTrackDraft changes)
    {
        var changed = false;
        draft.CoverArtworkWasCropped = false;
        draft.AlbumArtist = Merge(draft.AlbumArtist, changes.AlbumArtist);
        draft.Artist = Merge(draft.Artist, changes.Artist);
        draft.Album = Merge(draft.Album, changes.Album);
        draft.Genre = Merge(draft.Genre, changes.Genre);
        draft.Year = Merge(draft.Year, changes.Year);
        if (changes.CoverArtworkChanged)
        {
            draft.CoverArtwork = changes.CoverArtwork;
            draft.CoverArtworkChanged = true;
            changed = true;
        }
        return changed;

        string Merge(string original, string value)
        {
            if (string.IsNullOrWhiteSpace(value) || original == value.Trim()) return original;
            changed = true;
            return value.Trim();
        }
    }

    internal static LibraryTrack Read(FileInfo file)
    {
        var savedAt = file.LastWriteTimeUtc;
        var audio = AudioTagService.OpenTrack(file.FullName);
        var (title, artist) = Identify(file.FullName, audio.Title, audio.Artist);
        return new(file.FullName, savedAt, title, artist, audio.Album?.Trim() ?? "",
            TimeSpan.FromMilliseconds(audio.DurationMs), Thumbnail(audio));
    }

    // Untagged downloads use “artist — title”, optionally followed by a copy number.
    internal static (string Title, string Artist) Identify(string path, string? title, string? artist)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var separator = name.IndexOf(" — ", StringComparison.Ordinal);
        if (separator > 0)
        {
            if (string.IsNullOrWhiteSpace(artist)) artist = name[..separator];
            name = name[(separator + 3)..];
            var suffix = name.LastIndexOf(" (", StringComparison.Ordinal);
            if (suffix > 0 && name.EndsWith(')')
                && int.TryParse(name[(suffix + 2)..^1], out var n) && n is >= 2 and < 1000)
                name = name[..suffix];
        }
        return (string.IsNullOrWhiteSpace(title) ? name : title.Trim(), artist?.Trim() ?? "");
    }

    private static BitmapSource? Thumbnail(ATL.Track audio)
    {
        try
        {
            var cover = AudioTagService.FindPicture(audio, ATL.PictureInfo.PIC_TYPE.Front, true);
            if (cover?.PictureData is not { Length: > 0 } bytes) return null;
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 36;
            image.StreamSource = stream;
            image.EndInit();
            // Detach from the encoded picture stream before keeping the row.
            var thumbnail = new WriteableBitmap(image);
            thumbnail.Freeze();
            return thumbnail;
        }
        catch (Exception) { return null; }
    }
}
