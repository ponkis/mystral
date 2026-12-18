using System.Windows;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class BurningWindow
{
    private sealed record Lookup(MusicBrainzTrackData? Metadata, LyricsResult? Lyrics, ArtworkAsset? Cover,
        ArtworkAsset? Disc, Exception? MetadataError, Exception? LyricsError, bool Canceled, string Provider);

    private async Task<Lookup> LookupAsync(BurnTrackDraft track, MusicBrainzTrackQuery lookupQuery, CancellationToken cancellationToken)
    {
        var lookupTitle = track.Title;
        var lookupArtist = track.Artist;
        var lookupAlbum = track.Album;
        var lyricsProvider = SettingsService.Settings.Behavior.BurnLyricsProvider;
        var (useMusicBrainzRefinement, targetLyricsProvider, providerLabel) = ResolveBurnLyricsStrategy(lyricsProvider);

        // A lost connection can stall each request until its own timeout and
        // retries stack up, so the whole fetch gets one overall deadline.
        using var fetchDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        fetchDeadline.CancelAfter(TimeSpan.FromSeconds(90));
        var fetchToken = fetchDeadline.Token;
        MusicBrainzTrackData? result = null;
        LyricsResult? lyricsResult = null;
        ArtworkAsset? fetchedCover = null;
        ArtworkAsset? fetchedDisc = null;
        Exception? metadataError = null;
        Exception? lyricsError = null;
        var wasCanceled = false;
        Task<LyricsResult>? directLyricsTask = !useMusicBrainzRefinement
            && !string.IsNullOrWhiteSpace(lookupTitle)
            ? _lyricsService.GetLyricsAsync(
                lookupTitle,
                lookupArtist,
                lookupAlbum,
                track.Duration,
                targetLyricsProvider,
                fetchToken)
            : null;
        try
        {
            result = await _musicBrainzService.FetchTrackDataAsync(
                lookupQuery,
                fetchToken);
            if (result?.CoverArtwork is { Length: > 0 } coverBytes)
            {
                var cover = await TryLoadFetchedArtworkAsync(coverBytes, fetchToken);
                if (cover != null)
                    fetchedCover = await Task.Run(() => ImageArtworkLoader.CropCover(cover), fetchToken);
            }

            if (result?.DiscArtwork is { Length: > 0 } discBytes)
            {
                fetchedDisc = await TryLoadFetchedArtworkAsync(discBytes, fetchToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            wasCanceled = true;
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
            wasCanceled = true;
        }
        catch (Exception ex)
        {
            metadataError = CreateFetchConnectionError("MusicBrainz", ex);
        }

        try
        {
            if (directLyricsTask is not null)
            {
                lyricsResult = await directLyricsTask;
            }
            else if (!fetchToken.IsCancellationRequested)
            {
                var lyricsTitle = useMusicBrainzRefinement
                    ? PreferFetched(result?.Title, lookupTitle)
                    : PreferFetched(lookupTitle, result?.Title ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(lyricsTitle))
                {
                    var lyricsArtist = useMusicBrainzRefinement
                        ? PreferFetched(result?.Artist, lookupArtist)
                        : PreferFetched(lookupArtist, result?.Artist ?? string.Empty);
                    var lyricsAlbum = useMusicBrainzRefinement
                        ? PreferFetched(result?.Album, lookupAlbum)
                        : PreferFetched(lookupAlbum, result?.Album ?? string.Empty);
                    lyricsResult = await _lyricsService.GetLyricsAsync(
                        lyricsTitle,
                        lyricsArtist,
                        lyricsAlbum,
                        track.Duration,
                        targetLyricsProvider,
                        fetchToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            wasCanceled = true;
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
            wasCanceled = true;
        }
        catch (Exception ex)
        {
            lyricsError = CreateFetchConnectionError(providerLabel, ex);
        }
        return new Lookup(result, lyricsResult, fetchedCover, fetchedDisc, metadataError, lyricsError, wasCanceled, providerLabel);
    }

    private void LoadOptions()
    {
        var behavior = SettingsService.Settings.Behavior;
        IndividualArtwork.IsChecked = behavior.AllowIndividualBurnArtwork;
        AutoFetch.IsChecked = behavior.AutomaticallyFetchBurnData;
        MissingOnly.IsChecked = !behavior.OverwriteBurnData;
        Overwrite.IsChecked = behavior.OverwriteBurnData;
    }

    private void FetchOptions_Click(object sender, RoutedEventArgs e)
    {
        var settings = SettingsService.Settings;
        try
        {
            SettingsService.Save(settings with
            {
                Behavior = settings.Behavior with
                {
                    AllowIndividualBurnArtwork = IndividualArtwork.IsChecked == true,
                    AutomaticallyFetchBurnData = AutoFetch.IsChecked == true,
                    OverwriteBurnData = Overwrite.IsChecked == true
                }
            });
        }
        catch (Exception ex)
        {
            LoadOptions();
            AppDialogWindow.ShowWarning(this, "Could not save burn settings", ex.Message);
        }
        UpdateArtworkAccess();
    }

    private Task FetchOnImportAsync() => SettingsService.Settings.Behavior.AutomaticallyFetchBurnData
        ? FetchCollectionAsync(automatic: true)
        : Task.CompletedTask;

    private async Task FetchCollectionAsync(bool automatic)
    {
        var overwrite = automatic && SettingsService.Settings.Behavior.OverwriteBurnData;
        if (!automatic)
        {
            var choice = AppDialogWindow.ShowQuestion(this, "Fetch all tracks",
                "Replace existing information with online matches?\n\nChoose No to fill only missing information.");
            if (choice == MessageBoxResult.Cancel) return;
            overwrite = choice == MessageBoxResult.Yes;
        }
        var tracks = _disc?.Tracks ?? new[] { _draft };
        var candidates = tracks.Select(track => (Track: track, Query: automatic && _disc != null
                ? _disc.ImportQuery(track) : MusicBrainzTrackQuery.FromDraft(track)))
            .Where(item => MusicBrainzService.HasSufficientLookupCriteria(item.Query)).ToList();
        if (candidates.Count == 0)
        {
            if (!automatic) AppDialogWindow.ShowWarning(this, "More details needed", "Enter a title or identifying album and track details first.");
            return;
        }

        var ratings = new Dictionary<(GlobeMusicEntityType, string, string), int>();
        var needCover = overwrite || _disc?.Details.CoverArtwork == null;
        var needDisc = overwrite || _disc?.Details.DiscArtwork == null;
        var matched = 0;
        var errors = 0;
        var completed = RunDiscOperation("Fetching media information", "Looking up tracks and ratings…", async (window, token) =>
        {
            for (var i = 0; i < candidates.Count; i++)
            {
                var (track, query) = candidates[i];
                token.ThrowIfCancellationRequested();
                window.SetProgress((double)i / candidates.Count, $"Track {i + 1} of {candidates.Count}   {track.Title}");
                var lookup = await LookupAsync(track, query, token);
                token.ThrowIfCancellationRequested();
                if (lookup.MetadataError != null || lookup.LyricsError != null) errors++;
                if (lookup.Metadata != null || lookup.Lyrics?.Status is LyricsStatus.Plain or LyricsStatus.Synced) matched++;
                var shared = _disc?.SharesArtwork(track) == true;
                var allowTrackArt = _disc == null || (!shared && IndividualArtwork.IsChecked == true);
                MergeLookup(track, lookup.Metadata, lookup.Lyrics, allowTrackArt ? lookup.Cover : null,
                    allowTrackArt ? lookup.Disc : null, overwrite, _disc != null);
                if (shared)
                {
                    var cd = _disc!.Details;
                    if (needCover && lookup.Cover != null)
                    {
                        cd.CoverArtwork = lookup.Cover;
                        needCover = false;
                    }
                    if (needDisc && lookup.Disc != null)
                    {
                        cd.DiscArtwork = lookup.Disc;
                        needDisc = false;
                    }
                }
                await ReadRatingsAsync(track, overwrite, ratings, token);
            }
        });

        if (_disc != null)
        {
            _disc.ReconcileFetchedData(overwrite);
            _discChanged |= matched > 0 || ratings.Values.Any(n => n > 0);
            foreach (var row in _rows) row.Refresh();
            RefreshList();
        }
        LoadDraftIntoEditor(_draft);
        await RefreshArtworkUiAsync();
        if (completed && (!automatic || errors > 0))
            AppDialogWindow.ShowConfirmation(this, "Fetch complete",
                $"Found information for {matched} of {candidates.Count} tracks."
                + (tracks.Count > candidates.Count ? " Add more details to search for the remaining songs." : "")
                + (errors > 0 ? " Some information could not be downloaded. Try again later." : ""));
    }

    internal static void MergeLookup(BurnTrackDraft t, MusicBrainzTrackData? data, LyricsResult? lyrics,
        ArtworkAsset? cover, ArtworkAsset? disc, bool overwrite, bool inDisc)
    {
        string Merge(string old, string incoming, int limit) =>
            (!overwrite && !string.IsNullOrWhiteSpace(old)) || string.IsNullOrWhiteSpace(incoming)
                ? old : incoming[..Math.Min(incoming.Length, limit)];
        if (data != null)
        {
            t.Title = Merge(t.Title, data.Title, BurnTrackDraft.MaxTitleLength);
            t.Artist = Merge(t.Artist, data.Artist, BurnTrackDraft.MaxArtistLength);
            t.Album = Merge(t.Album, data.Album, BurnTrackDraft.MaxAlbumLength);
            t.Genre = Merge(t.Genre, data.Genre, BurnTrackDraft.MaxGenreLength);
            t.Year = Merge(t.Year, data.Year, BurnTrackDraft.MaxYearLength);
            if (!inDisc)
            {
                t.TrackNumber = Merge(t.TrackNumber, data.TrackNumber, BurnTrackDraft.MaxTrackNumberLength);
                t.TrackTotal = Merge(t.TrackTotal, data.TrackTotal, BurnTrackDraft.MaxTrackTotalLength);
            }
        }
        if (cover != null && (overwrite || t.CoverArtwork == null)) t.CoverArtwork = cover;
        if (disc != null && (overwrite || t.DiscArtwork == null)) t.DiscArtwork = disc;
        var replacement = CreateFetchedLyricsReplacement(lyrics);
        t.UnsynchronizedLyrics = Merge(t.UnsynchronizedLyrics, replacement.Unsynchronized, BurnTrackDraft.MaxLyricsLength);
        t.SynchronizedLyrics = Merge(t.SynchronizedLyrics, replacement.Synchronized, BurnTrackDraft.MaxLyricsLength);
    }

    private async void ImportRatings_Click(object sender, RoutedEventArgs e)
    {
        SyncDraftFromForm();
        var ratings = new Dictionary<(GlobeMusicEntityType, string, string), int>();
        var before = _draft.Copy();
        var completed = RunDiscOperation("Getting ratings", "Checking your ratings on globe…",
            (_, token) => ReadRatingsAsync(_draft, true, ratings, token));
        if (EditingDisc) _disc!.ApplyChanges(before);
        LoadDraftIntoEditor(_draft);
        await RefreshArtworkUiAsync();
        if (completed && !ratings.Values.Any(n => n > 0))
            AppDialogWindow.ShowWarning(this, "Ratings", ratings.Count == 0
                ? "Could not retrieve ratings. Check the artist and your connection."
                : "No personal ratings were found for these details.");
    }

    private async Task ReadRatingsAsync(BurnTrackDraft track, bool overwrite,
        Dictionary<(GlobeMusicEntityType, string, string), int> cache, CancellationToken token)
    {
        if (!_globeConnectionService.State.CanShare) return;
        async Task<int> Read(GlobeMusicEntityType type, string artist, string name, int old)
        {
            if (artist.Length == 0 || name.Length == 0 || !overwrite && old != 0) return old;
            var key = (type, artist, name);
            if (!cache.TryGetValue(key, out var stars))
            {
                try
                {
                    var info = await _globeConnectionService.GetMusicInfoAsync(type, artist, name, token);
                    cache[key] = stars = info.Rating.Mine;
                }
                catch (Exception) when (!token.IsCancellationRequested) { return old; }
            }
            return stars is >= 1 and <= 5 ? stars : old;
        }

        track.Rating = await Read(GlobeMusicEntityType.Track, track.Artist, track.Title, track.Rating);
        track.ArtistRating = await Read(GlobeMusicEntityType.Artist, track.Artist, track.Artist, track.ArtistRating);
        var albumArtist = track.AlbumArtist.Length > 0 && track.AlbumArtist != "Various Artists"
            ? track.AlbumArtist : track.Artist;
        track.AlbumRating = await Read(GlobeMusicEntityType.Album, albumArtist, track.Album, track.AlbumRating);
    }
}
