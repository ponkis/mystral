using System.IO;
using System.Net.Http;
using Mystral.Models;

namespace Mystral.Services;

internal sealed class DownloadMetadataService(MusicBrainzService music, LyricsService lyrics, ItunesCoverArtService? itunes = null)
{
    internal async Task<MusicBrainzTrackData?> LookupAsync(MediaSnapshot track, CancellationToken token)
    {
        var query = LastFmMetadataCleaner.CreateQuery(AudioDownloadService.NormalizeTrack(track));
        if (query.TrackName.Length == 0 || query.ArtistName.Length == 0) return null;

        MusicBrainzTrackData? data = null;
        var canFallback = itunes != null && query.AlbumName.Length > 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (canFallback) timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            data = await music.FetchTrackDataAsync(new MusicBrainzTrackQuery(query.TrackName, query.ArtistName,
                query.AlbumName, Duration: track.Duration), requireMatchingRelease: true, timeout.Token).ConfigureAwait(false);
            if (data != null && !MusicBrainzService.TitleMatches(data.Title, query.TrackName)) data = null;
        }
        catch (Exception ex) when (canFallback && !token.IsCancellationRequested
            && ex is HttpRequestException or IOException or OperationCanceledException)
        {
            // The player’s cover lookup independently matches the artist, song and release.
        }
        if (!canFallback || data?.CoverArtwork is { Length: > 0 }) return data;
        var art = await itunes!.FetchTrackCoverArtworkWithUrlAsync(query.TrackName, query.ArtistName,
            query.AlbumName, track.Duration, token).ConfigureAwait(false);
        if (art?.Data is not { Length: > 0 } bytes) return data;
        data ??= new MusicBrainzTrackData(query.TrackName, query.ArtistName, track.Genres.FirstOrDefault() ?? "",
            "", query.AlbumName, "", "", null, null);
        return data with { CoverArtwork = bytes, CoverOutcome = ArtworkFetchOutcome.Retrieved };
    }

    public async Task<bool> FetchMetadataAsync(MediaSnapshot track, string file, DateTime savedAt, CancellationToken token)
    {
        track = AudioDownloadService.NormalizeTrack(track);
        // Independent providers. A release miss must not discard a good lyric match, or vice versa.
        var detailsTask = TryFetchAsync(() => LookupAsync(track, token), token);
        var lyricsTask = TryFetchAsync<LyricsResult>(async () => await lyrics.GetLyricsAsync(track, token), token);
        var data = await detailsTask.ConfigureAwait(false);
        var result = await lyricsTask.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var replacement = AudioTagService.CreateFetchedLyricsReplacement(result);
        var haveLyrics = replacement.Unsynchronized.Length > 0 || replacement.Synchronized.Length > 0;
        if (data == null && !haveLyrics) throw new InvalidDataException();

        var tags = new AudioTagService();
        var draft = await tags.ReadAsync(file, token).ConfigureAwait(false);
        if (data != null)
        {
            draft.Title = data.Title;
            draft.Artist = data.Artist;
            draft.Album = data.Album;
            draft.Genre = data.Genre;
            draft.Year = data.Year;
            draft.TrackNumber = data.TrackNumber;
            draft.TrackTotal = data.TrackTotal;
            if (data.CoverArtwork is { Length: > 0 } art)
            {
                draft.CoverArtwork = await TryFetchAsync<ArtworkAsset>(async () =>
                    await new ImageArtworkLoader().LoadAsync(art, token), token).ConfigureAwait(false);
                draft.CoverArtworkChanged = draft.CoverArtwork != null;
            }
        }
        if (haveLyrics)
        {
            draft.UnsynchronizedLyrics = replacement.Unsynchronized;
            draft.SynchronizedLyrics = replacement.Synchronized;
            draft.LyricsChanged = true;
        }

        var copy = Path.Combine(Path.GetDirectoryName(file)!, $".mystral-{Guid.NewGuid():N}{Path.GetExtension(file)}");
        try
        {
            await tags.SaveCopyAsync(draft, copy, cancellationToken: token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (File.GetLastWriteTimeUtc(file) != savedAt) throw new IOException();
            File.Replace(copy, file, null);
            return data != null && (haveLyrics || result?.Status == LyricsStatus.Instrumental);
        }
        finally { File.Delete(copy); }
    }

    private static async Task<T?> TryFetchAsync<T>(Func<Task<T?>> fetch, CancellationToken token) where T : class
    {
        try { return await fetch().ConfigureAwait(false); }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
            return null;
        }
    }
}
