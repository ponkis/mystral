using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Controls;

public partial class MusicInfoPanel
{
    private const int MaxGlobeMusicCacheEntries = 64;
    private static readonly ImageSource? GlobeSectionIconSource = TryLoadGlobeSectionIcon();

    private readonly Dictionary<string, GlobeMusicInfo> _globeMusicCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _globeMusicCacheOrder = new();
    private readonly GlobePageState _globeTrackPage = new(GlobeMusicEntityType.Track, "track");
    private readonly GlobePageState _globeArtistPage = new(GlobeMusicEntityType.Artist, "artist");
    private readonly GlobePageState _globeAlbumPage = new(GlobeMusicEntityType.Album, "album");
    private GlobeConnectionService? _globeConnectionService;
    private bool _showingGlobeFallbackTrackPage;
    private bool _showingGlobeFallbackArtistPage;
    private bool _showingGlobeFallbackAlbumPage;

    private bool IsGlobeLinked => _globeConnectionService?.State.IsLinked == true;

    private bool CanUseGlobeTrackFallback(MediaSnapshot snapshot) =>
        IsGlobeLinked
        && snapshot.HasSession
        && !string.IsNullOrWhiteSpace(snapshot.Artist)
        && !string.IsNullOrWhiteSpace(snapshot.Title);

    private bool CanUseGlobeArtistFallback(MediaSnapshot snapshot) =>
        IsGlobeLinked
        && snapshot.HasSession
        && !string.IsNullOrWhiteSpace(snapshot.Artist);

    private bool CanUseGlobeAlbumFallback(MediaSnapshot snapshot) =>
        IsGlobeLinked
        && snapshot.HasSession
        && !string.IsNullOrWhiteSpace(snapshot.Artist)
        && !string.IsNullOrWhiteSpace(snapshot.Album);

    private IEnumerable<GlobePageState> AllGlobePages()
    {
        yield return _globeTrackPage;
        yield return _globeArtistPage;
        yield return _globeAlbumPage;
    }

    private void AttachGlobeService(GlobeConnectionService? globeConnectionService)
    {
        if (ReferenceEquals(_globeConnectionService, globeConnectionService))
        {
            return;
        }

        if (_globeConnectionService is not null)
        {
            _globeConnectionService.StateChanged -= GlobeConnectionService_StateChanged;
        }

        _globeConnectionService = globeConnectionService;
        if (_globeConnectionService is not null)
        {
            _globeConnectionService.StateChanged += GlobeConnectionService_StateChanged;
        }
    }

    private void DetachGlobeService()
    {
        if (_globeConnectionService is not null)
        {
            _globeConnectionService.StateChanged -= GlobeConnectionService_StateChanged;
            _globeConnectionService = null;
        }
    }

    private void CancelGlobeLookups()
    {
        foreach (var page in AllGlobePages())
        {
            page.CancelOperations();
        }
    }

    private void DisposeGlobeLookups()
    {
        DetachGlobeService();
        foreach (var page in AllGlobePages())
        {
            page.Dispose();
        }

        _globeMusicCache.Clear();
        _globeMusicCacheOrder.Clear();
    }

    private void ResetGlobeMusicState()
    {
        foreach (var page in AllGlobePages())
        {
            page.Reset();
        }

        _showingGlobeFallbackTrackPage = false;
        _showingGlobeFallbackArtistPage = false;
        _showingGlobeFallbackAlbumPage = false;
    }

    private void ResetGlobeArtistState()
    {
        _globeArtistPage.Reset();
        _showingGlobeFallbackArtistPage = false;
    }

    private void GlobeConnectionService_StateChanged(object? sender, GlobeConnectionStateChangedEventArgs e)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(() => HandleGlobeStateChanged(e.State));
    }

    private void HandleGlobeStateChanged(GlobeConnectionState state)
    {
        if (!state.IsLinked)
        {
            _globeMusicCache.Clear();
            _globeMusicCacheOrder.Clear();
            foreach (var page in AllGlobePages())
            {
                page.CancelOperations();
                page.Info = null;
                page.IsOffline = false;
                page.LoadError = string.Empty;
                page.RatingError = string.Empty;
            }

            if (_showingGlobeFallbackTrackPage)
            {
                _showingGlobeFallbackTrackPage = false;
                TrackDetailsPanel.Children.Clear();
                _globeTrackPage.Slot = null;
                _globeTrackPage.RatingCard = null;
                if (_trackLookupFailure is { } failure)
                {
                    SetTrackStatus(failure.Message, isLoading: false, canRetry: failure.CanRetry);
                }
                else
                {
                    SetTrackStatus("No music information was found for this track.", isLoading: false, canRetry: true);
                }
            }
            else
            {
                RefreshGlobeSlot(_globeTrackPage);
            }

            if (_showingGlobeFallbackArtistPage)
            {
                _showingGlobeFallbackArtistPage = false;
                ArtistDetailsPanel.Children.Clear();
                _globeArtistPage.Slot = null;
                _globeArtistPage.RatingCard = null;
                SetArtistStatus("No artist information is available for this track.", isLoading: false, canRetry: false);
            }
            else
            {
                RefreshGlobeSlot(_globeArtistPage);
            }

            if (_showingGlobeFallbackAlbumPage)
            {
                _showingGlobeFallbackAlbumPage = false;
                AlbumDetailsPanel.Children.Clear();
                _globeAlbumPage.Slot = null;
                _globeAlbumPage.RatingCard = null;
                SetAlbumStatus("No album information is available for this track.", isLoading: false, canRetry: false);
            }
            else
            {
                RefreshGlobeSlot(_globeAlbumPage);
            }

            return;
        }

        if (!_isActive || !_isLoaded)
        {
            return;
        }

        RefreshGlobePagesForCurrentState(state, forceReloadMissing: true);
    }

    private void RefreshGlobePagesForCurrentState(GlobeConnectionState state, bool forceReloadMissing)
    {
        // Track tab
        if (_trackInfo is not null)
        {
            if (_globeTrackPage.Slot is null)
            {
                PopulateTrackDetails(_trackInfo);
            }

            RefreshOrUpdatePage(_globeTrackPage, _trackInfo.Artist, _trackInfo.Title, state, forceReloadMissing);
        }
        else if (_showingGlobeFallbackTrackPage && CanUseGlobeTrackFallback(_snapshot))
        {
            RefreshOrUpdatePage(_globeTrackPage, _snapshot.Artist, _snapshot.Title, state, forceReloadMissing);
        }
        else if (!string.IsNullOrEmpty(_trackLookupCompletedKey) && CanUseGlobeTrackFallback(_snapshot))
        {
            ShowGlobeFallbackTrackPage(_snapshot, _trackLookupGeneration);
        }

        // Artist tab
        var selectedArtist = GetSelectedArtistInfo();
        if (selectedArtist is not null)
        {
            if (_globeArtistPage.Slot is null && _trackInfo is not null)
            {
                PopulateArtistDetails(selectedArtist, _trackInfo.Artist);
            }

            RefreshOrUpdatePage(_globeArtistPage, selectedArtist.Name, selectedArtist.Name, state, forceReloadMissing);
        }
        else if (_showingGlobeFallbackArtistPage && CanUseGlobeArtistFallback(_snapshot))
        {
            RefreshOrUpdatePage(_globeArtistPage, _snapshot.Artist, _snapshot.Artist, state, forceReloadMissing);
        }
        else if (!string.IsNullOrEmpty(_trackLookupCompletedKey) && _trackInfo is null && CanUseGlobeArtistFallback(_snapshot))
        {
            ShowGlobeFallbackArtistPage(_snapshot, _trackLookupGeneration);
        }

        // Album tab
        if (_albumInfo is not null)
        {
            if (_globeAlbumPage.Slot is null)
            {
                PopulateAlbumDetails(_albumInfo);
            }

            RefreshOrUpdatePage(_globeAlbumPage, _albumInfo.Artist, _albumInfo.Title, state, forceReloadMissing);
        }
        else if (_showingGlobeFallbackAlbumPage && CanUseGlobeAlbumFallback(_snapshot))
        {
            RefreshOrUpdatePage(_globeAlbumPage, _snapshot.Artist, _snapshot.Album, state, forceReloadMissing);
        }
        else if (!string.IsNullOrEmpty(_trackLookupCompletedKey)
                 && (_trackInfo is null || string.IsNullOrWhiteSpace(_trackInfo.ReleaseId))
                 && CanUseGlobeAlbumFallback(_snapshot))
        {
            ShowGlobeFallbackAlbumPage(_snapshot, _trackLookupGeneration);
        }
    }

    private void RefreshOrUpdatePage(
        GlobePageState page,
        string artist,
        string name,
        GlobeConnectionState state,
        bool forceReloadMissing)
    {
        if (state.CanShare
            && (forceReloadMissing
                || page.Info is null
                || page.IsOffline
                || !string.IsNullOrWhiteSpace(page.LoadError)))
        {
            _ = LoadGlobeMusicInfoAsync(page, artist, name, _trackLookupGeneration, force: true);
        }
        else
        {
            page.IsOffline = !state.CanShare;
            RefreshGlobeSlot(page);
        }
    }

    private void RefreshGlobeInfoIfActive()
    {
        if (!_isActive || !_isLoaded || _globeConnectionService is not { } service || !service.State.IsLinked)
        {
            return;
        }

        RefreshGlobePagesForCurrentState(service.State, forceReloadMissing: true);
    }

    private MusicBrainzArtistInfo? GetSelectedArtistInfo()
    {
        var selectedId = (ArtistSelector.SelectedItem as MusicBrainzArtistCredit)?.ArtistId
            ?? _trackInfo?.ArtistCredits.FirstOrDefault()?.ArtistId;
        return !string.IsNullOrWhiteSpace(selectedId) && _artistCache.TryGetValue(selectedId, out var artist)
            ? artist
            : null;
    }

    private void ShowGlobeFallbackTrackPage(MediaSnapshot snapshot, int trackGeneration)
    {
        _showingGlobeFallbackTrackPage = true;
        PopulateFallbackGlobeTrackDetails(snapshot);
        SetTrackReady();
        _ = LoadGlobeMusicInfoAsync(_globeTrackPage, snapshot.Artist, snapshot.Title, trackGeneration);
    }

    private void ShowGlobeFallbackArtistPage(MediaSnapshot snapshot, int trackGeneration)
    {
        _showingGlobeFallbackArtistPage = true;
        PopulateFallbackGlobeArtistDetails(snapshot);
        SetArtistReady();
        _ = LoadGlobeMusicInfoAsync(_globeArtistPage, snapshot.Artist, snapshot.Artist, trackGeneration);
        _ = LoadArtistCatalogAsync(snapshot.Artist, snapshot.Artist, null, trackGeneration);
    }

    private void ShowGlobeFallbackAlbumPage(MediaSnapshot snapshot, int trackGeneration)
    {
        _showingGlobeFallbackAlbumPage = true;
        PopulateFallbackGlobeAlbumDetails(snapshot);
        SetAlbumReady();
        _ = LoadGlobeMusicInfoAsync(_globeAlbumPage, snapshot.Artist, snapshot.Album, trackGeneration);
    }

    private void PopulateFallbackGlobeTrackDetails(MediaSnapshot snapshot)
    {
        var scrollOffset = TrackScrollViewer.VerticalOffset;
        TrackDetailsPanel.Children.Clear();
        _globeTrackPage.RatingCard = null;

        AddSection(TrackDetailsPanel, "Track");
        AddDetail(TrackDetailsPanel, "Title", snapshot.Title, prominent: true);
        AddDetail(TrackDetailsPanel, "Artist", snapshot.Artist, prominent: true);
        AddDetail(TrackDetailsPanel, "Album", snapshot.Album, prominent: true);
        AddDetail(TrackDetailsPanel, "Length", FormatDuration(snapshot.Duration));

        _globeTrackPage.Slot = new StackPanel();
        TrackDetailsPanel.Children.Add(_globeTrackPage.Slot);
        RefreshGlobeSlot(_globeTrackPage);

        RestoreScrollOffset(TrackScrollViewer, scrollOffset);
    }

    private void PopulateFallbackGlobeArtistDetails(MediaSnapshot snapshot)
    {
        var scrollOffset = ArtistScrollViewer.VerticalOffset;
        ArtistDetailsPanel.Children.Clear();
        _globeArtistPage.RatingCard = null;

        AddSection(ArtistDetailsPanel, "Artist");
        AddDetail(ArtistDetailsPanel, "Name", snapshot.Artist, prominent: true);

        _globeArtistPage.Slot = new StackPanel();
        ArtistDetailsPanel.Children.Add(_globeArtistPage.Slot);
        RefreshGlobeSlot(_globeArtistPage);

        _artistTopSongsSlot = new StackPanel();
        ArtistDetailsPanel.Children.Add(_artistTopSongsSlot);

        _artistAlbumsSlot = new StackPanel();
        ArtistDetailsPanel.Children.Add(_artistAlbumsSlot);
        RenderArtistCatalogSlots(snapshot.Artist, null);

        UpdateArtistIdentity(snapshot.Artist);
        RestoreScrollOffset(ArtistScrollViewer, scrollOffset);
    }

    private void PopulateFallbackGlobeAlbumDetails(MediaSnapshot snapshot)
    {
        var scrollOffset = AlbumScrollViewer.VerticalOffset;
        AlbumDetailsPanel.Children.Clear();
        _globeAlbumPage.RatingCard = null;

        AddSection(AlbumDetailsPanel, "Album");
        AddDetail(AlbumDetailsPanel, "Title", snapshot.Album, prominent: true);
        AddDetail(AlbumDetailsPanel, "Artist", snapshot.Artist, prominent: true);

        _globeAlbumPage.Slot = new StackPanel();
        AlbumDetailsPanel.Children.Add(_globeAlbumPage.Slot);
        RefreshGlobeSlot(_globeAlbumPage);

        RestoreScrollOffset(AlbumScrollViewer, scrollOffset);
    }

    private async Task LoadGlobeMusicInfoAsync(
        GlobePageState page,
        string artist,
        string name,
        int trackGeneration,
        bool force = false)
    {
        var globeService = _globeConnectionService;
        if (!_isActive || globeService is null || !globeService.State.IsLinked)
        {
            RefreshGlobeSlot(page);
            return;
        }

        artist = artist?.Trim() ?? string.Empty;
        name = name?.Trim() ?? string.Empty;
        if (page.EntityType == GlobeMusicEntityType.Artist)
        {
            var resolved = name.Length > 0 ? name : artist;
            artist = resolved;
            name = resolved;
        }

        if (artist.Length == 0 || name.Length == 0)
        {
            page.Info = null;
            page.IsLoading = false;
            page.LoadError = string.Empty;
            RefreshGlobeSlot(page);
            return;
        }

        var targetKey = CreateGlobeMusicKey(page.EntityType, artist, name);
        var isNewTarget = !string.Equals(page.TargetKey, targetKey, StringComparison.OrdinalIgnoreCase);
        page.TargetKey = targetKey;
        page.TargetArtist = artist;
        page.TargetName = name;

        if (isNewTarget)
        {
            page.RatingError = string.Empty;
            page.LoadError = string.Empty;
            page.Info = _globeMusicCache.TryGetValue(targetKey, out var cached) ? cached : null;
        }
        else if (!force && page.Info is not null && !page.IsOffline && string.IsNullOrWhiteSpace(page.LoadError))
        {
            RefreshGlobeSlot(page);
            return;
        }

        if (!globeService.State.CanShare)
        {
            page.IsLoading = false;
            page.IsOffline = true;
            page.LoadError = string.Empty;
            RefreshGlobeSlot(page);
            return;
        }

        page.FetchCts?.Cancel();
        page.FetchCts?.Dispose();
        var cts = new CancellationTokenSource();
        page.FetchCts = cts;
        var generation = ++page.FetchGeneration;
        page.IsLoading = true;
        page.IsOffline = false;
        page.LoadError = string.Empty;
        RefreshGlobeSlot(page);

        bool IsStillCurrent() =>
            _isActive
            && !cts.IsCancellationRequested
            && ReferenceEquals(page.FetchCts, cts)
            && generation == page.FetchGeneration
            && trackGeneration == _trackLookupGeneration
            && string.Equals(page.TargetKey, targetKey, StringComparison.OrdinalIgnoreCase);

        try
        {
            var info = await globeService.GetMusicInfoAsync(page.EntityType, artist, name, cts.Token);
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsLoading = false;
            page.IsOffline = false;
            page.LoadError = string.Empty;
            page.Info = info;
            CacheGlobeMusicInfo(targetKey, info);
            RefreshGlobeSlot(page);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cts.IsCancellationRequested)
        {
        }
        catch (GlobeNotLinkedException)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsLoading = false;
            page.Info = null;
            RefreshGlobeSlot(page);
        }
        catch (GlobeAuthenticationException)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsLoading = false;
            page.Info = null;
            RefreshGlobeSlot(page);
        }
        catch (GlobeUnavailableException)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsLoading = false;
            page.IsOffline = true;
            page.LoadError = string.Empty;
            RefreshGlobeSlot(page);
        }
        catch (GlobeApiException ex)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsLoading = false;
            page.LoadError = ex.Message;
            RefreshGlobeSlot(page);
        }
        catch (Exception)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsLoading = false;
            page.LoadError = "globe couldn't load ratings right now.";
            RefreshGlobeSlot(page);
        }
    }

    private async Task SubmitGlobeMusicRatingAsync(GlobePageState page, int stars)
    {
        var globeService = _globeConnectionService;
        if (!_isActive
            || page.IsSubmitting
            || globeService is null
            || !globeService.State.IsLinked
            || string.IsNullOrWhiteSpace(page.TargetArtist)
            || string.IsNullOrWhiteSpace(page.TargetName))
        {
            return;
        }

        if (page.Info is { CanRate: false })
        {
            return;
        }

        var artist = page.TargetArtist;
        var name = page.TargetName;
        var targetKey = page.TargetKey;
        var trackGeneration = _trackLookupGeneration;

        page.RateCts?.Cancel();
        page.RateCts?.Dispose();
        var cts = new CancellationTokenSource();
        page.RateCts = cts;
        var generation = ++page.RateGeneration;
        page.IsSubmitting = true;
        page.RatingError = string.Empty;
        UpdateGlobeRatingCardInPlace(page, animateBars: false);

        bool IsStillCurrent() =>
            _isActive
            && !cts.IsCancellationRequested
            && ReferenceEquals(page.RateCts, cts)
            && generation == page.RateGeneration
            && trackGeneration == _trackLookupGeneration
            && string.Equals(page.TargetKey, targetKey, StringComparison.OrdinalIgnoreCase);

        try
        {
            var result = await globeService.RateMusicAsync(page.EntityType, artist, name, stars, cts.Token);
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsSubmitting = false;
            page.IsOffline = false;
            page.RatingError = string.Empty;
            page.Info = page.Info is { } existing
                ? existing with
                {
                    Rating = result.Rating,
                    RatingKey = string.IsNullOrWhiteSpace(result.RatingKey) ? existing.RatingKey : result.RatingKey
                }
                : new GlobeMusicInfo(
                    page.EntityType,
                    result.Artist,
                    result.Name,
                    result.RatingKey,
                    result.Rating,
                    GlobeTrackStats.Empty,
                    [],
                    []);
            CacheGlobeMusicInfo(targetKey, page.Info);

            if (!UpdateGlobeRatingCardInPlace(page, animateBars: true))
            {
                RefreshGlobeSlot(page);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cts.IsCancellationRequested)
        {
        }
        catch (GlobeNotLinkedException)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsSubmitting = false;
            page.Info = null;
            RefreshGlobeSlot(page);
        }
        catch (GlobeAuthenticationException)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsSubmitting = false;
            page.Info = null;
            RefreshGlobeSlot(page);
        }
        catch (GlobeUnavailableException)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsSubmitting = false;
            page.IsOffline = true;
            page.RatingError = "globe is offline right now. Try again when connected.";
            if (!UpdateGlobeRatingCardInPlace(page, animateBars: false))
            {
                RefreshGlobeSlot(page);
            }
        }
        catch (GlobeApiException ex)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsSubmitting = false;
            if (IsGlobeRatingRestrictionCode(ex.ErrorCode) && page.Info is { } existing)
            {
                page.Info = existing with
                {
                    CanRate = false,
                    RestrictionCode = ex.ErrorCode
                };
                CacheGlobeMusicInfo(targetKey, page.Info);
                page.RatingError = string.Empty;
            }
            else
            {
                page.RatingError = ex.Message;
            }

            if (!UpdateGlobeRatingCardInPlace(page, animateBars: false))
            {
                RefreshGlobeSlot(page);
            }
        }
        catch (Exception)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsSubmitting = false;
            page.RatingError = "Couldn't save your rating right now.";
            if (!UpdateGlobeRatingCardInPlace(page, animateBars: false))
            {
                RefreshGlobeSlot(page);
            }
        }
    }

    private void RefreshGlobeSlot(GlobePageState page)
    {
        if (page.Slot is null)
        {
            return;
        }

        page.Slot.Children.Clear();
        page.RatingCard = null;

        if (!IsGlobeLinked)
        {
            return;
        }

        var hasTarget = !string.IsNullOrWhiteSpace(page.TargetArtist)
                        && !string.IsNullOrWhiteSpace(page.TargetName);
        if (!hasTarget && page.Info is null && !page.IsLoading)
        {
            return;
        }

        AddGlobeSectionHeader(page.Slot, "Rated on globe");

        if (page.Info is { } info)
        {
            var canRate = info.CanRate && !page.IsOffline && (_globeConnectionService?.State.CanShare == true);
            var restrictionMessage = GetGlobeRestrictionMessage(page, info);

            var card = new GlobeTrackRatingCard();
            card.RatingSubmitted += stars => _ = SubmitGlobeMusicRatingAsync(page, stars);
            card.Update(
                info.Rating,
                canRate: canRate,
                isBusy: page.IsSubmitting,
                restrictionMessage: restrictionMessage,
                errorMessage: page.RatingError,
                animateBars: false,
                entityLabel: page.EntityLabel);
            page.RatingCard = card;
            page.Slot.Children.Add(card);

            AddGlobeCommunityDetails(page.Slot, info);
            return;
        }

        if (page.IsLoading)
        {
            AddGlobeStatusCard(page, page.Slot, "Loading globe ratings...", showRetry: false);
            return;
        }

        if (page.IsOffline || _globeConnectionService?.State.CanShare != true)
        {
            AddGlobeStatusCard(
                page,
                page.Slot,
                "globe is offline. Ratings and stats will load when connected.",
                showRetry: true);
            return;
        }

        if (!string.IsNullOrWhiteSpace(page.LoadError))
        {
            AddGlobeStatusCard(page, page.Slot, page.LoadError, showRetry: true);
        }
    }

    private bool UpdateGlobeRatingCardInPlace(GlobePageState page, bool animateBars)
    {
        if (page.RatingCard is null || page.Info is not { } info)
        {
            return false;
        }

        var canRate = info.CanRate && !page.IsOffline && (_globeConnectionService?.State.CanShare == true);
        page.RatingCard.Update(
            info.Rating,
            canRate: canRate,
            isBusy: page.IsSubmitting,
            restrictionMessage: GetGlobeRestrictionMessage(page, info),
            errorMessage: page.RatingError,
            animateBars: animateBars,
            entityLabel: page.EntityLabel);
        return true;
    }

    private string GetGlobeRestrictionMessage(GlobePageState page, GlobeMusicInfo info)
    {
        if (page.IsOffline || _globeConnectionService?.State.CanShare != true)
        {
            return "globe is offline right now.";
        }

        if (!info.CanRate)
        {
            return GlobeApiClient.FriendlyRatingRestrictionMessage(info.RestrictionCode, page.EntityType);
        }

        return string.Empty;
    }

    private void AddGlobeStatusCard(GlobePageState page, Panel panel, string message, bool showRetry)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = SecondaryTextBrush,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Text = message
        });

        if (showRetry)
        {
            var retryLinkHost = new TextBlock
            {
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            };
            var retryLink = new Hyperlink(new Run("Try again"))
            {
                Foreground = LinkBrush,
                TextDecorations = null,
                Cursor = Cursors.Hand
            };
            retryLink.MouseEnter += (_, _) =>
            {
                retryLink.Foreground = Brushes.White;
                retryLink.TextDecorations = TextDecorations.Underline;
            };
            retryLink.MouseLeave += (_, _) =>
            {
                retryLink.Foreground = LinkBrush;
                retryLink.TextDecorations = null;
            };
            retryLink.Click += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(page.TargetArtist)
                    && !string.IsNullOrWhiteSpace(page.TargetName))
                {
                    _ = LoadGlobeMusicInfoAsync(
                        page,
                        page.TargetArtist,
                        page.TargetName,
                        _trackLookupGeneration,
                        force: true);
                }
            };
            retryLinkHost.MouseLeftButtonDown += (_, e) => e.Handled = true;
            retryLinkHost.Inlines.Add(retryLink);
            Grid.SetColumn(retryLinkHost, 1);
            row.Children.Add(retryLinkHost);
        }

        panel.Children.Add(new Border
        {
            Margin = new Thickness(0, 1, 0, 6),
            Padding = new Thickness(12, 9, 12, 9),
            CornerRadius = new CornerRadius(7),
            Background = StatCardBackgroundBrush,
            BorderBrush = SectionDividerBrush,
            BorderThickness = new Thickness(1),
            Child = row
        });
    }

    private void AddGlobeCommunityDetails(Panel panel, GlobeMusicInfo info)
    {
        var stats = info.Stats;
        if (stats.Plays > 0 || stats.Listeners > 0 || stats.UserPlays > 0)
        {
            AddGlobeStatsStrip(panel, stats);
        }

        if (info.Fans.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Margin = new Thickness(0, 6, 0, 4),
                Foreground = LabelTextBrush,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Text = "Top listeners on globe"
            });

            var wrap = new WrapPanel
            {
                Margin = new Thickness(0, 0, 0, 4)
            };
            foreach (var fan in info.Fans.Take(6))
            {
                wrap.Children.Add(CreateGlobeFanChip(fan));
            }

            panel.Children.Add(wrap);
        }

        if (info.Posts.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Margin = new Thickness(0, 4, 0, 3),
                Foreground = LabelTextBrush,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Text = "Mentioned on globe"
            });

            var block = new TextBlock
            {
                Margin = new Thickness(0, 0, 0, 4),
                Foreground = SecondaryTextBrush,
                FontSize = 12,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap
            };
            var added = 0;
            foreach (var post in info.Posts.Take(4))
            {
                if (!TryBuildGlobePostUri(post.UsernameWithoutAt, post.PostId, out var postUri))
                {
                    continue;
                }

                if (added > 0)
                {
                    block.Inlines.Add(new Run("  ·  ") { Foreground = LabelTextBrush });
                }

                block.Inlines.Add(CreateGlobeInlineLink(
                    $"@{post.UsernameWithoutAt}",
                    postUri,
                    $"Open @{post.UsernameWithoutAt}'s post on globe"));
                added++;
            }

            if (added > 0)
            {
                panel.Children.Add(block);
            }
        }
    }

    private static void AddGlobeStatsStrip(Panel panel, GlobeTrackStats stats)
    {
        var items = new List<(string Label, string Value)>();
        if (stats.Plays > 0)
        {
            items.Add(("Plays on globe", FormatCompactNumber(stats.Plays)));
        }

        if (stats.Listeners > 0)
        {
            items.Add(("Listeners on globe", FormatCompactNumber(stats.Listeners)));
        }

        if (stats.UserPlays > 0)
        {
            items.Add(("Your plays", stats.UserPlays.ToString("N0", CultureInfo.CurrentCulture)));
        }

        if (items.Count == 0)
        {
            return;
        }

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        for (var i = 0; i < items.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var cell = new Border
            {
                Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0),
                Padding = new Thickness(10, 6, 10, 6),
                CornerRadius = new CornerRadius(6),
                Background = StatCardBackgroundBrush,
                BorderBrush = SectionDividerBrush,
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock
                        {
                            Foreground = LabelTextBrush,
                            FontSize = 11,
                            FontWeight = FontWeights.SemiBold,
                            Text = items[i].Label
                        },
                        new TextBlock
                        {
                            Margin = new Thickness(0, 2, 0, 0),
                            Foreground = Brushes.White,
                            FontSize = 14.5,
                            FontWeight = FontWeights.SemiBold,
                            Text = items[i].Value
                        }
                    }
                }
            };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }

        panel.Children.Add(grid);
    }

    private Border CreateGlobeFanChip(GlobeTrackFan fan)
    {
        var playLabel = fan.Plays == 1
            ? "1 play"
            : $"{FormatCompactNumber(fan.Plays)} plays";
        var content = new TextBlock
        {
            FontSize = 11.5,
            Foreground = PrimaryTextBrush
        };
        content.Inlines.Add(new Run($"@{fan.UsernameWithoutAt}") { FontWeight = FontWeights.SemiBold });
        content.Inlines.Add(new Run($" · {playLabel}") { Foreground = SecondaryTextBrush });

        var chip = new Border
        {
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(9, 3, 9, 3),
            CornerRadius = new CornerRadius(10),
            Background = ChipBackgroundBrush,
            BorderBrush = SectionDividerBrush,
            BorderThickness = new Thickness(1),
            Child = content
        };

        if (TryBuildGlobeProfileUri(fan.UsernameWithoutAt, out var profileUri))
        {
            chip.Cursor = Cursors.Hand;
            chip.ToolTip = $"Open @{fan.UsernameWithoutAt} on globe";
            chip.MouseEnter += (_, _) =>
            {
                chip.Background = ChipHoverBrush;
                chip.BorderBrush = ChipBorderBrush;
            };
            chip.MouseLeave += (_, _) =>
            {
                chip.Background = ChipBackgroundBrush;
                chip.BorderBrush = SectionDividerBrush;
            };
            chip.MouseLeftButtonDown += (_, e) => e.Handled = true;
            chip.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                TryOpenGlobeUri(profileUri);
            };
        }

        return chip;
    }

    private static void AddGlobeSectionHeader(Panel panel, string title)
    {
        var container = new StackPanel
        {
            Margin = panel.Children.Count == 0 ? new Thickness(0, 0, 0, 8) : new Thickness(0, 14, 0, 8)
        };
        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (GlobeSectionIconSource is not null)
        {
            var icon = new Image
            {
                Width = 15,
                Height = 15,
                Margin = new Thickness(0, 1, 7, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Source = GlobeSectionIconSource
            };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            titleRow.Children.Add(icon);
        }

        titleRow.Children.Add(new TextBlock
        {
            FontSize = 16.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Effect = SectionHeaderShadow,
            Text = title
        });

        container.Children.Add(titleRow);
        container.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(0, 4, 0, 0),
            Background = SectionDividerBrush,
            IsHitTestVisible = false
        });
        panel.Children.Add(container);
    }

    private bool TryBuildGlobeProfileUri(string username, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(username) || _globeConnectionService is null)
        {
            return false;
        }

        return TryBuildSafeGlobeUri(_globeConnectionService.BaseUri, $"users/{Uri.EscapeDataString(username.Trim())}", out uri);
    }

    private bool TryBuildGlobePostUri(string username, string postId, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(username)
            || string.IsNullOrWhiteSpace(postId)
            || _globeConnectionService is null)
        {
            return false;
        }

        return TryBuildSafeGlobeUri(
            _globeConnectionService.BaseUri,
            $"users/{Uri.EscapeDataString(username.Trim())}?post={Uri.EscapeDataString(postId.Trim())}",
            out uri);
    }

    internal static bool TryBuildSafeGlobeUri(Uri baseUri, string relativePath, out Uri uri)
    {
        uri = null!;
        if (baseUri is null || !baseUri.IsAbsoluteUri || string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        if (!Uri.TryCreate(baseUri, relativePath, out var candidate))
        {
            return false;
        }

        if (candidate.Scheme is not ("https" or "http")
            || !string.Equals(candidate.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(candidate.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase)
            || candidate.Port != baseUri.Port
            || !string.IsNullOrEmpty(candidate.UserInfo))
        {
            return false;
        }

        uri = candidate;
        return true;
    }

    private static Hyperlink CreateGlobeInlineLink(string text, Uri uri, string tooltip)
    {
        var link = new Hyperlink(new Run(text))
        {
            Foreground = LinkBrush,
            TextDecorations = null,
            ToolTip = tooltip,
            Cursor = Cursors.Hand
        };
        link.MouseEnter += (_, _) =>
        {
            link.Foreground = Brushes.White;
            link.TextDecorations = TextDecorations.Underline;
        };
        link.MouseLeave += (_, _) =>
        {
            link.Foreground = LinkBrush;
            link.TextDecorations = null;
        };
        link.Click += (_, _) => TryOpenGlobeUri(uri);
        return link;
    }

    private static void TryOpenGlobeUri(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
        }
    }

    private void CacheGlobeMusicInfo(string key, GlobeMusicInfo info)
    {
        if (!_globeMusicCache.ContainsKey(key))
        {
            _globeMusicCacheOrder.Enqueue(key);
        }

        _globeMusicCache[key] = info;
        while (_globeMusicCache.Count > MaxGlobeMusicCacheEntries
               && _globeMusicCacheOrder.TryDequeue(out var oldest))
        {
            _globeMusicCache.Remove(oldest);
        }
    }

    private static string CreateGlobeMusicKey(GlobeMusicEntityType entityType, string artist, string name) =>
        $"{entityType}|{artist.Trim().ToLowerInvariant()}|{name.Trim().ToLowerInvariant()}";

    private static bool IsGlobeRatingRestrictionCode(string? errorCode) =>
        (errorCode ?? string.Empty).Trim().ToLowerInvariant() is
            "standing_restricted"
            or "account_suspended"
            or "region_unavailable";

    private static ImageSource? TryLoadGlobeSectionIcon()
    {
        try
        {
            return IconImageSource.LoadSiteImage("Resources/globe.ico");
        }
        catch
        {
            return null;
        }
    }

    private sealed class GlobePageState(GlobeMusicEntityType entityType, string entityLabel)
    {
        public GlobeMusicEntityType EntityType { get; } = entityType;
        public string EntityLabel { get; } = entityLabel;
        public CancellationTokenSource? FetchCts { get; set; }
        public CancellationTokenSource? RateCts { get; set; }
        public int FetchGeneration { get; set; }
        public int RateGeneration { get; set; }
        public string TargetKey { get; set; } = string.Empty;
        public string TargetArtist { get; set; } = string.Empty;
        public string TargetName { get; set; } = string.Empty;
        public GlobeMusicInfo? Info { get; set; }
        public bool IsLoading { get; set; }
        public bool IsSubmitting { get; set; }
        public bool IsOffline { get; set; }
        public string LoadError { get; set; } = string.Empty;
        public string RatingError { get; set; } = string.Empty;
        public StackPanel? Slot { get; set; }
        public GlobeTrackRatingCard? RatingCard { get; set; }

        public void CancelOperations()
        {
            FetchCts?.Cancel();
            RateCts?.Cancel();
            FetchGeneration++;
            RateGeneration++;
            IsLoading = false;
            IsSubmitting = false;
        }

        public void Reset()
        {
            CancelOperations();
            TargetKey = string.Empty;
            TargetArtist = string.Empty;
            TargetName = string.Empty;
            Info = null;
            IsOffline = false;
            LoadError = string.Empty;
            RatingError = string.Empty;
            Slot = null;
            RatingCard = null;
        }

        public void Dispose()
        {
            CancelOperations();
            FetchCts?.Dispose();
            RateCts?.Dispose();
            FetchCts = null;
            RateCts = null;
            Slot = null;
            RatingCard = null;
        }
    }
}
