using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mystral.Models;
using Mystral.Services;
using Mystral.Views;

namespace Mystral.Controls;

public partial class MusicInfoPanel
{
    private const int MaxGlobeMusicCacheEntries = 64;
    private const int MaxGlobeFanAvatarCacheEntries = 64;
    private const int GlobeFanAvatarDecodeDimension = 128;
    private const int MaxDisplayedGlobeFans = 8;
    private static readonly SolidColorBrush GlobeFanTileHoverBrush = CreateFrozenBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush GlobeStatusCardBackgroundBrush = CreateFrozenBrush(Color.FromArgb(0x26, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush GlobeStatusCardBorderBrush = CreateFrozenBrush(Color.FromArgb(0x34, 0xFF, 0xFF, 0xFF));
    private static readonly ImageSource? GlobeSectionIconSource = TryLoadGlobeSectionIcon();
    private static readonly ImageSource? GlobeOnlineFrameSource = TryLoadBundledGlobeImage("XLFrameActive.png");
    private static readonly ImageSource? GlobeOfflineFrameSource = TryLoadBundledGlobeImage("XLFrameOffline.png");
    private static readonly BitmapSource? GlobePlaceholderAvatarSource = TryLoadBundledGlobeImage("placeholder_pfp.png");
    private static readonly ImageSource? GlobePlaceholderAvatarGrayscaleSource = LoadingVeilAssets.CreateGrayscale(GlobePlaceholderAvatarSource);

    private readonly Dictionary<string, GlobeMusicInfo> _globeMusicCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _globeMusicCacheOrder = new();
    private readonly Dictionary<string, BitmapSource> _globeFanAvatarCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _globeFanAvatarCacheOrder = new();
    private readonly GlobePageState _globeTrackPage = new(GlobeMusicEntityType.Track, Loc.Get("RatingTrack"));
    private readonly GlobePageState _globeArtistPage = new(GlobeMusicEntityType.Artist, Loc.Get("RatingArtist"));
    private readonly GlobePageState _globeAlbumPage = new(GlobeMusicEntityType.Album, Loc.Get("RatingAlbum"));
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
        _globeFanAvatarCache.Clear();
        _globeFanAvatarCacheOrder.Clear();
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
                page.LoadErrorIcon = LoadingStatusIcon.None;
                page.RatingError = string.Empty;
                page.RatingErrorIcon = LoadingStatusIcon.None;
            }

            if (_showingGlobeFallbackTrackPage)
            {
                _showingGlobeFallbackTrackPage = false;
                TrackDetailsPanel.Children.Clear();
                _globeTrackPage.Slot = null;
                _globeTrackPage.RatingCard = null;
                if (_trackLookupFailure is { } failure)
                {
                    SetTrackStatus(failure.Message, isLoading: false, canRetry: failure.CanRetry, statusIcon: failure.StatusIcon);
                }
                else
                {
                    SetTrackStatus(Loc.Get("NoMusicInformationWasFoundForThis"), isLoading: false, canRetry: true);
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
                SetArtistStatus(Loc.Get("NoArtistInformationIsAvailableForThis"), isLoading: false, canRetry: false);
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
                SetAlbumStatus(Loc.Get("NoAlbumInformationIsAvailableForThis"), isLoading: false, canRetry: false);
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

        AddSection(TrackDetailsPanel, Loc.Get("Track"));
        AddDetail(TrackDetailsPanel, Loc.Get("Title"), snapshot.Title, prominent: true);
        AddDetail(TrackDetailsPanel, Loc.Get("Artist"), snapshot.Artist, prominent: true);
        AddDetail(TrackDetailsPanel, Loc.Get("Album"), snapshot.Album, prominent: true);
        AddDetail(TrackDetailsPanel, Loc.Get("Length"), FormatDuration(snapshot.Duration));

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

        AddSection(ArtistDetailsPanel, Loc.Get("Artist"));
        AddDetail(ArtistDetailsPanel, Loc.Get("Name"), snapshot.Artist, prominent: true);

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

        AddSection(AlbumDetailsPanel, Loc.Get("Album"));
        AddDetail(AlbumDetailsPanel, Loc.Get("Title"), snapshot.Album, prominent: true);
        AddDetail(AlbumDetailsPanel, Loc.Get("Artist"), snapshot.Artist, prominent: true);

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
            page.RatingErrorIcon = LoadingStatusIcon.None;
            page.LoadError = string.Empty;
            page.LoadErrorIcon = LoadingStatusIcon.None;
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
            page.LoadErrorIcon = LoadingStatusIcon.Warning;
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
        page.LoadErrorIcon = LoadingStatusIcon.None;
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
            page.LoadErrorIcon = LoadingStatusIcon.None;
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
            page.LoadErrorIcon = LoadingStatusIcon.Warning;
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
            page.LoadErrorIcon = LoadingFailureClassifier.ClassifyException(ex);
            RefreshGlobeSlot(page);
        }
        catch (Exception ex)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsLoading = false;
            page.LoadError = Loc.Get("GlobeCouldntLoadRatingsRightNow");
            page.LoadErrorIcon = LoadingFailureClassifier.ClassifyException(ex);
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
        page.RatingErrorIcon = LoadingStatusIcon.None;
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
            page.RatingErrorIcon = LoadingStatusIcon.None;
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
            page.RatingError = Loc.Get("GlobeIsOfflineRightNowTryAgain");
            page.RatingErrorIcon = LoadingStatusIcon.Warning;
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
                page.RatingErrorIcon = LoadingStatusIcon.None;
            }
            else
            {
                page.RatingError = ex.Message;
                page.RatingErrorIcon = LoadingFailureClassifier.ClassifyException(ex);
            }

            if (!UpdateGlobeRatingCardInPlace(page, animateBars: false))
            {
                RefreshGlobeSlot(page);
            }
        }
        catch (Exception ex)
        {
            if (!IsStillCurrent())
            {
                return;
            }

            page.IsSubmitting = false;
            page.RatingError = Loc.Get("CouldntSaveYourRatingRightNow");
            page.RatingErrorIcon = LoadingFailureClassifier.ClassifyException(ex);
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

        page.CancelAvatarDownloads();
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

        AddGlobeSectionHeader(page.Slot, Loc.Get("RatedOnGlobe"));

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
                entityLabel: page.EntityLabel,
                errorIcon: page.RatingErrorIcon);
            page.RatingCard = card;
            page.Slot.Children.Add(card);

            AddGlobeCommunityDetails(page, page.Slot, info);
            return;
        }

        if (page.IsLoading)
        {
            page.Slot.Children.Add(BusyWheelImage.CreateLoadingCard(Loc.Get("LoadingGlobeRatings")));
            return;
        }

        if (page.IsOffline || _globeConnectionService?.State.CanShare != true)
        {
            AddGlobeStatusCard(
                page,
                page.Slot,
                Loc.Get("GlobeIsOfflineRatingsAndStatsWill"),
                LoadingStatusIcon.Warning,
                showRetry: true);
            return;
        }

        if (!string.IsNullOrWhiteSpace(page.LoadError))
        {
            AddGlobeStatusCard(
                page,
                page.Slot,
                page.LoadError,
                page.LoadErrorIcon != LoadingStatusIcon.None ? page.LoadErrorIcon : LoadingStatusIcon.Error,
                showRetry: true);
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
            entityLabel: page.EntityLabel,
            errorIcon: page.RatingErrorIcon);
        return true;
    }

    private string GetGlobeRestrictionMessage(GlobePageState page, GlobeMusicInfo info)
    {
        if (page.IsOffline || _globeConnectionService?.State.CanShare != true)
        {
            return Loc.Get("GlobeIsOfflineRightNow");
        }

        if (!info.CanRate)
        {
            return GlobeApiClient.FriendlyRatingRestrictionMessage(info.RestrictionCode, page.EntityType);
        }

        return string.Empty;
    }

    private void AddGlobeStatusCard(
        GlobePageState page,
        Panel panel,
        string message,
        LoadingStatusIcon statusIcon,
        bool showRetry)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconSource = LoadingVeilAssets.GetStatusIcon(statusIcon);
        if (iconSource is not null)
        {
            var iconImage = new Image
            {
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.None,
                Source = iconSource,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(iconImage, BitmapScalingMode.NearestNeighbor);
            Grid.SetColumn(iconImage, 0);
            row.Children.Add(iconImage);
        }

        var messageBlock = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = PrimaryTextBrush,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Text = message
        };
        Grid.SetColumn(messageBlock, 1);
        row.Children.Add(messageBlock);

        if (showRetry)
        {
            var retryLinkHost = new TextBlock
            {
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12
            };
            var retryLink = new Hyperlink(new Run(Loc.Get("TryAgain")))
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
            Grid.SetColumn(retryLinkHost, 2);
            row.Children.Add(retryLinkHost);
        }

        panel.Children.Add(new Border
        {
            Margin = new Thickness(0, 1, 0, 8),
            Padding = new Thickness(12, 11, 12, 11),
            CornerRadius = new CornerRadius(7),
            Background = GlobeStatusCardBackgroundBrush,
            BorderBrush = GlobeStatusCardBorderBrush,
            BorderThickness = new Thickness(1),
            Child = row
        });
    }

    private void AddGlobeCommunityDetails(GlobePageState page, Panel panel, GlobeMusicInfo info)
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
                Text = Loc.Get("TopListenersOnGlobe")
            });

            var fansGrid = new UniformGrid
            {
                Columns = MaxDisplayedGlobeFans,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(-3, 2, -3, 4)
            };
            var pendingAvatars = new List<(string Url, Image TargetImage, ImageLoadingVeil Veil)>();
            foreach (var fan in info.Fans.Take(MaxDisplayedGlobeFans))
            {
                fansGrid.Children.Add(CreateGlobeFanTile(fan, pendingAvatars));
            }

            panel.Children.Add(fansGrid);

            if (pendingAvatars.Count > 0)
            {
                _ = LoadGlobeFanAvatarsAsync(page, pendingAvatars, _trackLookupGeneration);
            }
        }

        if (info.Posts.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Margin = new Thickness(0, 4, 0, 3),
                Foreground = LabelTextBrush,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Text = Loc.Get("MentionedOnGlobe")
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
                    Loc.Get("OpenGlobePost", post.UsernameWithoutAt)));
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
            items.Add((Loc.Get("PlaysOnGlobe"), FormatCompactNumber(stats.Plays)));
        }

        if (stats.Listeners > 0)
        {
            items.Add((Loc.Get("ListenersOnGlobe"), FormatCompactNumber(stats.Listeners)));
        }

        if (stats.UserPlays > 0)
        {
            items.Add((Loc.Get("YourPlays"), stats.UserPlays.ToString("N0", CultureInfo.CurrentCulture)));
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

    private Border CreateGlobeFanTile(
        GlobeTrackFan fan,
        List<(string Url, Image TargetImage, ImageLoadingVeil Veil)> pendingAvatars)
    {
        var playLabel = fan.Plays == 1
            ? Loc.Get("Count1Play")
            : Loc.Get("Plays", FormatCompactNumber(fan.Plays));

        // Matches SocialProfileFrame.xaml geometry: 139x139 XL frame with the
        // 96x96 avatar window placed at (24, 19), scaled cleanly inside a Viewbox.
        var frameCanvas = new Grid
        {
            Width = 139,
            Height = 139
        };

        var avatarWindow = new Grid
        {
            Width = 96,
            Height = 96,
            Margin = new Thickness(24, 19, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            ClipToBounds = true
        };

        if (GlobePlaceholderAvatarSource is not null)
        {
            var placeholderImage = new Image
            {
                Width = 96,
                Height = 96,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Stretch = Stretch.UniformToFill,
                Source = GlobePlaceholderAvatarSource,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(placeholderImage, BitmapScalingMode.HighQuality);
            avatarWindow.Children.Add(placeholderImage);
        }

        var avatarImage = new Image
        {
            Width = 96,
            Height = 96,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.UniformToFill,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(avatarImage, BitmapScalingMode.HighQuality);

        ImageLoadingVeil? avatarLoadingVeil = null;
        if (!string.IsNullOrWhiteSpace(fan.AvatarUrl))
        {
            if (_globeFanAvatarCache.TryGetValue(fan.AvatarUrl, out var cachedAvatar))
            {
                avatarImage.Source = cachedAvatar;
                avatarImage.Opacity = 1;
            }
            else if (TryDecodeOwnCachedAvatar(fan.AvatarUrl) is { } ownAvatar)
            {
                CacheGlobeFanAvatar(fan.AvatarUrl, ownAvatar);
                avatarImage.Source = ownAvatar;
                avatarImage.Opacity = 1;
            }
            else if (_globeConnectionService is not null)
            {
                avatarImage.Opacity = 0;
                avatarLoadingVeil = new ImageLoadingVeil(GlobePlaceholderAvatarGrayscaleSource, spinnerSize: 42);
                pendingAvatars.Add((fan.AvatarUrl, avatarImage, avatarLoadingVeil));
            }
            else
            {
                avatarImage.Opacity = 0;
            }
        }
        else
        {
            avatarImage.Opacity = 0;
        }

        avatarWindow.Children.Add(avatarImage);
        if (avatarLoadingVeil is not null)
        {
            avatarWindow.Children.Add(avatarLoadingVeil);
        }

        frameCanvas.Children.Add(avatarWindow);

        var frameSource = fan.IsOnline ? GlobeOnlineFrameSource : GlobeOfflineFrameSource;
        if (frameSource is not null)
        {
            var frameImage = new Image
            {
                Width = 139,
                Height = 139,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Stretch = Stretch.Uniform,
                Source = frameSource,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(frameImage, BitmapScalingMode.HighQuality);
            frameCanvas.Children.Add(frameImage);
        }

        var framedAvatar = new Viewbox
        {
            Width = 58,
            Height = 58,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false,
            Child = frameCanvas
        };

        var usernameText = new MarqueeText
        {
            Margin = new Thickness(1, 2, 1, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            TextAlignment = TextAlignment.Center,
            Foreground = PrimaryTextBrush,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Text = $"@{fan.UsernameWithoutAt}"
        };

        var playsText = new TextBlock
        {
            Margin = new Thickness(1, 0, 1, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = SecondaryTextBrush,
            FontSize = 9.5,
            Text = playLabel
        };

        var content = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Children =
            {
                framedAvatar,
                usernameText,
                playsText
            }
        };

        var presenceLabel = FormatGlobePresenceLabel(fan);
        var tile = new Border
        {
            Margin = new Thickness(3, 0, 3, 6),
            Padding = new Thickness(2, 4, 2, 4),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            ToolTip = $"@{fan.UsernameWithoutAt} · {presenceLabel} · {playLabel}",
            Child = content
        };

        if (TryBuildGlobeProfileUri(fan.UsernameWithoutAt, out var profileUri))
        {
            tile.Cursor = Cursors.Hand;
            tile.ToolTip = Loc.Get("OpenOnGlobe", fan.UsernameWithoutAt, presenceLabel, playLabel);
            tile.MouseEnter += (_, _) =>
            {
                tile.Background = GlobeFanTileHoverBrush;
                usernameText.Foreground = LinkBrush;
            };
            tile.MouseLeave += (_, _) =>
            {
                tile.Background = Brushes.Transparent;
                usernameText.Foreground = PrimaryTextBrush;
            };
            tile.MouseLeftButtonDown += (_, e) => e.Handled = true;
            tile.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                TryOpenGlobeUri(profileUri);
            };
        }

        return tile;
    }

    private async Task LoadGlobeFanAvatarsAsync(
        GlobePageState page,
        IReadOnlyList<(string Url, Image TargetImage, ImageLoadingVeil Veil)> items,
        int trackGeneration)
    {
        var globeService = _globeConnectionService;
        if (!_isActive || globeService is null || items.Count == 0)
        {
            foreach (var item in items)
            {
                item.Veil.Reveal(animate: false);
            }

            return;
        }

        page.CancelAvatarDownloads();
        var cts = new CancellationTokenSource();
        page.AvatarCts = cts;
        var generation = page.AvatarGeneration;

        bool IsStillCurrent() =>
            _isActive
            && !cts.IsCancellationRequested
            && ReferenceEquals(page.AvatarCts, cts)
            && generation == page.AvatarGeneration
            && trackGeneration == _trackLookupGeneration;

        using var concurrency = new SemaphoreSlim(4, 4);
        var tasks = items.Select(async item =>
        {
            await concurrency.WaitAsync(cts.Token);
            try
            {
                if (!IsStillCurrent())
                {
                    return;
                }

                BitmapSource? decoded = null;
                var failureIcon = LoadingStatusIcon.None;
                try
                {
                    var fetchResult = await globeService.DownloadAvatarWithOutcomeAsync(item.Url, cts.Token);
                    if (fetchResult.Value is { Length: > 0 } && IsStillCurrent())
                    {
                        decoded = await Task.Run(() => DecodeGlobeFanAvatar(fetchResult.Value), cts.Token);
                        if (decoded is null)
                        {
                            failureIcon = LoadingStatusIcon.Error;
                        }
                    }
                    else if (fetchResult.FailureIcon != LoadingStatusIcon.None)
                    {
                        failureIcon = fetchResult.FailureIcon;
                    }
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                    throw;
                }
                catch (ObjectDisposedException) when (cts.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    decoded = null;
                    failureIcon = LoadingFailureClassifier.ClassifyException(ex);
                }

                if (!IsStillCurrent())
                {
                    return;
                }

                await Dispatcher.InvokeAsync(() =>
                {
                    if (!IsStillCurrent())
                    {
                        return;
                    }

                    if (decoded is not null)
                    {
                        CacheGlobeFanAvatar(item.Url, decoded);
                        item.TargetImage.Source = decoded;
                        item.TargetImage.Opacity = 1;
                        item.Veil.Reveal(animate: true);
                    }
                    else if (failureIcon != LoadingStatusIcon.None)
                    {
                        item.Veil.RevealWithFailure(failureIcon, animate: true);
                    }
                    else
                    {
                        item.Veil.Reveal(animate: true);
                    }
                });
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
            }
            catch (ObjectDisposedException) when (cts.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
            }
            finally
            {
                concurrency.Release();
            }
        });

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
    }

    private BitmapSource? TryDecodeOwnCachedAvatar(string avatarUrl)
    {
        var bytes = _globeConnectionService?.GetCachedAvatar(avatarUrl);
        return bytes is { Length: > 0 } ? DecodeGlobeFanAvatar(bytes) : null;
    }

    private static BitmapSource? DecodeGlobeFanAvatar(byte[] bytes)
    {
        try
        {
            using var metadataStream = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(
                metadataStream,
                BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            var sourceWidth = decoder.Frames[0].PixelWidth;
            var sourceHeight = decoder.Frames[0].PixelHeight;
            if (!SettingsWindow.AreSocialAvatarDimensionsSafe(sourceWidth, sourceHeight))
            {
                return null;
            }

            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            if (sourceWidth >= sourceHeight)
            {
                bitmap.DecodePixelWidth = GlobeFanAvatarDecodeDimension;
            }
            else
            {
                bitmap.DecodePixelHeight = GlobeFanAvatarDecodeDimension;
            }

            bitmap.StreamSource = stream;
            bitmap.EndInit();
            if (bitmap.PixelWidth <= 0
                || bitmap.PixelHeight <= 0
                || bitmap.PixelWidth > GlobeFanAvatarDecodeDimension
                || bitmap.PixelHeight > GlobeFanAvatarDecodeDimension)
            {
                return null;
            }

            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private void CacheGlobeFanAvatar(string url, BitmapSource bitmap)
    {
        if (!_globeFanAvatarCache.ContainsKey(url))
        {
            _globeFanAvatarCacheOrder.Enqueue(url);
        }

        _globeFanAvatarCache[url] = bitmap;
        while (_globeFanAvatarCache.Count > MaxGlobeFanAvatarCacheEntries
               && _globeFanAvatarCacheOrder.TryDequeue(out var oldest))
        {
            _globeFanAvatarCache.Remove(oldest);
        }
    }

    private static string FormatGlobePresenceLabel(GlobeTrackFan fan)
    {
        if (!fan.IsOnline)
        {
            return Loc.Get("Offline");
        }

        return (fan.Status ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "dnd" => Loc.Get("DoNotDisturb"),
            "idle" => Loc.Get("Idle"),
            _ => Loc.Get("Online")
        };
    }

    private static BitmapSource? TryLoadBundledGlobeImage(string fileName)
    {
        try
        {
            var fullPath = Path.Combine(AppContext.BaseDirectory, "Resources", "Images", fileName);
            if (!File.Exists(fullPath))
            {
                return null;
            }

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(fullPath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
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
        public CancellationTokenSource? AvatarCts { get; set; }
        public int FetchGeneration { get; set; }
        public int RateGeneration { get; set; }
        public int AvatarGeneration { get; set; }
        public string TargetKey { get; set; } = string.Empty;
        public string TargetArtist { get; set; } = string.Empty;
        public string TargetName { get; set; } = string.Empty;
        public GlobeMusicInfo? Info { get; set; }
        public bool IsLoading { get; set; }
        public bool IsSubmitting { get; set; }
        public bool IsOffline { get; set; }
        public string LoadError { get; set; } = string.Empty;
        public LoadingStatusIcon LoadErrorIcon { get; set; } = LoadingStatusIcon.None;
        public string RatingError { get; set; } = string.Empty;
        public LoadingStatusIcon RatingErrorIcon { get; set; } = LoadingStatusIcon.None;
        public StackPanel? Slot { get; set; }
        public GlobeTrackRatingCard? RatingCard { get; set; }

        public void CancelAvatarDownloads()
        {
            AvatarCts?.Cancel();
            AvatarCts?.Dispose();
            AvatarCts = null;
            AvatarGeneration++;
        }

        public void CancelOperations()
        {
            FetchCts?.Cancel();
            RateCts?.Cancel();
            CancelAvatarDownloads();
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
            LoadErrorIcon = LoadingStatusIcon.None;
            RatingError = string.Empty;
            RatingErrorIcon = LoadingStatusIcon.None;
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
