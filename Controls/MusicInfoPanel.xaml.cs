using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Mystral.Models;
using Mystral.Services;
using Mystral.Views;
using static Mystral.Services.ArtworkTint;

namespace Mystral.Controls;

internal enum MusicInfoPage
{
    Track,
    Artist,
    Album
}

internal readonly record struct MusicInfoLookupFailure(
    string Message,
    bool CanRetry,
    bool IsTransient,
    LoadingStatusIcon StatusIcon = LoadingStatusIcon.Warning);

internal readonly record struct CachedMusicInfoLookupFailure(
    MusicInfoLookupFailure Failure,
    DateTimeOffset RetryNotBefore);

internal sealed record ArtistHeroPhoto(
    BitmapSource Artwork,
    string SourcePageUrl,
    string Attribution,
    string LicenseName,
    string LicenseUrl = "");

public partial class MusicInfoPanel : UserControl, IDisposable
{
    private static readonly Color DefaultTint = Color.FromRgb(74, 82, 88);
    private static readonly ImageSource CurrentAlbumTrackHighlightSource =
        IconImageSource.LoadSiteImage("Resources/Images/cd_thing.png");
    private static readonly TimeSpan LookupRetryCooldown = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ArtistPhotoRetryCooldown = TimeSpan.FromMinutes(2);
    internal const int InformationTransitionDurationMilliseconds = 255;
    internal const int InformationShellFadeDurationMilliseconds = 210;
    private const int InformationEntranceShellDelayMilliseconds = 25;
    internal const int InformationExitShellDelayMilliseconds =
        InformationTransitionDurationMilliseconds
        - InformationEntranceShellDelayMilliseconds
        - InformationShellFadeDurationMilliseconds;
    private const int InformationExitHandoffFadeDurationMilliseconds = 70;
    private const int MaxArtistPhotoCacheEntries = 24;
    private const long MaxArtistPhotoCachePixels = 16_000_000;
    private const int MaxArtistGalleryCacheEntries = 12;
    private const long MaxArtistGalleryCachePixels = 24_000_000;
    private const int MaxArtistEnrichmentCacheEntries = 24;
    private readonly ImageArtworkLoader _artworkLoader = new();
    private readonly Dictionary<string, MusicBrainzArtistInfo> _artistCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ArtistHeroPhoto> _artistPhotoCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _artistPhotoCacheOrder = new();
    private readonly Dictionary<string, IReadOnlyList<ArtistPreviewPhotoItem>> _artistGalleryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _artistGalleryCacheOrder = new();
    private readonly Dictionary<string, WikimediaSummaryInfo?> _artistSummaryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _artistSummaryCacheOrder = new();
    private readonly Dictionary<string, LastFmArtistEnrichment?> _artistLastFmCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _artistLastFmCacheOrder = new();
    private readonly Dictionary<string, DateTimeOffset> _artistPhotoRetryNotBefore = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CachedMusicInfoLookupFailure> _artistLookupErrors = new(StringComparer.OrdinalIgnoreCase);
    private MusicBrainzService? _musicBrainzService;
    private ArtistArtworkService? _artistArtworkService;
    private WikimediaSummaryService? _wikimediaSummaryService;
    private LastFmService? _lastFmService;
    private CancellationTokenSource? _trackLookupCts;
    private CancellationTokenSource? _artistLookupCts;
    private CancellationTokenSource? _albumLookupCts;
    private CancellationTokenSource? _trackEnrichmentCts;
    private CancellationTokenSource? _artistEnrichmentCts;
    private CancellationTokenSource? _albumEnrichmentCts;
    private MediaSnapshot _snapshot = MediaSnapshot.Empty;
    private MusicBrainzTrackInfo? _trackInfo;
    private MusicBrainzTrackDetails? _trackDetails;
    private WikimediaSummaryInfo? _trackSummary;
    private LastFmTrackEnrichment? _trackLastFm;
    private MusicBrainzAlbumInfo? _albumInfo;
    private WikimediaSummaryInfo? _albumSummary;
    private LastFmAlbumEnrichment? _albumLastFm;
    private string _snapshotKey = string.Empty;
    private string _trackLookupInFlightKey = string.Empty;
    private string _trackLookupCompletedKey = string.Empty;
    private MusicInfoLookupFailure? _trackLookupFailure;
    private DateTimeOffset _trackRetryNotBefore = DateTimeOffset.MinValue;
    private string _artistLookupInFlightId = string.Empty;
    private string _albumLookupInFlightId = string.Empty;
    private CachedMusicInfoLookupFailure? _albumLookupFailure;
    private int _trackLookupGeneration;
    private int _artistLookupGeneration;
    private int _albumLookupGeneration;
    private int _trackEnrichmentGeneration;
    private int _artistEnrichmentGeneration;
    private int _albumEnrichmentGeneration;
    private int _albumTrackBatchGeneration;
    private int _animationGeneration;
    private long _artistPhotoCachedPixels;
    private long _artistGalleryCachedPixels;
    private string _renderedArtistId = string.Empty;
    private string _renderedAlbumReleaseId = string.Empty;
    private string _artistEnrichmentInFlightId = string.Empty;
    private BitmapSource? _lastBackdropArtwork;
    private bool _hasAppliedBackdropTint;
    private Color _currentTint = DefaultTint;
    private int _glassTransparency = AppearanceSettings.DefaultGlassTransparency;
    private StackPanel? _albumEnrichmentTopSlot;
    private StackPanel? _albumEnrichmentMidSlot;
    private StackPanel? _albumEnrichmentBottomSlot;
    private bool _isLoaded;
    private bool _isActive;
    private bool _isHeroTransitioning;
    private bool _hasSnapshot;
    private bool _isUpdatingArtistSelector;

    public MusicInfoPanel()
    {
        InitializeComponent();
    }

    internal Image AnimatedArtworkOverlay => HeroArtVideoImage;

    internal Image FrozenArtworkOverlay => HeroArtFrozenFrameImage;

    internal FrameworkElement ArtworkLoadingVeil => HeroArtLoadingVeil;

    internal Image ArtworkLoadingVeilImage => HeroArtLoadingVeilImage;

    internal Image ArtworkLoadingSpinner => HeroArtLoadingSpinner;

    internal Visual ShellMaterialVisual => InfoShellMaterial;

    internal Brush ShellBorderBrush => InfoShell.BorderBrush;

    internal event Action<Color>? TintChanged;

    internal event Action<string, IReadOnlyList<ArtistPreviewPhotoItem>, int>? ArtistPhotoPreviewRequested;

    internal void Initialize(
        MusicBrainzService musicBrainzService,
        ArtistArtworkService artistArtworkService,
        WikimediaSummaryService? wikimediaSummaryService = null,
        LastFmService? lastFmService = null,
        GlobeConnectionService? globeConnectionService = null,
        ItunesCoverArtService? itunesCoverArtService = null)
    {
        ArgumentNullException.ThrowIfNull(musicBrainzService);
        ArgumentNullException.ThrowIfNull(artistArtworkService);
        if (_musicBrainzService is not null && !ReferenceEquals(_musicBrainzService, musicBrainzService))
        {
            throw new InvalidOperationException("The music information panel is already initialized.");
        }

        if (_artistArtworkService is not null && !ReferenceEquals(_artistArtworkService, artistArtworkService))
        {
            throw new InvalidOperationException("The music information panel is already initialized.");
        }

        _musicBrainzService = musicBrainzService;
        _artistArtworkService = artistArtworkService;
        _wikimediaSummaryService = wikimediaSummaryService;
        _lastFmService = lastFmService;
        _itunesCoverArtService = itunesCoverArtService;
        AttachGlobeService(globeConnectionService);
    }

    internal void Activate(MediaSnapshot snapshot, MusicInfoPage page, Rect artworkOrigin)
    {
        if (_musicBrainzService is null)
        {
            throw new InvalidOperationException("The music information panel has not been initialized.");
        }

        _isActive = false;
        _isHeroTransitioning = true;
        Visibility = Visibility.Visible;
        ShowTrack(snapshot, page);
        _isActive = true;
        ShowArtworkHero(snapshot.CoverArt);
        UpdateLayout();
        PlayEntranceAnimation(artworkOrigin);
        if (_isLoaded)
        {
            _ = _trackInfo is null ? LoadTrackAsync() : EnsureSelectedPageLoadedAsync();
            RefreshGlobeInfoIfActive();
        }
    }

    internal void ShowTrack(MediaSnapshot snapshot, MusicInfoPage? page = null)
    {
        snapshot = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);
        var key = CreateSnapshotKey(snapshot);
        var isSameTrack = _hasSnapshot
            && string.Equals(key, _snapshotKey, StringComparison.Ordinal);
        var previousCover = _snapshot.CoverArt;
        var previousSelectedIndex = InfoTabs.SelectedIndex;
        _hasSnapshot = true;
        _snapshot = snapshot;

        if (page is { } requestedPage)
        {
            SelectPage(requestedPage);
        }

        if (isSameTrack)
        {
            var coverChanged = !ReferenceEquals(previousCover, snapshot.CoverArt);
            var pageChanged = InfoTabs.SelectedIndex != previousSelectedIndex;
            if (coverChanged || pageChanged)
            {
                UpdateHeroForSelectedPage();
            }

            if (_isActive && _isLoaded)
            {
                if (_trackInfo is null)
                {
                    _ = LoadTrackAsync();
                }
                else if (pageChanged || IsSelectedPageUnloaded())
                {
                    _ = EnsureSelectedPageLoadedAsync();
                }
            }
            return;
        }

        _snapshotKey = key;
        CancelLookups();
        ResetDetails();
        UpdateHeaderForSelectedPage();
        UpdateHeroForSelectedPage();

        if (!_isActive || !_isLoaded)
        {
            return;
        }

        _ = LoadTrackAsync();
    }

    internal void Deactivate()
    {
        _isActive = false;
        _albumTrackBatchGeneration++;
        _hasAppliedBackdropTint = false;
        _lastBackdropArtwork = null;
        HideArtistPictureLoading(immediately: true);
        _isHeroTransitioning = false;
        ResetHeroTransform();
        CancelLookups();
        _trackLookupInFlightKey = string.Empty;
        _artistLookupInFlightId = string.Empty;
        _albumLookupInFlightId = string.Empty;
        _artistEnrichmentInFlightId = string.Empty;
    }

    internal void PlayExitAnimation(Rect artworkTarget, BitmapSource? compactArtwork, Action completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        var generation = ++_animationGeneration;
        _isHeroTransitioning = true;
        ShowArtworkHero(compactArtwork);
        UpdateLayout();
        var heroPosition = new Point(
            Canvas.GetLeft(HeroArtworkFrame),
            Canvas.GetTop(HeroArtworkFrame));
        var targetScale = HeroArtworkFrame.ActualWidth > 0
            ? Math.Clamp(artworkTarget.Width / HeroArtworkFrame.ActualWidth, 0.05, 1)
            : 1;
        var duration = TimeSpan.FromMilliseconds(InformationTransitionDurationMilliseconds);
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };

        InfoShell.BeginAnimation(OpacityProperty, new DoubleAnimation(
            0,
            TimeSpan.FromMilliseconds(InformationShellFadeDurationMilliseconds))
        {
            BeginTime = TimeSpan.FromMilliseconds(InformationExitShellDelayMilliseconds),
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        InfoShellScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.985, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        InfoShellScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.985, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        HeroArtworkScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetScale, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        HeroArtworkScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetScale, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        HeroArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(artworkTarget.X - heroPosition.X, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        HeroArtworkFrame.BeginAnimation(OpacityProperty, new DoubleAnimation(
            0,
            TimeSpan.FromMilliseconds(InformationExitHandoffFadeDurationMilliseconds))
        {
            BeginTime = TimeSpan.FromMilliseconds(
                InformationTransitionDurationMilliseconds
                - InformationExitHandoffFadeDurationMilliseconds)
        }, HandoffBehavior.SnapshotAndReplace);
        var translateY = new DoubleAnimation(artworkTarget.Y - heroPosition.Y, duration)
        {
            EasingFunction = easing
        };
        translateY.Completed += (_, _) =>
        {
            if (generation == _animationGeneration)
            {
                completed();
            }
        };
        HeroArtworkTranslate.BeginAnimation(TranslateTransform.YProperty, translateY, HandoffBehavior.SnapshotAndReplace);
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        if (_isActive)
        {
            _ = _trackInfo is null ? LoadTrackAsync() : EnsureSelectedPageLoadedAsync();
            RefreshGlobeInfoIfActive();
        }
    }

    private void PlayEntranceAnimation(Rect artworkOrigin)
    {
        _animationGeneration++;
        ResetHeroTransform();
        UpdateLayout();
        var heroPosition = HeroArtworkFrame.TranslatePoint(new Point(), this);
        var startScale = HeroArtworkFrame.ActualWidth > 0
            ? Math.Clamp(artworkOrigin.Width / HeroArtworkFrame.ActualWidth, 0.05, 1)
            : 1;
        var duration = TimeSpan.FromMilliseconds(InformationTransitionDurationMilliseconds);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        InfoShell.BeginAnimation(OpacityProperty, null);
        InfoShell.Opacity = 0;
        InfoShellScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        InfoShellScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        InfoShellScale.ScaleX = 0.985;
        InfoShellScale.ScaleY = 0.985;
        HeroArtworkFrame.BeginAnimation(OpacityProperty, null);
        HeroArtworkFrame.Opacity = 1;
        HeroArtworkScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        HeroArtworkScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        HeroArtworkScale.ScaleX = startScale;
        HeroArtworkScale.ScaleY = startScale;
        HeroArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        HeroArtworkTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        HeroArtworkTranslate.X = artworkOrigin.X - heroPosition.X;
        HeroArtworkTranslate.Y = artworkOrigin.Y - heroPosition.Y;

        InfoShell.BeginAnimation(OpacityProperty, new DoubleAnimation(
            1,
            TimeSpan.FromMilliseconds(InformationShellFadeDurationMilliseconds))
        {
            BeginTime = TimeSpan.FromMilliseconds(InformationEntranceShellDelayMilliseconds),
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        InfoShellScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        InfoShellScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        HeroArtworkScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        HeroArtworkScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        HeroArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, duration)
        {
            EasingFunction = easing
        }, HandoffBehavior.SnapshotAndReplace);
        var generation = _animationGeneration;
        var translateY = new DoubleAnimation(0, duration)
        {
            EasingFunction = easing
        };
        translateY.Completed += (_, _) =>
        {
            if (generation == _animationGeneration && _isActive)
            {
                ResetHeroTransform();
                _isHeroTransitioning = false;
                UpdateHeroForSelectedPage();
            }
        };
        HeroArtworkTranslate.BeginAnimation(TranslateTransform.YProperty, translateY, HandoffBehavior.SnapshotAndReplace);
    }

    private async Task LoadTrackAsync(bool force = false)
    {
        var musicBrainzService = _musicBrainzService;
        if (!_isActive || musicBrainzService is null)
        {
            return;
        }

        var snapshot = _snapshot;
        if (!snapshot.HasSession || string.IsNullOrWhiteSpace(snapshot.Title))
        {
            SetTrackStatus("Play a track to see its information.", isLoading: false, canRetry: false, statusIcon: LoadingStatusIcon.None);
            SetArtistStatus("Play a track to see artist information.", isLoading: false, canRetry: false, statusIcon: LoadingStatusIcon.None);
            SetAlbumStatus("Play a track to see album information.", isLoading: false, canRetry: false, statusIcon: LoadingStatusIcon.None);
            return;
        }

        var key = _snapshotKey;
        if (!force && string.Equals(_trackLookupCompletedKey, key, StringComparison.Ordinal))
        {
            return;
        }

        if (!force
            && _trackLookupFailure is { IsTransient: true }
            && DateTimeOffset.UtcNow < _trackRetryNotBefore)
        {
            return;
        }

        if (!force
            && string.Equals(_trackLookupInFlightKey, key, StringComparison.Ordinal)
            && _trackLookupCts is { IsCancellationRequested: false })
        {
            return;
        }

        _trackLookupCts?.Cancel();
        _trackLookupCts?.Dispose();
        var cancellation = new CancellationTokenSource();
        _trackLookupCts = cancellation;
        var generation = ++_trackLookupGeneration;
        _trackLookupCompletedKey = string.Empty;
        _trackLookupFailure = null;
        _trackRetryNotBefore = DateTimeOffset.MinValue;
        _trackLookupInFlightKey = key;

        SetTrackStatus("Finding track information...", isLoading: true, canRetry: false);
        SetArtistStatus(
            "Finding the matching artist...",
            isLoading: true,
            canRetry: false);
        SetAlbumStatus(
            "Finding the matching album...",
            isLoading: true,
            canRetry: false);
        try
        {
            var info = await musicBrainzService.FetchTrackInfoAsync(
                snapshot.Title,
                snapshot.Artist,
                snapshot.Album,
                snapshot.Duration,
                cancellation.Token);
            if (!IsCurrentTrackLookup(cancellation, generation, key))
            {
                return;
            }

            if (info is null)
            {
                _trackLookupCompletedKey = key;
                if (CanUseGlobeTrackFallback(snapshot))
                {
                    ShowGlobeFallbackTrackPage(snapshot, generation);
                }
                else
                {
                    SetTrackStatus(
                        "No music information was found for this track.",
                        isLoading: false,
                        canRetry: true);
                }

                if (CanUseGlobeArtistFallback(snapshot))
                {
                    ShowGlobeFallbackArtistPage(snapshot, generation);
                }
                else
                {
                    SetArtistStatus("No artist information is available for this track.", isLoading: false, canRetry: false);
                }

                if (CanUseGlobeAlbumFallback(snapshot))
                {
                    ShowGlobeFallbackAlbumPage(snapshot, generation);
                }
                else
                {
                    SetAlbumStatus("No album information is available for this track.", isLoading: false, canRetry: false);
                }

                return;
            }

            _trackInfo = info;
            _showingGlobeFallbackTrackPage = false;
            _showingGlobeFallbackArtistPage = false;
            _showingGlobeFallbackAlbumPage = false;
            _trackLookupCompletedKey = key;
            PopulateTrackDetails(info);
            SetTrackReady();
            ConfigureArtistSelector(info.ArtistCredits);
            UpdateHeaderForSelectedPage();
            SetArtistStatus("Loading artist information...", isLoading: true, canRetry: false);
            SetAlbumStatus("Loading album information...", isLoading: true, canRetry: false);
            await EnsureSelectedPageLoadedAsync();
            _ = LoadTrackEnrichmentAsync(info, generation);
            _ = LoadGlobeMusicInfoAsync(_globeTrackPage, info.Artist, info.Title, generation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!IsCurrentTrackLookup(cancellation, generation, key))
            {
                return;
            }

            var failure = ClassifyLookupFailure(ex, isEntityLookup: false);
            _trackLookupFailure = failure;
            _pendingArtistPictureFailureIcon = failure.StatusIcon;
            if (failure.IsTransient)
            {
                _trackLookupCompletedKey = string.Empty;
                _trackRetryNotBefore = DateTimeOffset.UtcNow + LookupRetryCooldown;
            }
            else
            {
                _trackLookupCompletedKey = key;
            }

            if (CanUseGlobeTrackFallback(snapshot))
            {
                ShowGlobeFallbackTrackPage(snapshot, generation);
            }
            else
            {
                SetTrackStatus(failure.Message, isLoading: false, canRetry: failure.CanRetry, statusIcon: failure.StatusIcon);
            }

            if (CanUseGlobeArtistFallback(snapshot))
            {
                ShowGlobeFallbackArtistPage(snapshot, generation);
            }
            else
            {
                SetArtistStatus("Artist information could not be loaded.", isLoading: false, canRetry: failure.CanRetry, statusIcon: failure.StatusIcon);
            }

            if (CanUseGlobeAlbumFallback(snapshot))
            {
                ShowGlobeFallbackAlbumPage(snapshot, generation);
            }
            else
            {
                SetAlbumStatus("Album information could not be loaded.", isLoading: false, canRetry: failure.CanRetry, statusIcon: failure.StatusIcon);
            }
        }
        finally
        {
            if (ReferenceEquals(_trackLookupCts, cancellation))
            {
                _trackLookupInFlightKey = string.Empty;
                // A lookup that ended without a match leaves the artist hero's loading state.
                if (_trackInfo is null)
                {
                    UpdateHeroForSelectedPage();
                }
            }
        }
    }

    private bool IsSelectedPageUnloaded()
    {
        if (InfoTabs.SelectedItem == ArtistTab)
        {
            var selectedId = (ArtistSelector.SelectedItem as MusicBrainzArtistCredit)?.ArtistId
                ?? _trackInfo?.ArtistCredits.FirstOrDefault()?.ArtistId
                ?? string.Empty;
            return selectedId.Length > 0
                && !string.Equals(_renderedArtistId, selectedId, StringComparison.OrdinalIgnoreCase);
        }

        if (InfoTabs.SelectedItem == AlbumTab)
        {
            var releaseId = _trackInfo?.ReleaseId ?? string.Empty;
            return releaseId.Length > 0
                && !string.Equals(_renderedAlbumReleaseId, releaseId, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private async Task EnsureSelectedPageLoadedAsync()
    {
        if (_trackInfo is null)
        {
            return;
        }

        if (InfoTabs.SelectedItem == ArtistTab)
        {
            await LoadSelectedArtistAsync();
        }
        else if (InfoTabs.SelectedItem == AlbumTab)
        {
            await LoadAlbumAsync();
        }

    }

    private async Task LoadSelectedArtistAsync(bool force = false)
    {
        var musicBrainzService = _musicBrainzService;
        if (!_isActive || musicBrainzService is null || _trackInfo is null)
        {
            return;
        }

        var credit = ArtistSelector.SelectedItem as MusicBrainzArtistCredit
            ?? _trackInfo.ArtistCredits.FirstOrDefault();
        if (credit is null || string.IsNullOrWhiteSpace(credit.ArtistId))
        {
            SetArtistStatus(
                "Artist details are not available for this recording.",
                isLoading: false,
                canRetry: false);
            UpdateHeroForSelectedPage();
            return;
        }

        if (!force && _artistCache.TryGetValue(credit.ArtistId, out var cached))
        {
            if (!string.Equals(_renderedArtistId, cached.ArtistId, StringComparison.OrdinalIgnoreCase)
                || ArtistDetailsPanel.Children.Count == 0)
            {
                PopulateArtistDetails(cached, _trackInfo.Artist);
            }

            SetArtistReady();
            UpdateHeaderForSelectedPage();
            UpdateHeroForSelectedPage();
            _ = LoadGlobeMusicInfoAsync(_globeArtistPage, cached.Name, cached.Name, _trackLookupGeneration);
            _ = LoadArtistCatalogAsync(cached.ArtistId, cached.Name, cached, _trackLookupGeneration);
            if (NeedsArtistEnrichment(cached))
            {
                _ = LoadArtistEnrichmentAsync(cached, _trackLookupGeneration);
            }

            await LoadArtistPhotoForCachedInfoAsync(cached);
            return;
        }

        if (!force
            && _artistLookupErrors.TryGetValue(credit.ArtistId, out var previousError))
        {
            if (!IsLookupRetryDue(previousError))
            {
                SetArtistStatus(
                    previousError.Failure.Message,
                    isLoading: false,
                    canRetry: previousError.Failure.CanRetry,
                    statusIcon: previousError.Failure.StatusIcon);
                return;
            }

            _artistLookupErrors.Remove(credit.ArtistId);
        }

        if (!force
            && string.Equals(_artistLookupInFlightId, credit.ArtistId, StringComparison.OrdinalIgnoreCase)
            && _artistLookupCts is { IsCancellationRequested: false })
        {
            return;
        }

        _artistLookupCts?.Cancel();
        _artistLookupCts?.Dispose();
        var cancellation = new CancellationTokenSource();
        _artistLookupCts = cancellation;
        var generation = ++_artistLookupGeneration;
        var trackGeneration = _trackLookupGeneration;
        var artistId = credit.ArtistId;
        _artistLookupErrors.Remove(artistId);
        _artistLookupInFlightId = artistId;

        SetArtistStatus("Loading artist information...", isLoading: true, canRetry: false);
        try
        {
            var info = await musicBrainzService.FetchArtistInfoAsync(artistId, cancellation.Token);
            if (!IsCurrentArtistLookup(cancellation, generation, trackGeneration, artistId))
            {
                return;
            }

            _artistCache[artistId] = info;
            _showingGlobeFallbackArtistPage = false;
            PopulateArtistDetails(info, _trackInfo.Artist);
            SetArtistReady();
            UpdateHeaderForSelectedPage();
            UpdateHeroForSelectedPage();
            _ = LoadGlobeMusicInfoAsync(_globeArtistPage, info.Name, info.Name, trackGeneration);
            _ = LoadArtistCatalogAsync(info.ArtistId, info.Name, info, trackGeneration);
            _ = LoadArtistEnrichmentAsync(info, trackGeneration);
            await TryLoadArtistPhotoAsync(
                info,
                cancellation,
                generation,
                trackGeneration,
                artistId);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!IsCurrentArtistLookup(cancellation, generation, trackGeneration, artistId))
            {
                return;
            }

            var failure = ClassifyLookupFailure(ex);
            _artistLookupErrors[artistId] = CacheLookupFailure(failure);
            _pendingArtistPictureFailureIcon = failure.StatusIcon;
            SetArtistStatus(failure.Message, isLoading: false, canRetry: failure.CanRetry, statusIcon: failure.StatusIcon);
            UpdateHeroForSelectedPage();
        }
        finally
        {
            if (ReferenceEquals(_artistLookupCts, cancellation))
            {
                _artistLookupInFlightId = string.Empty;
            }
        }
    }

    private async Task LoadArtistPhotoForCachedInfoAsync(MusicBrainzArtistInfo info)
    {
        if (_artistArtworkService is null
            || !HasArtistPhotoSource(info)
            || !IsArtistPhotoRetryDue(info.ArtistId)
            || (string.Equals(_artistLookupInFlightId, info.ArtistId, StringComparison.OrdinalIgnoreCase)
                && _artistLookupCts is { IsCancellationRequested: false }))
        {
            return;
        }

        _artistLookupCts?.Cancel();
        _artistLookupCts?.Dispose();
        var cancellation = new CancellationTokenSource();
        _artistLookupCts = cancellation;
        var generation = ++_artistLookupGeneration;
        var trackGeneration = _trackLookupGeneration;
        _artistLookupInFlightId = info.ArtistId;

        try
        {
            await TryLoadArtistPhotoAsync(
                info,
                cancellation,
                generation,
                trackGeneration,
                info.ArtistId);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_artistLookupCts, cancellation))
            {
                _artistLookupInFlightId = string.Empty;
            }
        }
    }

    private static bool HasArtistPhotoSource(MusicBrainzArtistInfo info)
    {
        return !string.IsNullOrWhiteSpace(info.ImagePageUrl)
               || !string.IsNullOrWhiteSpace(info.WikidataUrl);
    }

    private async Task TryLoadArtistPhotoAsync(
        MusicBrainzArtistInfo info,
        CancellationTokenSource cancellation,
        int generation,
        int trackGeneration,
        string artistId)
    {
        var artistArtworkService = _artistArtworkService;
        if (artistArtworkService is null
            || !HasArtistPhotoSource(info)
            || !IsArtistPhotoRetryDue(artistId))
        {
            return;
        }

        try
        {
            var fetchResult = await artistArtworkService.FetchWithOutcomeAsync(
                artistId,
                info.ImagePageUrl,
                info.WikidataUrl,
                cancellation.Token);
            if (!IsCurrentArtistLookup(cancellation, generation, trackGeneration, artistId))
            {
                return;
            }

            if (fetchResult.Value is not { } details)
            {
                _pendingArtistPictureFailureIcon = fetchResult.FailureIcon;
                DeferArtistPhotoRetry(artistId);
                UpdateHeroForSelectedPage();
                return;
            }

            var artwork = await _artworkLoader.LoadAsync(details.Data, cancellation.Token);
            if (!IsCurrentArtistLookup(cancellation, generation, trackGeneration, artistId))
            {
                return;
            }

            _pendingArtistPictureFailureIcon = LoadingStatusIcon.None;
            CacheArtistPhoto(
                artistId,
                new ArtistHeroPhoto(
                    artwork.Preview,
                    details.SourcePageUrl,
                    details.Attribution,
                    details.LicenseName,
                    details.LicenseUrl));
            _artistPhotoRetryNotBefore.Remove(artistId);
            UpdateHeroForSelectedPage();
            if (_trackInfo is not null && _artistCache.TryGetValue(artistId, out var currentArtist))
            {
                PopulateArtistDetails(currentArtist, _trackInfo.Artist);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or IOException
                                   or InvalidDataException
                                   or NotSupportedException
                                   or ObjectDisposedException
                                   or TimeoutException
                                   or OperationCanceledException)
        {
            // Artist details remain useful even when the optional photo cannot be shown.
            if (IsCurrentArtistLookup(cancellation, generation, trackGeneration, artistId))
            {
                _pendingArtistPictureFailureIcon = LoadingFailureClassifier.ClassifyException(ex);
                DeferArtistPhotoRetry(artistId);
                UpdateHeroForSelectedPage();
            }
        }
    }

    private bool IsArtistPhotoRetryDue(string artistId)
    {
        if (_artistPhotoCache.ContainsKey(artistId))
        {
            return false;
        }

        if (!_artistPhotoRetryNotBefore.TryGetValue(artistId, out var retryNotBefore))
        {
            return true;
        }

        if (DateTimeOffset.UtcNow < retryNotBefore)
        {
            return false;
        }

        _artistPhotoRetryNotBefore.Remove(artistId);
        return true;
    }

    private void DeferArtistPhotoRetry(string artistId)
    {
        _artistPhotoRetryNotBefore[artistId] = DateTimeOffset.UtcNow + ArtistPhotoRetryCooldown;
    }

    private void CacheArtistPhoto(string artistId, ArtistHeroPhoto photo)
    {
        if (_artistPhotoCache.TryGetValue(artistId, out var previous))
        {
            _artistPhotoCachedPixels -= GetArtworkPixels(previous.Artwork);
        }
        else
        {
            _artistPhotoCacheOrder.Enqueue(artistId);
        }

        _artistPhotoCache[artistId] = photo;
        _artistPhotoCachedPixels += GetArtworkPixels(photo.Artwork);
        while ((_artistPhotoCache.Count > MaxArtistPhotoCacheEntries
                || _artistPhotoCachedPixels > MaxArtistPhotoCachePixels)
               && _artistPhotoCacheOrder.TryDequeue(out var oldestArtistId))
        {
            if (_artistPhotoCache.Remove(oldestArtistId, out var evicted))
            {
                _artistPhotoCachedPixels -= GetArtworkPixels(evicted.Artwork);
            }
        }
    }

    private static long GetArtworkPixels(BitmapSource artwork)
    {
        return (long)artwork.PixelWidth * artwork.PixelHeight;
    }

    private async Task LoadAlbumAsync(bool force = false)
    {
        var musicBrainzService = _musicBrainzService;
        if (!_isActive || musicBrainzService is null || _trackInfo is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_trackInfo.ReleaseId))
        {
            if (CanUseGlobeAlbumFallback(_snapshot))
            {
                ShowGlobeFallbackAlbumPage(_snapshot, _trackLookupGeneration);
                return;
            }

            SetAlbumStatus(
                "Album details are not available for this recording.",
                isLoading: false,
                canRetry: false);
            return;
        }

        if (!force && _albumInfo is not null)
        {
            if (!string.Equals(_renderedAlbumReleaseId, _albumInfo.ReleaseId, StringComparison.OrdinalIgnoreCase)
                || AlbumDetailsPanel.Children.Count == 0)
            {
                PopulateAlbumDetails(_albumInfo);
            }

            SetAlbumReady();
            UpdateHeaderForSelectedPage();
            _ = LoadGlobeMusicInfoAsync(_globeAlbumPage, _albumInfo.Artist, _albumInfo.Title, _trackLookupGeneration);
            return;
        }

        if (!force && _albumLookupFailure is { } previousFailure)
        {
            if (!IsLookupRetryDue(previousFailure))
            {
                SetAlbumStatus(
                    previousFailure.Failure.Message,
                    isLoading: false,
                    canRetry: previousFailure.Failure.CanRetry,
                    statusIcon: previousFailure.Failure.StatusIcon);
                return;
            }

            _albumLookupFailure = null;
        }

        if (!force
            && string.Equals(_albumLookupInFlightId, _trackInfo.ReleaseId, StringComparison.OrdinalIgnoreCase)
            && _albumLookupCts is { IsCancellationRequested: false })
        {
            return;
        }

        _albumLookupCts?.Cancel();
        _albumLookupCts?.Dispose();
        var cancellation = new CancellationTokenSource();
        _albumLookupCts = cancellation;
        var generation = ++_albumLookupGeneration;
        var trackGeneration = _trackLookupGeneration;
        var releaseId = _trackInfo.ReleaseId;
        var recordingId = _trackInfo.RecordingId;
        _albumLookupFailure = null;
        _albumLookupInFlightId = releaseId;

        SetAlbumStatus("Loading album information...", isLoading: true, canRetry: false);
        try
        {
            var info = await musicBrainzService.FetchAlbumInfoAsync(
                releaseId,
                recordingId,
                includeArtwork: false,
                cancellationToken: cancellation.Token);
            if (!IsCurrentAlbumLookup(cancellation, generation, trackGeneration, releaseId))
            {
                return;
            }

            _albumInfo = info;
            _showingGlobeFallbackAlbumPage = false;
            PopulateAlbumDetails(info);
            SetAlbumReady();
            UpdateHeaderForSelectedPage();
            _ = LoadAlbumEnrichmentAsync(info, trackGeneration);
            _ = LoadGlobeMusicInfoAsync(_globeAlbumPage, info.Artist, info.Title, trackGeneration);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!IsCurrentAlbumLookup(cancellation, generation, trackGeneration, releaseId))
            {
                return;
            }

            var failure = ClassifyLookupFailure(ex);
            _albumLookupFailure = CacheLookupFailure(failure);
            SetAlbumStatus(failure.Message, isLoading: false, canRetry: failure.CanRetry, statusIcon: failure.StatusIcon);
        }
        finally
        {
            if (ReferenceEquals(_albumLookupCts, cancellation))
            {
                _albumLookupInFlightId = string.Empty;
            }
        }
    }

    private bool IsCurrentTrackLookup(
        CancellationTokenSource cancellation,
        int generation,
        string key)
    {
        return _isActive
            && !cancellation.IsCancellationRequested
            && ReferenceEquals(_trackLookupCts, cancellation)
            && generation == _trackLookupGeneration
            && string.Equals(key, _snapshotKey, StringComparison.Ordinal);
    }

    private bool IsCurrentArtistLookup(
        CancellationTokenSource cancellation,
        int generation,
        int trackGeneration,
        string artistId)
    {
        var selectedId = (ArtistSelector.SelectedItem as MusicBrainzArtistCredit)?.ArtistId
            ?? _trackInfo?.ArtistCredits.FirstOrDefault()?.ArtistId;
        return _isActive
            && !cancellation.IsCancellationRequested
            && ReferenceEquals(_artistLookupCts, cancellation)
            && generation == _artistLookupGeneration
            && trackGeneration == _trackLookupGeneration
            && string.Equals(artistId, selectedId, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsCurrentAlbumLookup(
        CancellationTokenSource cancellation,
        int generation,
        int trackGeneration,
        string releaseId)
    {
        return _isActive
            && !cancellation.IsCancellationRequested
            && ReferenceEquals(_albumLookupCts, cancellation)
            && generation == _albumLookupGeneration
            && trackGeneration == _trackLookupGeneration
            && string.Equals(releaseId, _trackInfo?.ReleaseId, StringComparison.OrdinalIgnoreCase);
    }

    private async Task LoadTrackEnrichmentAsync(MusicBrainzTrackInfo info, int trackGeneration)
    {
        if (!_isActive || string.IsNullOrWhiteSpace(info.RecordingId))
        {
            return;
        }

        _trackEnrichmentCts?.Cancel();
        _trackEnrichmentCts?.Dispose();
        var cts = new CancellationTokenSource();
        _trackEnrichmentCts = cts;
        var enrichmentGeneration = ++_trackEnrichmentGeneration;

        bool IsStillCurrent() =>
            _isActive
            && !cts.IsCancellationRequested
            && ReferenceEquals(_trackEnrichmentCts, cts)
            && enrichmentGeneration == _trackEnrichmentGeneration
            && trackGeneration == _trackLookupGeneration
            && string.Equals(_trackInfo?.RecordingId, info.RecordingId, StringComparison.OrdinalIgnoreCase);

        try
        {
            var lastFmTask = _lastFmService is { IsConfigured: true, IsKeyRefused: false } lastFmService
                ? lastFmService.GetTrackEnrichmentAsync(info.Artist, info.Title, cts.Token)
                : Task.FromResult<LastFmTrackEnrichment?>(null);

            MusicBrainzTrackDetails? details = null;
            if (_musicBrainzService is { } musicBrainzService)
            {
                try
                {
                    details = await musicBrainzService.FetchTrackDetailsAsync(info.RecordingId, cts.Token);
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    // Base track info remains visible even if extra credits/links are unavailable.
                }
            }

            if (!IsStillCurrent())
            {
                return;
            }

            if (details is not null)
            {
                _trackDetails = details;
                PopulateTrackDetails(info);
            }

            Task<WikimediaSummaryInfo?> summaryTask =
                _wikimediaSummaryService is { } summaryService
                && details is not null
                && (!string.IsNullOrWhiteSpace(details.WikipediaUrl) || !string.IsNullOrWhiteSpace(details.WikidataUrl))
                    ? summaryService.FetchSummaryAsync(details.WikipediaUrl, details.WikidataUrl, cts.Token)
                    : Task.FromResult<WikimediaSummaryInfo?>(null);

            await Task.WhenAll(summaryTask, lastFmTask);
            if (!IsStillCurrent())
            {
                return;
            }

            var changed = false;
            var summary = await summaryTask;
            if (summary is not null)
            {
                _trackSummary = summary;
                changed = true;
            }

            var lastFm = await lastFmTask;
            if (lastFm is not null)
            {
                _trackLastFm = lastFm;
                changed = true;
            }

            if (changed)
            {
                PopulateTrackDetails(info);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cts.IsCancellationRequested)
        {
        }
    }

    private bool NeedsArtistEnrichment(MusicBrainzArtistInfo info)
    {
        if (string.Equals(_artistEnrichmentInFlightId, info.ArtistId, StringComparison.OrdinalIgnoreCase)
            && _artistEnrichmentCts is { IsCancellationRequested: false })
        {
            return false;
        }

        var needsSummary = !_artistSummaryCache.ContainsKey(info.ArtistId)
            && _wikimediaSummaryService is not null
            && (!string.IsNullOrWhiteSpace(info.WikipediaUrl) || !string.IsNullOrWhiteSpace(info.WikidataUrl));
        var needsLastFm = !_artistLastFmCache.ContainsKey(info.ArtistId)
            && _lastFmService is { IsConfigured: true, IsKeyRefused: false };
        var needsGallery = !_artistGalleryCache.ContainsKey(info.ArtistId)
            && _artistArtworkService is not null
            && HasArtistPhotoSource(info);
        return needsSummary || needsLastFm || needsGallery;
    }

    private async Task LoadArtistEnrichmentAsync(MusicBrainzArtistInfo info, int trackGeneration)
    {
        if (!_isActive || string.IsNullOrWhiteSpace(info.ArtistId))
        {
            return;
        }

        _artistEnrichmentCts?.Cancel();
        _artistEnrichmentCts?.Dispose();
        var cts = new CancellationTokenSource();
        _artistEnrichmentCts = cts;
        var enrichmentGeneration = ++_artistEnrichmentGeneration;
        var artistId = info.ArtistId;
        _artistEnrichmentInFlightId = artistId;

        bool IsStillCurrent()
        {
            var selectedId = (ArtistSelector.SelectedItem as MusicBrainzArtistCredit)?.ArtistId
                ?? _trackInfo?.ArtistCredits.FirstOrDefault()?.ArtistId;
            return _isActive
                && !cts.IsCancellationRequested
                && ReferenceEquals(_artistEnrichmentCts, cts)
                && enrichmentGeneration == _artistEnrichmentGeneration
                && trackGeneration == _trackLookupGeneration
                && string.Equals(artistId, selectedId, StringComparison.OrdinalIgnoreCase);
        }

        try
        {
            WikimediaSummaryInfo? summary = null;
            var hasCachedSummary = _artistSummaryCache.TryGetValue(artistId, out summary);
            var summaryTask = !hasCachedSummary
                              && _wikimediaSummaryService is { } summaryService
                              && (!string.IsNullOrWhiteSpace(info.WikipediaUrl) || !string.IsNullOrWhiteSpace(info.WikidataUrl))
                ? summaryService.FetchSummaryAsync(info.WikipediaUrl, info.WikidataUrl, cts.Token)
                : Task.FromResult(summary);

            LastFmArtistEnrichment? lastFm = null;
            var hasCachedLastFm = _artistLastFmCache.TryGetValue(artistId, out lastFm);
            var lastFmTask = !hasCachedLastFm
                             && _lastFmService is { IsConfigured: true, IsKeyRefused: false } lastFmService
                ? lastFmService.GetArtistEnrichmentAsync(info.Name, cts.Token)
                : Task.FromResult(lastFm);

            await Task.WhenAll(summaryTask, lastFmTask);
            if (!IsStillCurrent())
            {
                return;
            }

            var changed = false;
            summary = await summaryTask;
            if (!hasCachedSummary)
            {
                CacheArtistSummary(artistId, summary);
                if (summary is not null)
                {
                    changed = true;
                }
            }

            lastFm = await lastFmTask;
            if (!hasCachedLastFm)
            {
                CacheArtistLastFm(artistId, lastFm);
                if (lastFm is not null)
                {
                    changed = true;
                }
            }

            if (changed && _trackInfo is not null)
            {
                PopulateArtistDetails(info, _trackInfo.Artist);
            }

            if (_artistArtworkService is { } artworkService && !_artistGalleryCache.ContainsKey(artistId))
            {
                var imageUrls = new List<string>();
                if (!string.IsNullOrWhiteSpace(info.ImagePageUrl))
                {
                    imageUrls.Add(info.ImagePageUrl);
                }

                if (info.AdditionalImagePageUrls is { Count: > 0 })
                {
                    imageUrls.AddRange(info.AdditionalImagePageUrls);
                }

                var hasAnySource = imageUrls.Count > 0
                    || !string.IsNullOrWhiteSpace(info.WikidataUrl)
                    || !string.IsNullOrWhiteSpace(summary?.CommonsCategory)
                    || summary?.WikidataImagePageUrls is { Count: > 0 };

                if (hasAnySource)
                {
                    var fetchedGallery = await artworkService.FetchGalleryAsync(
                        artistId,
                        imageUrls,
                        info.WikidataUrl,
                        summary?.CommonsCategory,
                        summary?.WikidataImagePageUrls,
                        maxPhotos: 6,
                        cancellationToken: cts.Token);
                    if (!IsStillCurrent())
                    {
                        return;
                    }

                    var decodedItems = new List<ArtistPreviewPhotoItem>(fetchedGallery.Count);
                    foreach (var item in fetchedGallery)
                    {
                        try
                        {
                            var loaded = await _artworkLoader.LoadAsync(item.Data, cts.Token);
                            decodedItems.Add(new ArtistPreviewPhotoItem(
                                loaded.Preview,
                                item.SourcePageUrl,
                                item.Attribution,
                                item.LicenseName,
                                item.LicenseUrl));
                        }
                        catch (OperationCanceledException) when (cts.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception)
                        {
                        }
                    }

                    if (!IsStillCurrent())
                    {
                        return;
                    }

                    if (decodedItems.Count > 0)
                    {
                        CacheArtistGallery(artistId, decodedItems);
                        if (!_artistPhotoCache.ContainsKey(artistId))
                        {
                            var first = decodedItems[0];
                            CacheArtistPhoto(
                                artistId,
                                new ArtistHeroPhoto(
                                    first.Preview,
                                    first.SourcePageUrl,
                                    first.Attribution,
                                    first.LicenseName,
                                    first.LicenseUrl));
                            _artistPhotoRetryNotBefore.Remove(artistId);
                            UpdateHeroForSelectedPage();
                        }

                        if (_trackInfo is not null)
                        {
                            PopulateArtistDetails(info, _trackInfo.Artist);
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cts.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_artistEnrichmentCts, cts))
            {
                _artistEnrichmentInFlightId = string.Empty;
            }
        }
    }

    private async Task LoadAlbumEnrichmentAsync(MusicBrainzAlbumInfo info, int trackGeneration)
    {
        if (!_isActive || string.IsNullOrWhiteSpace(info.ReleaseId))
        {
            return;
        }

        _albumEnrichmentCts?.Cancel();
        _albumEnrichmentCts?.Dispose();
        var cts = new CancellationTokenSource();
        _albumEnrichmentCts = cts;
        var enrichmentGeneration = ++_albumEnrichmentGeneration;

        bool IsStillCurrent() =>
            _isActive
            && !cts.IsCancellationRequested
            && ReferenceEquals(_albumEnrichmentCts, cts)
            && enrichmentGeneration == _albumEnrichmentGeneration
            && trackGeneration == _trackLookupGeneration
            && string.Equals(_albumInfo?.ReleaseId, info.ReleaseId, StringComparison.OrdinalIgnoreCase);

        try
        {
            var summaryTask = _wikimediaSummaryService is { } summaryService
                              && (!string.IsNullOrWhiteSpace(info.WikipediaUrl) || !string.IsNullOrWhiteSpace(info.WikidataUrl))
                ? summaryService.FetchSummaryAsync(info.WikipediaUrl, info.WikidataUrl, cts.Token)
                : Task.FromResult<WikimediaSummaryInfo?>(null);

            var lastFmTask = _lastFmService is { IsConfigured: true, IsKeyRefused: false } lastFmService
                ? lastFmService.GetAlbumEnrichmentAsync(info.Artist, info.Title, cts.Token)
                : Task.FromResult<LastFmAlbumEnrichment?>(null);

            await Task.WhenAll(summaryTask, lastFmTask);
            if (!IsStillCurrent())
            {
                return;
            }

            var changed = false;
            var summary = await summaryTask;
            if (summary is not null)
            {
                _albumSummary = summary;
                changed = true;
            }

            var lastFm = await lastFmTask;
            if (lastFm is not null)
            {
                _albumLastFm = lastFm;
                changed = true;
            }

            if (changed)
            {
                RefreshAlbumEnrichmentSlots(info);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cts.IsCancellationRequested)
        {
        }
    }

    private void CacheArtistSummary(string artistId, WikimediaSummaryInfo? summary)
    {
        if (!_artistSummaryCache.ContainsKey(artistId))
        {
            _artistSummaryCacheOrder.Enqueue(artistId);
        }

        _artistSummaryCache[artistId] = summary;
        while (_artistSummaryCache.Count > MaxArtistEnrichmentCacheEntries
               && _artistSummaryCacheOrder.TryDequeue(out var oldest))
        {
            _artistSummaryCache.Remove(oldest);
        }
    }

    private void CacheArtistLastFm(string artistId, LastFmArtistEnrichment? enrichment)
    {
        if (!_artistLastFmCache.ContainsKey(artistId))
        {
            _artistLastFmCacheOrder.Enqueue(artistId);
        }

        _artistLastFmCache[artistId] = enrichment;
        while (_artistLastFmCache.Count > MaxArtistEnrichmentCacheEntries
               && _artistLastFmCacheOrder.TryDequeue(out var oldest))
        {
            _artistLastFmCache.Remove(oldest);
        }
    }

    private void CacheArtistGallery(string artistId, IReadOnlyList<ArtistPreviewPhotoItem> items)
    {
        var pixels = items.Sum(item => GetArtworkPixels(item.Preview));
        if (_artistGalleryCache.TryGetValue(artistId, out var previous))
        {
            _artistGalleryCachedPixels -= previous.Sum(item => GetArtworkPixels(item.Preview));
        }
        else
        {
            _artistGalleryCacheOrder.Enqueue(artistId);
        }

        _artistGalleryCache[artistId] = items;
        _artistGalleryCachedPixels += pixels;
        while ((_artistGalleryCache.Count > MaxArtistGalleryCacheEntries
                || _artistGalleryCachedPixels > MaxArtistGalleryCachePixels)
               && _artistGalleryCacheOrder.TryDequeue(out var oldest))
        {
            if (_artistGalleryCache.Remove(oldest, out var evicted))
            {
                _artistGalleryCachedPixels -= evicted.Sum(item => GetArtworkPixels(item.Preview));
            }
        }
    }

    private static void AddSection(Panel panel, string title)
    {
        AddSectionHeaderRule(panel, title);
    }

    private static void AddDetail(Panel panel, string label, string? value, bool prominent = false)
    {
        value = value?.Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var valueBlock = new TextBlock
        {
            Foreground = PrimaryTextBrush,
            FontSize = prominent ? 14 : 13,
            FontWeight = prominent ? FontWeights.SemiBold : FontWeights.Normal,
            Text = value,
            TextWrapping = TextWrapping.Wrap
        };
        AddDetailRow(panel, label, valueBlock, prominent);
    }

    private static void AddDetailRow(Panel panel, string label, FrameworkElement valueElement, bool prominent)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, prominent ? 6 : 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var labelBlock = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, prominent ? 2 : 1, 0, 0),
            Foreground = LabelTextBrush,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Text = label
        };
        Grid.SetColumn(valueElement, 1);
        row.Children.Add(labelBlock);
        row.Children.Add(valueElement);
        panel.Children.Add(row);
    }

    // MusicBrainz reports ISO 3166-1 alpha-2 codes plus a few user-assigned ones;
    // Europe (XE) maps to the EU flag, the rest (XW, XU, legacy states) stay text.
    private static void AddCountryDetail(Panel panel, string label, string? countryCode)
    {
        countryCode = countryCode?.Trim();
        if (string.IsNullOrWhiteSpace(countryCode))
        {
            return;
        }

        if (TryCreateGlossyFlag(countryCode) is { } flag)
        {
            var stack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            stack.Children.Add(flag);
            stack.Children.Add(new TextBlock
            {
                Margin = new Thickness(8, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = PrimaryTextBrush,
                FontSize = 13,
                Text = GetCountryDisplayName(countryCode)
            });
            AddDetailRow(panel, label, stack, prominent: false);
        }
        else
        {
            AddDetail(panel, label, GetCountryDisplayName(countryCode));
        }
    }

    private static FrameworkElement? TryCreateGlossyFlag(string countryCode)
    {
        var flagCode = countryCode.ToLowerInvariant() switch
        {
            "xe" => "eu",
            "uk" => "gb",
            var code => code
        };
        if (flagCode.Length != 2
            || !flagCode.All(char.IsAsciiLetterLower)
            || !File.Exists(Path.Combine(AppContext.BaseDirectory, "Resources", "Flags", $"{flagCode}.png")))
        {
            return null;
        }

        if (!FlagBitmapCache.TryGetValue(flagCode, out var source))
        {
            try
            {
                source = (BitmapSource)IconImageSource.LoadSiteImage($"Resources/Flags/{flagCode}.png");
                FlagBitmapCache[flagCode] = source;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidCastException)
            {
                return null;
            }
        }

        const double height = 20;
        const double cornerRadius = 3;
        var aspect = source.PixelHeight > 0 ? (double)source.PixelWidth / source.PixelHeight : 1.5;
        var width = Math.Round(Math.Clamp(height * aspect, 20, 34));

        var faceClip = CreateFrozenRoundedClip(width, height, cornerRadius);
        var opacityMask = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
        opacityMask.Freeze();

        var face = new Grid
        {
            Width = width,
            Height = height,
            Clip = faceClip,
            // Keeps the gloss and bevel off transparent areas of non-rectangular flags (Nepal).
            OpacityMask = opacityMask
        };

        var image = new Image
        {
            Source = source,
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        face.Children.Add(image);

        // Lower shading gives the face some curvature under the highlight.
        face.Children.Add(new Border { Background = FlagLowerShadeBrush });

        // Glass highlight: bright upper half ending in a hard edge at the middle.
        face.Children.Add(new Border { Background = FlagHighlightBrush });

        // Bevel: light top rim fading into a darker bottom rim.
        face.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(cornerRadius),
            BorderThickness = new Thickness(1),
            BorderBrush = FlagBevelBrush
        });

        var countryName = GetCountryDisplayName(countryCode);
        var container = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 0, 1),
            Child = face,
            ToolTip = countryName,
            Effect = FlagShadow
        };
        System.Windows.Automation.AutomationProperties.SetName(container, countryName);
        return container;
    }

    private static string GetCountryDisplayName(string countryCode)
    {
        if (string.Equals(countryCode, "XE", StringComparison.OrdinalIgnoreCase))
        {
            return "Europe";
        }

        try
        {
            return new System.Globalization.RegionInfo(countryCode).EnglishName;
        }
        catch (ArgumentException)
        {
            return countryCode.ToUpperInvariant();
        }
    }

    private static void AddAlbumTrack(
        Panel panel,
        MusicBrainzAlbumTrack track,
        string albumArtist,
        bool isCurrentTrack)
    {
        var row = new Grid
        {
            MinHeight = 38
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

        void AddCurrentTrackLayer(
            VerticalAlignment alignment,
            double opacity,
            double? height = null)
        {
            var layer = new Image
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = alignment,
                Source = CurrentAlbumTrackHighlightSource,
                Stretch = Stretch.Fill,
                Opacity = opacity,
                SnapsToDevicePixels = height.HasValue,
                IsHitTestVisible = false
            };
            if (height is { } fixedHeight)
            {
                layer.Height = fixedHeight;
            }

            Grid.SetColumn(layer, 1);
            Grid.SetColumnSpan(layer, 2);
            row.Children.Add(layer);
        }

        if (isCurrentTrack)
        {
            AddCurrentTrackLayer(VerticalAlignment.Stretch, 0.42);
            AddCurrentTrackLayer(VerticalAlignment.Top, 0.72, 1);
            AddCurrentTrackLayer(VerticalAlignment.Bottom, 0.72, 1);
        }

        var number = !string.IsNullOrWhiteSpace(track.Number)
            ? track.Number
            : track.Position > 0 ? track.Position.ToString() : string.Empty;
        row.Children.Add(new TextBlock
        {
            Margin = new Thickness(3, 7, 8, 8),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Foreground = TrackNumberBrush,
            FontSize = 11.5,
            Text = number
        });

        var titlePanel = new StackPanel { Margin = new Thickness(0, 5, 10, 6) };
        var titleBlock = new MarqueeText
        {
            Foreground = TrackTitleBrush,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Text = track.Title
        };
        var trackRecordingUrl = MusicBrainzService.BuildRecordingUrl(track.RecordingId);
        if (MusicInfoLinks.TryNormalizeExternalUri(trackRecordingUrl, out var trackUri))
        {
            titleBlock.Cursor = Cursors.Hand;
            titleBlock.ToolTip = $"Open {track.Title} on MusicBrainz";
            titleBlock.MouseEnter += (_, _) => titleBlock.Foreground = LinkBrush;
            titleBlock.MouseLeave += (_, _) => titleBlock.Foreground = TrackTitleBrush;
            titleBlock.MouseLeftButtonDown += (_, e) => e.Handled = true;
            titleBlock.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                MusicInfoLinks.TryOpenExternalUrl(trackUri.AbsoluteUri);
            };
        }

        titlePanel.Children.Add(titleBlock);

        var trackArtist = !string.IsNullOrWhiteSpace(track.Artist)
            ? track.Artist.Trim()
            : albumArtist?.Trim();
        if (!string.IsNullOrWhiteSpace(trackArtist))
        {
            titlePanel.Children.Add(new MarqueeText
            {
                FontSize = 10.5,
                Foreground = TrackArtistBrush,
                Text = trackArtist
            });
        }

        Grid.SetColumn(titlePanel, 1);
        row.Children.Add(titlePanel);

        var duration = new TextBlock
        {
            Margin = new Thickness(4, 7, 9, 8),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Foreground = TrackDurationBrush,
            FontSize = 11.5,
            Text = FormatDuration(track.Duration)
        };
        Grid.SetColumn(duration, 2);
        row.Children.Add(duration);
        panel.Children.Add(row);
    }

    private static void AddAlbumMediumHeader(Panel panel, MusicBrainzAlbumTrack track)
    {
        var title = !string.IsNullOrWhiteSpace(track.MediumTitle)
            ? track.MediumTitle
            : track.MediumPosition > 0 ? $"Disc {track.MediumPosition}" : "Disc";
        if (!string.IsNullOrWhiteSpace(track.MediumFormat)
            && !string.Equals(title, track.MediumFormat, StringComparison.OrdinalIgnoreCase))
        {
            title += $"  ·  {track.MediumFormat}";
        }

        panel.Children.Add(new TextBlock
        {
            Margin = new Thickness(2, 11, 0, 6),
            Foreground = Brushes.White,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Text = title
        });
    }

    private void ConfigureArtistSelector(IReadOnlyList<MusicBrainzArtistCredit> credits)
    {
        _isUpdatingArtistSelector = true;
        try
        {
            ArtistSelector.ItemsSource = credits;
            ArtistSelector.SelectedIndex = credits.Count > 0 ? 0 : -1;
            ArtistSelectorPanel.Visibility = credits.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _isUpdatingArtistSelector = false;
        }

        UpdateHeaderForSelectedPage();
        UpdateHeroForSelectedPage();
    }

    private void ResetDetails()
    {
        _albumTrackBatchGeneration++;
        _renderedArtistId = string.Empty;
        _renderedAlbumReleaseId = string.Empty;
        _artistEnrichmentInFlightId = string.Empty;
        _albumEnrichmentTopSlot = null;
        _albumEnrichmentMidSlot = null;
        _albumEnrichmentBottomSlot = null;
        ResetGlobeMusicState();
        ResetArtistCatalogSlots();
        _trackInfo = null;
        _trackDetails = null;
        _trackSummary = null;
        _trackLastFm = null;
        _albumInfo = null;
        _albumSummary = null;
        _albumLastFm = null;
        _artistCache.Clear();
        _artistLookupErrors.Clear();
        _trackLookupInFlightKey = string.Empty;
        _trackLookupCompletedKey = string.Empty;
        _trackLookupFailure = null;
        _trackRetryNotBefore = DateTimeOffset.MinValue;
        _artistLookupInFlightId = string.Empty;
        _albumLookupInFlightId = string.Empty;
        _albumLookupFailure = null;
        TrackDetailsPanel.Children.Clear();
        ArtistDetailsPanel.Children.Clear();
        AlbumDetailsPanel.Children.Clear();
        TrackScrollViewer.ScrollToTop();
        ArtistScrollViewer.ScrollToTop();
        AlbumScrollViewer.ScrollToTop();
        _isUpdatingArtistSelector = true;
        ArtistSelector.ItemsSource = null;
        ArtistSelectorPanel.Visibility = Visibility.Collapsed;
        _isUpdatingArtistSelector = false;
        SetTrackStatus("Finding track information...", isLoading: true, canRetry: false);
        SetArtistStatus("Finding the matching artist...", isLoading: true, canRetry: false);
        SetAlbumStatus("Finding the matching album...", isLoading: true, canRetry: false);
        UpdateHeroForSelectedPage();
    }

    private void SetTrackReady()
    {
        TrackLoadingWheel.IsAnimating = false;
        TrackStatusPanel.Visibility = Visibility.Collapsed;
        TrackScrollViewer.Visibility = Visibility.Visible;
    }

    private void SetArtistReady()
    {
        ArtistLoadingWheel.IsAnimating = false;
        ArtistStatusPanel.Visibility = Visibility.Collapsed;
        ArtistScrollViewer.Visibility = Visibility.Visible;
    }

    private void SetAlbumReady()
    {
        AlbumLoadingWheel.IsAnimating = false;
        AlbumStatusPanel.Visibility = Visibility.Collapsed;
        AlbumScrollViewer.Visibility = Visibility.Visible;
    }

    private void SetTrackStatus(
        string message,
        bool isLoading,
        bool canRetry,
        LoadingStatusIcon statusIcon = LoadingStatusIcon.Warning)
    {
        ApplyPageStatus(
            TrackScrollViewer,
            TrackStatusPanel,
            TrackLoadingWheel,
            TrackWarningIcon,
            TrackStatusText,
            TrackRetryButton,
            message,
            isLoading,
            canRetry,
            statusIcon);
    }

    private void SetArtistStatus(
        string message,
        bool isLoading,
        bool canRetry,
        LoadingStatusIcon statusIcon = LoadingStatusIcon.Warning)
    {
        ApplyPageStatus(
            ArtistScrollViewer,
            ArtistStatusPanel,
            ArtistLoadingWheel,
            ArtistWarningIcon,
            ArtistStatusText,
            ArtistRetryButton,
            message,
            isLoading,
            canRetry,
            statusIcon);
    }

    private void SetAlbumStatus(
        string message,
        bool isLoading,
        bool canRetry,
        LoadingStatusIcon statusIcon = LoadingStatusIcon.Warning)
    {
        ApplyPageStatus(
            AlbumScrollViewer,
            AlbumStatusPanel,
            AlbumLoadingWheel,
            AlbumWarningIcon,
            AlbumStatusText,
            AlbumRetryButton,
            message,
            isLoading,
            canRetry,
            statusIcon);
    }

    private static void ApplyPageStatus(
        ScrollViewer scrollViewer,
        FrameworkElement statusPanel,
        BusyWheelImage loadingWheel,
        Image statusIconImage,
        TextBlock statusText,
        FrameworkElement retryHost,
        string message,
        bool isLoading,
        bool canRetry,
        LoadingStatusIcon statusIcon)
    {
        scrollViewer.Visibility = Visibility.Collapsed;
        statusPanel.Visibility = Visibility.Visible;
        statusText.Text = message;

        var showWheel = isLoading && LoadingVeilAssets.BusyWheelFrames.Count > 0;
        loadingWheel.IsAnimating = showWheel;
        loadingWheel.Visibility = showWheel ? Visibility.Visible : Visibility.Collapsed;

        var iconSource = isLoading ? null : LoadingVeilAssets.GetStatusIcon(statusIcon);
        if (iconSource is not null)
        {
            statusIconImage.Source = iconSource;
            statusIconImage.Visibility = Visibility.Visible;
        }
        else
        {
            statusIconImage.Visibility = Visibility.Collapsed;
        }

        retryHost.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateHeaderFromSnapshot(MediaSnapshot snapshot)
    {
        HeaderTitleText.Text = snapshot.HasSession && !string.IsNullOrWhiteSpace(snapshot.Title)
            ? snapshot.Title.Trim()
            : "No active track";
        HeaderArtistText.Text = snapshot.Artist.Trim();
    }

    private void UpdateHeaderFromMatch(MusicBrainzTrackInfo info)
    {
        HeaderTitleText.Text = FirstNonEmpty(info.Title, _snapshot.Title);
        HeaderArtistText.Text = FirstNonEmpty(info.Artist, _snapshot.Artist);
    }

    private void UpdateHeaderForSelectedPage()
    {
        if (InfoTabs.SelectedItem == ArtistTab)
        {
            var selectedCredit = ArtistSelector.SelectedItem as MusicBrainzArtistCredit
                ?? _trackInfo?.ArtistCredits.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(selectedCredit?.ArtistId)
                && _artistCache.TryGetValue(selectedCredit.ArtistId, out var artistInfo))
            {
                HeaderTitleText.Text = FirstNonEmpty(artistInfo.Name, selectedCredit.Name, _snapshot.Artist);
                HeaderArtistText.Text = FirstNonEmpty(artistInfo.Aliases.FirstOrDefault(
                    alias => !string.IsNullOrWhiteSpace(alias)));
                return;
            }

            HeaderTitleText.Text = FirstNonEmpty(selectedCredit?.Name, _snapshot.Artist, "Artist");
            HeaderArtistText.Text = string.Empty;
            return;
        }

        if (InfoTabs.SelectedItem == AlbumTab)
        {
            HeaderTitleText.Text = FirstNonEmpty(_albumInfo?.Title, _trackInfo?.Album, _snapshot.Album, "Album");
            HeaderArtistText.Text = FirstNonEmpty(_snapshot.Title, _trackInfo?.Title);
            return;
        }

        if (_trackInfo is not null)
        {
            UpdateHeaderFromMatch(_trackInfo);
            return;
        }

        UpdateHeaderFromSnapshot(_snapshot);
    }

    private void UpdateHeroForSelectedPage()
    {
        if (_isHeroTransitioning)
        {
            return;
        }

        if (InfoTabs.SelectedItem == ArtistTab)
        {
            var selectedCredit = ArtistSelector.SelectedItem as MusicBrainzArtistCredit
                ?? _trackInfo?.ArtistCredits.FirstOrDefault();
            var artistName = selectedCredit?.Name
                ?? _snapshot.Artist;
            if (!string.IsNullOrWhiteSpace(selectedCredit?.ArtistId)
                && _artistPhotoCache.TryGetValue(selectedCredit.ArtistId, out var photo))
            {
                ShowArtistPhoto(photo);
                return;
            }

            var isPending = IsArtistPicturePending(selectedCredit);
            if (isPending && _lastArtistPicture is not null)
            {
                // The previous artist picture stays on screen. For the same artist
                // it stays as it is; for another artist it grays under the busy
                // wheel until the new photo fades in.
                ShowHeldArtistPicture();
                if (IsSameArtistAsLastPicture(selectedCredit))
                {
                    HideArtistPictureLoading(immediately: false);
                }
                else
                {
                    SetArtistPictureLoading(true);
                }

                return;
            }

            // No picture to hold: the composed initials tile shows, under the
            // busy wheel while a photo may still come.
            UpdateArtistIdentity(artistName);
            SetArtistPictureLoading(isPending);
            ArtistIdentityPanel.Visibility = Visibility.Visible;
            HeroArtLoadingHost.Visibility = Visibility.Collapsed;
            HeroArtworkPlaceholder.Visibility = Visibility.Collapsed;
            HeroArtworkImage.Visibility = Visibility.Collapsed;
            HeroArtworkImage.ToolTip = null;
            HeroArtworkImage.Cursor = Cursors.Arrow;
            HeroArtVideoImage.Visibility = Visibility.Collapsed;
            HeroArtFrozenFrameImage.Visibility = Visibility.Collapsed;
            SetBackdropArtwork(_snapshot.CoverArt);
            return;
        }

        ShowArtworkHero(_snapshot.CoverArt);
    }

    private void ShowArtworkHero(BitmapSource? artwork, bool showAnimatedArtwork = true)
    {
        HideArtistPictureLoading(immediately: true);
        ArtistIdentityPanel.Visibility = Visibility.Collapsed;
        HeroArtLoadingHost.Visibility = Visibility.Visible;
        HeroArtworkPlaceholder.Visibility = artwork is null ? Visibility.Visible : Visibility.Collapsed;
        HeroArtworkImage.Visibility = Visibility.Visible;
        HeroArtVideoImage.Visibility = showAnimatedArtwork ? Visibility.Visible : Visibility.Collapsed;
        HeroArtFrozenFrameImage.Visibility = showAnimatedArtwork ? Visibility.Visible : Visibility.Collapsed;
        HeroArtworkImage.Source = artwork;
        HeroArtworkImage.ToolTip = null;
        HeroArtworkImage.Cursor = Cursors.Arrow;
        SetBackdropArtwork(artwork);
    }

    private void ShowArtistPhoto(ArtistHeroPhoto photo)
    {
        _lastArtistPicture = photo.Artwork;
        _lastArtistPictureArtistId = ArtistIdForPhoto(photo);
        HideArtistPictureLoading(immediately: false);
        ArtistIdentityPanel.Visibility = Visibility.Collapsed;
        HeroArtLoadingHost.Visibility = Visibility.Collapsed;
        HeroArtworkPlaceholder.Visibility = Visibility.Collapsed;
        HeroArtworkImage.Visibility = Visibility.Visible;
        HeroArtVideoImage.Visibility = Visibility.Collapsed;
        HeroArtFrozenFrameImage.Visibility = Visibility.Collapsed;
        HeroArtworkImage.Source = photo.Artwork;
        HeroArtworkImage.ToolTip = FormatArtistPhotoTooltip(photo);
        HeroArtworkImage.Cursor = Cursors.Hand;
        SetBackdropArtwork(photo.Artwork);
    }

    private void HeroArtworkImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (TryGetHeroArtistPreviewContext(out _, out _))
        {
            // Prevent MainWindow.Window_MouseLeftButtonDown from starting DragMove and swallowing click-up.
            e.Handled = true;
        }
    }

    private void HeroArtworkImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!TryGetHeroArtistPreviewContext(out var artistName, out var photos))
        {
            return;
        }

        e.Handled = true;
        OpenArtistPhotoPreview(artistName, photos, 0);
    }

    private bool TryGetHeroArtistPreviewContext(
        out string artistName,
        out IReadOnlyList<ArtistPreviewPhotoItem> photos)
    {
        artistName = string.Empty;
        photos = [];
        if (InfoTabs.SelectedItem != ArtistTab || _isHeroTransitioning)
        {
            return false;
        }

        var selectedCredit = ArtistSelector.SelectedItem as MusicBrainzArtistCredit
            ?? _trackInfo?.ArtistCredits.FirstOrDefault();
        var artistId = !string.IsNullOrWhiteSpace(selectedCredit?.ArtistId)
            ? selectedCredit.ArtistId
            : _lastArtistPictureArtistId;
        if (string.IsNullOrWhiteSpace(artistId))
        {
            return false;
        }

        photos = GetAvailableArtistPhotos(artistId);
        if (photos.Count == 0)
        {
            return false;
        }

        artistName = _artistCache.TryGetValue(artistId, out var artistInfo)
            ? FirstNonEmpty(artistInfo.Name, selectedCredit?.Name, _snapshot.Artist)
            : FirstNonEmpty(selectedCredit?.Name, _lastArtistPictureArtistName, _snapshot.Artist);
        return true;
    }

    private static string? FormatArtistPhotoTooltip(ArtistHeroPhoto photo)
    {
        var lines = new[]
        {
            photo.Attribution.Trim(),
            photo.LicenseName.Trim(),
            photo.SourcePageUrl.Trim(),
            "Click to view larger"
        }.Where(value => value.Length > 0);
        var tooltip = string.Join(Environment.NewLine, lines);
        return tooltip.Length > 0 ? tooltip : null;
    }

    private void UpdateArtistIdentity(string? artistName)
    {
        artistName = artistName?.Trim() ?? string.Empty;
        ArtistIdentityNameText.Text = artistName.Length > 0 ? artistName : "Artist";
        var words = artistName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        ArtistInitialsText.Text = words.Length switch
        {
            0 => "?",
            1 => words[0][..1].ToUpperInvariant(),
            _ => string.Concat(words[0][..1], words[^1][..1]).ToUpperInvariant()
        };
    }

    private void SetBackdropArtwork(BitmapSource? artwork)
    {
        if (_hasAppliedBackdropTint && ReferenceEquals(artwork, _lastBackdropArtwork))
        {
            return;
        }

        _lastBackdropArtwork = artwork;
        _hasAppliedBackdropTint = true;
        BlurredCoverImage.Source = artwork;
        ApplyArtworkTint(artwork);
    }

    internal void SetGlassTransparency(int transparency, bool immediate = false)
    {
        _glassTransparency = AppearanceSettings.NormalizeGlassTransparency(transparency);
        ApplyGlassOverlayOpacities(_glassTransparency, immediate);
        ApplyTintColors(_currentTint, immediate);
    }

    private void ApplyGlassOverlayOpacities(int transparency, bool immediate)
    {
        BlurredCoverImage.Opacity = GlassTransparency.ScaleBackdropOpacity(0.16, transparency);
        ShellGlowOverlay.Opacity = GlassTransparency.ScaleGlowOpacity(0.42, transparency);
        ShellGlossOverlay.Opacity = GlassTransparency.ScaleGlossOpacity(0.32, transparency);
        AnimateBrushColor(
            InfoShellBaseBrush,
            Color.FromArgb(GlassTransparency.ScaleOverlayScrimAlpha(0x20, transparency), 0x23, 0x2B, 0x30),
            immediate);
        Resources["InfoContentWellBrush"] = CreateFrozenBrush(
            Color.FromArgb(GlassTransparency.ScaleContentWellAlpha(0x58, transparency), 0x10, 0x16, 0x19));
        Resources["InfoInactiveTabBrush"] = CreateFrozenBrush(
            Color.FromArgb(GlassTransparency.ScaleContentWellAlpha(0x26, transparency), 0x00, 0x00, 0x00));
    }

    private void ApplyArtworkTint(BitmapSource? cover)
    {
        _currentTint = ExtractDominantTint(cover) ?? DefaultTint;
        TintChanged?.Invoke(_currentTint);
        ApplyTintColors(_currentTint, immediate: false);
    }

    private void ApplyTintColors(Color tint, bool immediate)
    {
        var transparency = _glassTransparency;
        AnimateColor(ShellTopStop, WithAlpha(Blend(tint, Colors.White, 0.18), GlassTransparency.ScaleBackingAlpha(0xA8, transparency)), immediate);
        AnimateColor(ShellUpperStop, WithAlpha(Blend(tint, Colors.Black, 0.10), GlassTransparency.ScaleBackingAlpha(0x98, transparency)), immediate);
        AnimateColor(ShellLowerStop, WithAlpha(Blend(tint, Colors.Black, 0.48), GlassTransparency.ScaleBackingAlpha(0xA8, transparency)), immediate);
        AnimateColor(ShellBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.68), GlassTransparency.ScaleBackingAlpha(0xB5, transparency)), immediate);
        AnimateColor(ShellGlowStop, WithAlpha(Blend(tint, Colors.White, 0.58), GlassTransparency.ScaleGlowAlpha(0x70, transparency)), immediate);
        AnimateColor(ArtistIdentityGlowStop, WithAlpha(Blend(tint, Colors.White, 0.38), 0xD5), immediate);
        AnimateColor(ArtistIdentityBaseStop, WithAlpha(Blend(tint, Colors.Black, 0.42), 0xF0), immediate);
        var shellBorder = WithAlpha(Blend(tint, Colors.White, 0.60), GlassTransparency.ScaleBorderAlpha(0x9B, transparency));
        AnimateBrushColor(InfoShell.BorderBrush, shellBorder, immediate);
        AnimateBrushColor(InfoShellTopBorder.Background, shellBorder, immediate);
        AnimateBrushColor(InfoShellTopRightBorder.Background, shellBorder, immediate);
    }

    private void AnimateColor(GradientStop stop, Color color, bool immediate = false)
    {
        if (immediate || !_isLoaded)
        {
            stop.BeginAnimation(GradientStop.ColorProperty, null);
            stop.Color = color;
            return;
        }

        stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation
        {
            To = color,
            Duration = TimeSpan.FromMilliseconds(460),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    private void AnimateBrushColor(Brush brush, Color color, bool immediate = false)
    {
        if (brush is not SolidColorBrush solidBrush)
        {
            return;
        }

        if (immediate || !_isLoaded)
        {
            solidBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            solidBrush.Color = color;
            return;
        }

        solidBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
        {
            To = color,
            Duration = TimeSpan.FromMilliseconds(460),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    private void InfoTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, InfoTabs))
        {
            return;
        }

        UpdateHeaderForSelectedPage();
        UpdateHeroForSelectedPage();
        if (_isActive)
        {
            _ = EnsureSelectedPageLoadedAsync();
        }
    }

    private void ArtistSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingArtistSelector)
        {
            return;
        }

        _artistLookupCts?.Cancel();
        _artistEnrichmentCts?.Cancel();
        _artistEnrichmentGeneration++;
        _artistEnrichmentInFlightId = string.Empty;
        _renderedArtistId = string.Empty;
        ResetGlobeArtistState();
        ResetArtistCatalogSlots();
        ArtistDetailsPanel.Children.Clear();
        ArtistScrollViewer.ScrollToTop();
        UpdateHeaderForSelectedPage();
        UpdateHeroForSelectedPage();
        _ = LoadSelectedArtistAsync();
    }

    private void RetryLinkHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void TrackRetryButton_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadTrackAsync(force: true);
    }

    private void ArtistRetryButton_Click(object sender, RoutedEventArgs e)
    {
        _ = _trackInfo is null
            ? LoadTrackAsync(force: true)
            : LoadSelectedArtistAsync(force: true);
    }

    private void AlbumRetryButton_Click(object sender, RoutedEventArgs e)
    {
        _ = _trackInfo is null
            ? LoadTrackAsync(force: true)
            : LoadAlbumAsync(force: true);
    }

    private void ResetHeroTransform()
    {
        HeroArtworkScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        HeroArtworkScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        HeroArtworkTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        HeroArtworkTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        HeroArtworkScale.ScaleX = 1;
        HeroArtworkScale.ScaleY = 1;
        HeroArtworkTranslate.X = 0;
        HeroArtworkTranslate.Y = 0;
    }

    private void SelectPage(MusicInfoPage page)
    {
        InfoTabs.SelectedIndex = page switch
        {
            MusicInfoPage.Artist => 1,
            MusicInfoPage.Album => 2,
            _ => 0
        };
    }

    private void RoundedSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyRoundedClip(sender, e, 9);
    }

    private void ArtworkSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyRoundedClip(sender, e, 8);
    }

    private static void ApplyRoundedClip(object sender, SizeChangedEventArgs e, double radius)
    {
        if (sender is not FrameworkElement element || e.NewSize.Width <= 0 || e.NewSize.Height <= 0)
        {
            return;
        }

        var geometry = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), radius, radius);
        geometry.Freeze();
        element.Clip = geometry;
    }

    internal void ClearMemoryCaches(IReadOnlySet<AssetCacheCategory> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);

        if (categories.Contains(AssetCacheCategory.ArtistPhotos))
        {
            _artistPhotoCache.Clear();
            _artistPhotoCacheOrder.Clear();
            _artistGalleryCache.Clear();
            _artistGalleryCacheOrder.Clear();
            _artistPhotoRetryNotBefore.Clear();
            _artistPhotoCachedPixels = 0;
            _artistGalleryCachedPixels = 0;
        }

        if (categories.Contains(AssetCacheCategory.MusicInfo))
        {
            _artistCache.Clear();
            _artistLookupErrors.Clear();
            _artistSummaryCache.Clear();
            _artistSummaryCacheOrder.Clear();
            _artistCatalogCache.Clear();
            _artistCatalogCacheOrder.Clear();
        }

        if (categories.Contains(AssetCacheCategory.AlbumCovers))
        {
            _albumThumbCache.Clear();
            _albumThumbCacheOrder.Clear();
        }

        if (categories.Contains(AssetCacheCategory.ProfileAvatars))
        {
            _globeFanAvatarCache.Clear();
            _globeFanAvatarCacheOrder.Clear();
        }
    }

    public void Dispose()
    {
        _isActive = false;
        _animationGeneration++;
        _albumTrackBatchGeneration++;
        _hasAppliedBackdropTint = false;
        _lastBackdropArtwork = null;
        HideArtistPictureLoading(immediately: true);
        CancelLookups();
        DisposeGlobeLookups();
        DisposeArtistCatalogResources();
        _trackLookupCts?.Dispose();
        _artistLookupCts?.Dispose();
        _albumLookupCts?.Dispose();
        _trackEnrichmentCts?.Dispose();
        _artistEnrichmentCts?.Dispose();
        _albumEnrichmentCts?.Dispose();
        _trackLookupCts = null;
        _artistLookupCts = null;
        _albumLookupCts = null;
        _trackEnrichmentCts = null;
        _artistEnrichmentCts = null;
        _albumEnrichmentCts = null;
        _artistCache.Clear();
        _artistPhotoCache.Clear();
        _artistPhotoCacheOrder.Clear();
        _artistGalleryCache.Clear();
        _artistGalleryCacheOrder.Clear();
        _artistSummaryCache.Clear();
        _artistSummaryCacheOrder.Clear();
        _artistLastFmCache.Clear();
        _artistLastFmCacheOrder.Clear();
        _artistPhotoRetryNotBefore.Clear();
        _artistPhotoCachedPixels = 0;
        _artistGalleryCachedPixels = 0;
    }

    private void CancelLookups()
    {
        _trackLookupCts?.Cancel();
        _artistLookupCts?.Cancel();
        _albumLookupCts?.Cancel();
        _trackEnrichmentCts?.Cancel();
        _artistEnrichmentCts?.Cancel();
        _albumEnrichmentCts?.Cancel();
        CancelGlobeLookups();
        CancelArtistCatalogLookups();
        _trackLookupGeneration++;
        _artistLookupGeneration++;
        _albumLookupGeneration++;
        _trackEnrichmentGeneration++;
        _artistEnrichmentGeneration++;
        _albumEnrichmentGeneration++;
    }

    private static string CreateSnapshotKey(MediaSnapshot snapshot)
    {
        return snapshot.HasSession
            ? $"{snapshot.Title.Trim().ToLowerInvariant()}|{snapshot.Artist.Trim().ToLowerInvariant()}|{snapshot.Album.Trim().ToLowerInvariant()}"
            : string.Empty;
    }

    private static string FormatTrackNumber(string number, string total)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            return string.Empty;
        }

        return string.IsNullOrWhiteSpace(total) ? number.Trim() : $"{number.Trim()} of {total.Trim()}";
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return string.Empty;
        }

        return duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}"
            : $"{(int)duration.TotalMinutes}:{duration.Seconds:00}";
    }

    private static string JoinValues(IEnumerable<string> values)
    {
        return string.Join(", ", values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()));
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;
    }

    private static CachedMusicInfoLookupFailure CacheLookupFailure(MusicInfoLookupFailure failure)
    {
        return new CachedMusicInfoLookupFailure(
            failure,
            failure.IsTransient
                ? DateTimeOffset.UtcNow + LookupRetryCooldown
                : DateTimeOffset.MaxValue);
    }

    internal static bool IsLookupRetryDue(
        CachedMusicInfoLookupFailure failure,
        DateTimeOffset? now = null)
    {
        return failure.Failure.IsTransient
            && (now ?? DateTimeOffset.UtcNow) >= failure.RetryNotBefore;
    }

    internal static MusicInfoLookupFailure ClassifyLookupFailure(
        Exception exception,
        bool isEntityLookup = true)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var statusIcon = LoadingFailureClassifier.ClassifyException(exception);
        HttpRequestException? requestFailure = null;
        var cause = exception;
        while (true)
        {
            requestFailure ??= cause as HttpRequestException;
            if (cause.InnerException is null)
            {
                break;
            }

            cause = cause.InnerException;
        }

        if (exception is OperationCanceledException or TimeoutException
            || cause is OperationCanceledException or TimeoutException)
        {
            return new MusicInfoLookupFailure(
                "These details took too long to load. Try again.",
                CanRetry: true,
                IsTransient: true,
                StatusIcon: statusIcon);
        }

        if (exception is IOException || cause is IOException)
        {
            return new MusicInfoLookupFailure(
                "These details aren't available right now. Try again.",
                CanRetry: true,
                IsTransient: true,
                StatusIcon: statusIcon);
        }

        if (requestFailure?.StatusCode == HttpStatusCode.NotFound)
        {
            if (!isEntityLookup)
            {
                return new MusicInfoLookupFailure(
                    "These details aren't available right now. Try again.",
                    CanRetry: true,
                    IsTransient: true,
                    StatusIcon: statusIcon);
            }

            return new MusicInfoLookupFailure(
                "These details are no longer available.",
                CanRetry: false,
                IsTransient: false,
                StatusIcon: statusIcon);
        }

        if (requestFailure?.StatusCode is { } statusCode
            && MusicBrainzService.IsTransientMusicBrainzStatus(statusCode))
        {
            return new MusicInfoLookupFailure(
                "These details aren't available right now. Try again.",
                CanRetry: true,
                IsTransient: true,
                StatusIcon: statusIcon);
        }

        if (requestFailure?.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new MusicInfoLookupFailure(
                "These details aren't available right now. Try again.",
                CanRetry: true,
                IsTransient: true,
                StatusIcon: statusIcon);
        }

        if (requestFailure is { StatusCode: null })
        {
            return new MusicInfoLookupFailure(
                "These details aren't available right now. Try again.",
                CanRetry: true,
                IsTransient: true,
                StatusIcon: statusIcon);
        }

        if (requestFailure?.StatusCode is >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError)
        {
            return new MusicInfoLookupFailure(
                "These details couldn't be loaded.",
                CanRetry: false,
                IsTransient: false,
                StatusIcon: statusIcon);
        }

        if (exception is InvalidDataException || cause is InvalidDataException)
        {
            return new MusicInfoLookupFailure(
                "These details couldn't be read. Try again.",
                CanRetry: true,
                IsTransient: true,
                StatusIcon: statusIcon);
        }

        return new MusicInfoLookupFailure(
            "These details couldn't be loaded. Try again.",
            CanRetry: true,
            IsTransient: false,
            StatusIcon: statusIcon);
    }
}
