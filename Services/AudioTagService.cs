using System.Globalization;
using System.IO;
using ATL.AudioData;
using Mystral.Models;
using Mystral.Parsing;

namespace Mystral.Services;

public sealed class AudioTagService
{
    private const int CopyBufferSize = 1024 * 1024;
    private const int MaxSuggestedFileNameLength = 255;

    // Disc/CD art is stored in a private tag field instead of an embedded picture.
    // An embedded picture is always eligible to be shown as the album cover by
    // players (they fall back to any picture when no front cover exists), so the
    // disc art would leak as the cover. A custom field is never rendered, yet
    // Mystral can still read it back for its jewel-case/disc view.
    private const string DiscArtworkField = "MYSTRAL_DISC_ART";

    static AudioTagService()
    {
        ATL.Settings.UseFileNameWhenNoTitle = false;
        ATL.Settings.NullAbsentValues = true;
    }

    internal static ATL.Track OpenTrack(string path, CancellationToken cancellationToken = default)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan))
        {
            var reader = AudioDataIOFactory.GetInstance().GetFromStream(stream);
            if (reader.AudioFormat.DataFormat.ID == ATL.Format.UNKNOWN_FORMAT.ID)
            {
                throw new InvalidDataException(Loc.Get("TheSelectedFileDoesNotHaveA"));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var track = new ATL.Track(path);
        if (track.TechnicalInformation.AudioDataSize <= 0 || track.DurationMs <= 0)
        {
            throw new InvalidDataException(Loc.Get("TheSelectedFileDoesNotContainValid"));
        }
        return track;
    }

    public Task<BurnTrackDraft> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        return Task.Run(() => Read(fullPath, cancellationToken), cancellationToken);
    }

    public static string CreateSuggestedOutputFileName(BurnTrackDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        return SafeName(draft.Title, Path.GetExtension(draft.SourcePath), MaxSuggestedFileNameLength);
    }

    internal static string SafeName(string value, string extension, int maxLength)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();
        var title = new string(value
            .Trim()
            .Select(character => character < ' ' || invalidCharacters.Contains(character) ? '_' : character)
            .ToArray())
            .Trim()
            .TrimEnd('.', ' ');

        if (title.Length == 0)
        {
            title = "Untitled";
        }

        if (IsReservedWindowsFileName(title))
        {
            title = $"_{title}";
        }

        var maximumTitleLength = Math.Max(1, maxLength - extension.Length);
        if (title.Length > maximumTitleLength)
        {
            title = title[..maximumTitleLength].TrimEnd('.', ' ');
        }

        return $"{title}{extension}";
    }

    public async Task SaveCopyAsync(
        BurnTrackDraft draft,
        string destinationPath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var sourcePath = Path.GetFullPath(draft.SourcePath);
        var destination = Path.GetFullPath(destinationPath);
        if (string.Equals(sourcePath, destination, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(Loc.Get("ChooseADifferentFileSoTheOriginal"));
        }

        var sourceExtension = Path.GetExtension(sourcePath);
        if (!string.Equals(sourceExtension, Path.GetExtension(destination), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(Loc.Get("TheSavedCopyMustKeepTheOriginal", sourceExtension));
        }

        ValidateDraft(draft);

        var destinationDirectory = Path.GetDirectoryName(destination)
            ?? throw new InvalidOperationException(Loc.Get("TheDestinationFolderIsInvalid"));
        Directory.CreateDirectory(destinationDirectory);
        var temporaryPath = Path.Combine(
            destinationDirectory,
            $".{Path.GetFileNameWithoutExtension(destination)}.{Guid.NewGuid():N}.mystral{sourceExtension}");

        try
        {
            await CopyWithProgressAsync(sourcePath, temporaryPath, progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var track = new ATL.Track(temporaryPath);
                ApplyDraft(track, draft);
                var tagProgress = progress is null
                    ? null
                    : new Progress<float>(value => progress.Report(0.76 + (Math.Clamp(value, 0, 1) * 0.24)));
                // A WAV with only a RIFF INFO chunk otherwise loses pictures,
                // album artist, track totals and custom ratings on save.
                var tagType = sourceExtension.Equals(".wav", StringComparison.OrdinalIgnoreCase)
                    ? MetaDataIOFactory.TagType.ID3V2
                    : MetaDataIOFactory.TagType.ANY;
                if (!await track.SaveAsync(tagType, tagProgress))
                {
                    throw new IOException(Loc.Get("TheSelectedAudioFormatCouldNotSave"));
                }
            }
            catch (Exception ex) when (IsAudioParsingFailure(ex))
            {
                throw new InvalidDataException(Loc.Get("TheAudioCopyCouldNotAcceptThe"), ex);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destination, overwrite: true);
            progress?.Report(1);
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

    internal async Task ReplaceAsync(BurnTrackDraft draft, DateTime savedAt, CancellationToken token)
    {
        var file = draft.SourcePath;
        var copy = Path.Combine(Path.GetDirectoryName(file)!, $".mystral-{Guid.NewGuid():N}{Path.GetExtension(file)}");
        try
        {
            await SaveCopyAsync(draft, copy, cancellationToken: token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (File.GetLastWriteTimeUtc(file) != savedAt) throw new IOException(Loc.Get("DownloadChanged"));
            File.Replace(copy, file, null);
        }
        finally { File.Delete(copy); }
    }

    private BurnTrackDraft Read(string path, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(Loc.Get("TheSelectedAudioFileNoLongerExists"), path);
            }

            var track = OpenTrack(path, cancellationToken);
            var cover = LoadEmbeddedArtwork(
                track,
                ATL.PictureInfo.PIC_TYPE.Front,
                fallbackToAnyPicture: true,
                cancellationToken,
                out var coverPictureType);
            var squareCover = cover == null ? null : ImageArtworkLoader.CropCover(cover);
            var disc = LoadDiscArtwork(track, cancellationToken);
            var (unsynchronizedLyrics, synchronizedLyrics) = LoadLyrics(track);
            var rating = ReadStars(track, "MYSTRAL_TRACK_RATING")
                ?? Math.Clamp((int)Math.Round((track.Popularity ?? 0) * 5), 0, 5);
            return new BurnTrackDraft
            {
                SourcePath = path,
                AlbumArtist = track.AlbumArtist?.Trim() ?? string.Empty,
                Rating = rating,
                OriginalRating = rating,
                ArtistRating = ReadStars(track, "MYSTRAL_ARTIST_RATING") ?? 0,
                AlbumRating = ReadStars(track, "MYSTRAL_ALBUM_RATING") ?? 0,
                Title = track.Title?.Trim() ?? string.Empty,
                Artist = track.Artist?.Trim() ?? string.Empty,
                Genre = track.Genre?.Trim() ?? string.Empty,
                Year = FormatYear(track),
                Album = track.Album?.Trim() ?? string.Empty,
                TrackNumber = track.TrackNumberStr?.Trim()
                    ?? track.TrackNumber?.ToString(CultureInfo.InvariantCulture)
                    ?? string.Empty,
                TrackTotal = track.TrackTotal?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                UnsynchronizedLyrics = unsynchronizedLyrics,
                SynchronizedLyrics = synchronizedLyrics,
                Isrc = track.ISRC?.Trim() ?? string.Empty,
                Duration = TimeSpan.FromMilliseconds(track.DurationMs),
                CoverArtwork = squareCover,
                CoverArtworkWasCropped = squareCover != cover,
                DiscArtwork = disc,
                CoverArtworkOriginalType = coverPictureType,
                CoverArtworkOriginalData = cover?.Data
            };
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception ex) when (IsAudioParsingFailure(ex))
        {
            throw new InvalidDataException(Loc.Get("TheSelectedFileHasARecognizedAudio"), ex);
        }
    }

    private static bool IsAudioParsingFailure(Exception exception)
    {
        return exception is ArgumentException
            or ArithmeticException
            or EndOfStreamException
            or FormatException
            or IndexOutOfRangeException
            or InvalidOperationException
            or KeyNotFoundException
            or NotSupportedException
            or NullReferenceException;
    }

    internal static ATL.PictureInfo? FindPicture(ATL.Track track, ATL.PictureInfo.PIC_TYPE type, bool fallbackToAnyPicture) =>
        track.EmbeddedPictures.FirstOrDefault(item => item.PicType == type)
        ?? (fallbackToAnyPicture ? track.EmbeddedPictures.FirstOrDefault(item => item.PicType != ATL.PictureInfo.PIC_TYPE.CD) : null);

    private static ArtworkAsset? LoadEmbeddedArtwork(
        ATL.Track track,
        ATL.PictureInfo.PIC_TYPE type,
        bool fallbackToAnyPicture,
        CancellationToken cancellationToken,
        out ATL.PictureInfo.PIC_TYPE? loadedPictureType)
    {
        loadedPictureType = null;
        var picture = FindPicture(track, type, fallbackToAnyPicture);

        if (picture?.PictureData is not { Length: > 0 } data)
        {
            return null;
        }

        try
        {
            var artwork = ImageArtworkLoader.Load(data.ToArray(), cancellationToken);
            loadedPictureType = picture.PicType;
            return artwork;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static async Task CopyWithProgressAsync(
        string sourcePath,
        string destinationPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        await using var source = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            CopyBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var destination = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            CopyBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        var buffer = new byte[CopyBufferSize];
        long copied = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            copied += read;
            if (source.Length > 0)
            {
                progress?.Report((copied / (double)source.Length) * 0.75);
            }
        }

        await destination.FlushAsync(cancellationToken);
    }

    private static int? ReadStars(ATL.Track track, string key)
    {
        foreach (var field in track.AdditionalFields)
        {
            if (field.Key.EndsWith(key, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(field.Value, out var stars) && stars is >= 0 and <= 5)
                return stars;
        }
        return null;
    }

    private static void WriteStars(ATL.Track track, string key, int stars)
    {
        foreach (var existing in track.AdditionalFields.Keys
            .Where(k => k.EndsWith(key, StringComparison.OrdinalIgnoreCase)).ToArray())
            track.AdditionalFields.Remove(existing);
        if (stars > 0)
            track.AdditionalFields[key] = stars.ToString(CultureInfo.InvariantCulture);
    }

    private static void ApplyDraft(ATL.Track track, BurnTrackDraft draft)
    {
        if (draft.Rating != draft.OriginalRating)
        {
            track.Popularity = draft.Rating == 0 ? null : draft.Rating / 5f;
            WriteStars(track, "MYSTRAL_TRACK_RATING", draft.Rating);
        }
        WriteStars(track, "MYSTRAL_ARTIST_RATING", draft.ArtistRating);
        WriteStars(track, "MYSTRAL_ALBUM_RATING", draft.AlbumRating);
        track.AlbumArtist = draft.AlbumArtist.Trim();
        track.Title = draft.Title.Trim();
        track.Artist = draft.Artist.Trim();
        track.Genre = draft.Genre.Trim();
        track.Album = draft.Album.Trim();
        track.TrackNumberStr = draft.TrackNumber.Trim();
        track.TrackTotal = ParseTrackTotal(draft.TrackTotal, draft.TrackNumber);
        if (FormatYear(track) != draft.Year.Trim()) ApplyYear(track, draft.Year);

        if (draft.CoverArtworkChanged || draft.CoverArtworkWasCropped)
        {
            ReplacePicture(
                track,
                draft.CoverArtwork?.Data,
                ATL.PictureInfo.PIC_TYPE.Front,
                draft.CoverArtworkOriginalType,
                draft.CoverArtworkOriginalData);
        }

        if (draft.DiscArtworkChanged)
        {
            WriteDiscArtwork(track, draft.DiscArtwork?.Data);
        }

        if (draft.LyricsChanged)
        {
            WriteLyrics(track, draft);
        }
    }

    private static (string Unsynchronized, string Synchronized) LoadLyrics(ATL.Track track)
    {
        var unsynchronized = new List<string>();
        var synchronized = new List<string>();

        foreach (var lyrics in track.Lyrics.Where(item =>
            !item.IsMarkedForRemoval
            && item.ContentType == ATL.LyricsInfo.LyricsType.LYRICS))
        {
            var rawText = NormalizeLyricsText(lyrics.UnsynchronizedLyrics);
            var hasSynchronizedPhrases = lyrics.SynchronizedLyrics.Count > 0;
            var rawTextIsLrc = LrcParser.Parse(rawText).Count > 0;

            if (rawText.Length > 0)
            {
                if (rawTextIsLrc)
                {
                    synchronized.Add(rawText);
                }
                else
                {
                    unsynchronized.Add(rawText);
                }
            }

            if (hasSynchronizedPhrases && !rawTextIsLrc)
            {
                var formatted = FormatSynchronizedLyrics(lyrics.SynchronizedLyrics);
                if (formatted.Length > 0)
                {
                    synchronized.Add(formatted);
                }
            }
        }

        return (
            string.Join("\n\n", unsynchronized),
            string.Join("\n\n", synchronized));
    }

    private static void WriteLyrics(ATL.Track track, BurnTrackDraft draft)
    {
        // Editing the lyric text replaces lyrical entries but keeps unrelated
        // timed metadata such as transcription, events, chords, or trivia.
        var lyricsEntries = track.Lyrics
            .Where(item => !item.IsMarkedForRemoval
                && item.ContentType != ATL.LyricsInfo.LyricsType.LYRICS)
            .Select(item => new ATL.LyricsInfo(item))
            .ToList();
        var unsynchronized = NormalizeLyricsText(draft.UnsynchronizedLyrics);
        if (!string.IsNullOrWhiteSpace(unsynchronized))
        {
            lyricsEntries.Add(new ATL.LyricsInfo
            {
                ContentType = ATL.LyricsInfo.LyricsType.LYRICS,
                Description = "Mystral unsynchronized lyrics",
                LanguageCode = "und",
                UnsynchronizedLyrics = unsynchronized
            });
        }

        var synchronized = NormalizeLyricsText(draft.SynchronizedLyrics);
        if (!string.IsNullOrWhiteSpace(synchronized))
        {
            var lyrics = new ATL.LyricsInfo
            {
                ContentType = ATL.LyricsInfo.LyricsType.LYRICS,
                Description = "Mystral synchronized lyrics",
                LanguageCode = "und",
                Format = ATL.LyricsInfo.LyricsFormat.LRC
            };
            foreach (var line in LrcParser.Parse(synchronized))
            {
                var timestamp = (int)Math.Clamp(line.Time.TotalMilliseconds, 0, int.MaxValue);
                lyrics.SynchronizedLyrics.Add(new ATL.LyricsInfo.LyricsPhrase(timestamp, line.Text));
            }
            lyricsEntries.Add(lyrics);
        }

        track.Lyrics = lyricsEntries;
    }

    internal static (bool ShouldReplace, string Unsynchronized, string Synchronized)
        CreateFetchedLyricsReplacement(LyricsResult? result)
    {
        if (result?.Status is not (
                LyricsStatus.Synced
                or LyricsStatus.Plain
                or LyricsStatus.Instrumental
                or LyricsStatus.NotFound))
        {
            return (false, string.Empty, string.Empty);
        }

        if (result.Status is LyricsStatus.Instrumental or LyricsStatus.NotFound)
        {
            return (true, string.Empty, string.Empty);
        }

        var unsynchronized = NormalizeLyricsText(result.PlainText);
        if (string.IsNullOrWhiteSpace(unsynchronized) && result.PlainLines.Count > 0)
        {
            unsynchronized = NormalizeLyricsText(string.Join("\n", result.PlainLines));
        }

        if (string.IsNullOrWhiteSpace(unsynchronized))
        {
            unsynchronized = string.Empty;
        }

        var synchronized = string.Empty;
        if (result.Status == LyricsStatus.Synced)
        {
            synchronized = NormalizeLyricsText(result.SyncedText);
            if (string.IsNullOrWhiteSpace(synchronized))
            {
                synchronized = FormatLrc(result.SyncedLines);
            }

            if (string.IsNullOrWhiteSpace(synchronized))
            {
                synchronized = string.Empty;
            }
        }

        return (true, unsynchronized, synchronized);
    }

    private static string FormatLrc(IEnumerable<LyricLine> lines)
    {
        return string.Join("\n", lines.Select(line =>
        {
            var totalMinutes = Math.Max(0, (int)Math.Floor(line.Time.TotalMinutes));
            var seconds = Math.Max(0, line.Time.TotalSeconds - (totalMinutes * 60));
            return $"[{totalMinutes:00}:{seconds.ToString("00.00", CultureInfo.InvariantCulture)}]{line.Text}";
        }));
    }

    private static string FormatSynchronizedLyrics(
        IEnumerable<ATL.LyricsInfo.LyricsPhrase> phrases)
    {
        return string.Join("\n", phrases
            .OrderBy(phrase => phrase.TimestampStart)
            .Select(phrase =>
            {
                var time = TimeSpan.FromMilliseconds(Math.Max(0, phrase.TimestampStart));
                var totalMinutes = (int)Math.Floor(time.TotalMinutes);
                var seconds = time.TotalSeconds - (totalMinutes * 60);
                return $"[{totalMinutes:00}:{seconds.ToString("00.00", CultureInfo.InvariantCulture)}]{phrase.Text}";
            }));
    }

    private static string NormalizeLyricsText(string? value)
    {
        return string.IsNullOrEmpty(value)
            ? string.Empty
            : value
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n');
    }

    private static void WriteDiscArtwork(ATL.Track track, byte[]? data)
    {
        // Drop any legacy embedded CD picture so previously-burned files stop
        // exposing the disc art as a cover the moment they are saved again.
        foreach (var existing in track.EmbeddedPictures
            .Where(item => item.PicType == ATL.PictureInfo.PIC_TYPE.CD)
            .ToArray())
        {
            track.EmbeddedPictures.Remove(existing);
        }

        if (data is { Length: > 0 })
        {
            track.AdditionalFields[DiscArtworkField] = Convert.ToBase64String(data);
        }
        else
        {
            track.AdditionalFields.Remove(DiscArtworkField);
        }
    }

    private static ArtworkAsset? LoadDiscArtwork(ATL.Track track, CancellationToken cancellationToken)
    {
        // Preferred storage: the private Mystral field written by WriteDiscArtwork.
        if (TryGetDiscArtworkField(track, out var encoded))
        {
            try
            {
                var bytes = Convert.FromBase64String(encoded);
                if (bytes.Length > 0)
                {
                    return ImageArtworkLoader.Load(bytes, cancellationToken);
                }
            }
            catch (FormatException)
            {
            }
            catch (InvalidDataException)
            {
            }
        }

        // Legacy files store the disc art as an embedded CD picture; keep reading it
        // so nothing is lost until the file is saved again in the new layout.
        return LoadEmbeddedArtwork(
            track,
            ATL.PictureInfo.PIC_TYPE.CD,
            fallbackToAnyPicture: false,
            cancellationToken,
            out _);
    }

    private static bool TryGetDiscArtworkField(ATL.Track track, out string value)
    {
        if (track.AdditionalFields.TryGetValue(DiscArtworkField, out var direct)
            && !string.IsNullOrEmpty(direct))
        {
            value = direct;
            return true;
        }

        // Some containers namespace or case-fold custom keys (e.g. MP4 freeform
        // atoms), so fall back to a tolerant match on the field name.
        foreach (var field in track.AdditionalFields)
        {
            if (!string.IsNullOrEmpty(field.Value)
                && field.Key.Contains(DiscArtworkField, StringComparison.OrdinalIgnoreCase))
            {
                value = field.Value;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static void ApplyYear(ATL.Track track, string value)
    {
        var year = ParseYear(value);
        track.Date = null;
        track.Year = year;
    }

    internal static void ValidateDraft(BurnTrackDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.Rating is < 0 or > 5 || draft.AlbumRating is < 0 or > 5 || draft.ArtistRating is < 0 or > 5)
            throw new InvalidDataException(Loc.Get("RatingsMustBeBetweenZeroAndFive"));
        ValidateFieldLength(Loc.Get("AlbumArtist"), draft.AlbumArtist, BurnTrackDraft.MaxArtistLength);
        ValidateFieldLength(Loc.Get("Title"), draft.Title, BurnTrackDraft.MaxTitleLength);
        ValidateFieldLength(Loc.Get("Artist"), draft.Artist, BurnTrackDraft.MaxArtistLength);
        ValidateFieldLength(Loc.Get("Album"), draft.Album, BurnTrackDraft.MaxAlbumLength);
        ValidateFieldLength(Loc.Get("Genre"), draft.Genre, BurnTrackDraft.MaxGenreLength);
        ValidateFieldLength(Loc.Get("Year"), draft.Year, BurnTrackDraft.MaxYearLength);
        ValidateFieldLength(Loc.Get("TrackNumber"), draft.TrackNumber, BurnTrackDraft.MaxTrackNumberLength);
        ValidateFieldLength(Loc.Get("TrackCount"), draft.TrackTotal, BurnTrackDraft.MaxTrackTotalLength);
        ValidateFieldLength(Loc.Get("UnsynchronizedLyrics"), draft.UnsynchronizedLyrics, BurnTrackDraft.MaxLyricsLength);
        ValidateFieldLength(Loc.Get("SynchronizedLyrics"), draft.SynchronizedLyrics, BurnTrackDraft.MaxLyricsLength);
        if (!string.IsNullOrWhiteSpace(draft.SynchronizedLyrics)
            && LrcParser.Parse(draft.SynchronizedLyrics).Count == 0)
        {
            throw new InvalidDataException(
                Loc.Get("SynchronizedLyricsMustUseLRCTimestampsSuch"));
        }
        _ = ParseYear(draft.Year);
        var trackNumber = ParseTrackNumber(draft.TrackNumber);
        _ = ParseTrackTotal(draft.TrackTotal, trackNumber);
    }

    private static void ValidateFieldLength(string fieldName, string value, int maximumLength)
    {
        if (value.Length > maximumLength)
        {
            throw new InvalidDataException(Loc.Get("CannotBeLongerThanCharacters", fieldName, maximumLength));
        }
    }

    private static int? ParseYear(string value)
    {
        var yearText = value.Trim();
        if (yearText.Length == 0)
        {
            return null;
        }

        if (yearText.Length == 4
            && int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            && year is >= 1 and <= 9999)
        {
            return year;
        }

        throw new InvalidDataException(Loc.Get("YearMustContainExactlyFourDigits"));
    }

    private static int? ParseTrackNumber(string value)
    {
        return ParseTrackValue(value, Loc.Get("TrackNumber"));
    }

    private static int? ParseTrackTotal(string value, string trackNumber)
    {
        return ParseTrackTotal(value, ParseTrackNumber(trackNumber));
    }

    private static int? ParseTrackTotal(string value, int? trackNumber)
    {
        var total = ParseTrackValue(value, Loc.Get("TrackCount"));

        if (trackNumber is { } number && total is { } count && number > count)
        {
            throw new InvalidDataException(Loc.Get("TrackNumberCannotBeGreaterThanThe"));
        }

        return total;
    }

    private static int? ParseTrackValue(string value, string fieldName)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || parsed is < 1 or > BurnTrackDraft.MaxTrackValue)
        {
            throw new InvalidDataException(
                Loc.Get("MustBeAWholeNumberFrom1", fieldName, BurnTrackDraft.MaxTrackValue));
        }

        return parsed;
    }

    private static bool IsReservedWindowsFileName(string fileName)
    {
        var name = fileName.Split('.')[0];
        if (name.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || name.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || name.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || name.Equals("NUL", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return name.Length == 4
            && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
            && name[3] is >= '1' and <= '9';
    }

    private static string FormatYear(ATL.Track track)
    {
        var year = track.Year ?? track.Date?.Year;
        return year?.ToString("0000", CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static void ReplacePicture(
        ATL.Track track,
        byte[]? data,
        ATL.PictureInfo.PIC_TYPE type,
        ATL.PictureInfo.PIC_TYPE? originalFallbackType = null,
        byte[]? originalFallbackData = null)
    {
        if (data is null
            && originalFallbackType is { } fallbackType
            && fallbackType != type
            && originalFallbackData is { Length: > 0 })
        {
            var fallback = track.EmbeddedPictures.FirstOrDefault(item =>
                item.PicType == fallbackType
                && item.PictureData is { Length: > 0 } pictureData
                && pictureData.AsSpan().SequenceEqual(originalFallbackData));
            if (fallback is not null)
            {
                track.EmbeddedPictures.Remove(fallback);
            }
        }

        foreach (var existing in track.EmbeddedPictures.Where(item => item.PicType == type).ToArray())
        {
            track.EmbeddedPictures.Remove(existing);
        }

        if (data is { Length: > 0 })
        {
            var picture = ATL.PictureInfo.fromBinaryData(data, type);
            if (type == ATL.PictureInfo.PIC_TYPE.Front)
            {
                // The front cover must stay the first embedded picture. Players and
                // shells that pick album art by frame order (Windows Explorer, many
                // phones and car head units) show the first picture, so appending a
                // replaced cover after an existing CD/disc picture made the disc art
                // display as the cover. Inserting keeps the cover first regardless of
                // which artwork changed.
                track.EmbeddedPictures.Insert(0, picture);
            }
            else
            {
                track.EmbeddedPictures.Add(picture);
            }
        }
    }
}
