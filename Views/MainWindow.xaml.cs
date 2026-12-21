using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Shell;
using System.Windows.Threading;
using Mystral.Configuration;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Services;
using static Mystral.Services.ArtworkTint;

namespace Mystral.Views;

public partial class MainWindow : Window
{
    private enum SliderInteractionKind
    {
        Seek,
        Volume
    }

    private sealed class SliderPointerInteraction
    {
        public SliderPointerInteraction(SliderInteractionKind kind)
        {
            Kind = kind;
        }

        public SliderInteractionKind Kind { get; }
        public Slider? ActiveSlider { get; set; }
        public bool IsPointerDown { get; set; }
        public bool IsThumbDrag { get; set; }
        public bool OwnsMouseCapture { get; set; }
    }

    internal sealed record LyricVisual(
        Grid Row,
        Image FillLayer,
        Image TopEdgeLayer,
        Image BottomEdgeLayer,
        KaraokeRow? Karaoke = null);

    private readonly AssetCacheService _assetCacheService;
    private readonly MediaSessionService _mediaService;
    private readonly LyricsService _lyricsService;
    private readonly AnimatedArtworkService _animatedArtworkService;
    private readonly VolumeService _volumeService;
    private readonly LastFmService _lastFmService;
    private readonly MusicBrainzService _musicBrainzService;
    private readonly ItunesCoverArtService _itunesCoverArtService;
    private readonly ArtistArtworkService _artistArtworkService;
    private readonly WikimediaSummaryService _wikimediaSummaryService;
    private readonly GlobeConnectionService _globeConnectionService;
    private readonly ListenBrainzConnectionService _listenBrainzService;
    private readonly ClassicalComposerResolver _classicalComposerResolver;
    private readonly DiscordRichPresenceService _discordRichPresenceService;
    private readonly GlobeListenQueueService _globeListenQueue = new();
    private readonly AppSettingsService _settingsService;
    private readonly DispatcherTimer _mediaPollTimer;
    private readonly DispatcherTimer _loadingIconTimer;
    private readonly DispatcherTimer _seekToolTipHideTimer;
    private readonly DispatcherTimer _volumeToolTipHideTimer;
    private readonly PlaybackTimelineStabilizer _timelineStabilizer = new();
    private readonly PlaybackAccentEffect _playbackAccent = new();
    private readonly SliderPointerInteraction _seekSliderInteraction = new(SliderInteractionKind.Seek);
    private readonly SliderPointerInteraction _volumeSliderInteraction = new(SliderInteractionKind.Volume);
    private readonly Dictionary<Slider, SliderPointerInteraction> _sliderPointerInteractions = [];
    private readonly CancellationTokenSource _burnDiscArtworkCts = new();
    private readonly List<TextBlock> _lyricBlocks = [];
    private readonly List<LyricVisual> _lyricVisuals = [];
    private readonly List<LyricWaitIndicator> _lyricWaitIndicators = [];
    private readonly List<TextBlock> _musicInfoLyricBlocks = [];
    private readonly List<LyricVisual> _musicInfoLyricVisuals = [];
    private readonly List<LyricWaitIndicator> _musicInfoLyricWaitIndicators = [];
    private readonly List<BitmapImage> _loadingIconFrames = [];
    private CancellationTokenSource? _lyricsRefreshCts;
    private CancellationTokenSource? _lastFmCts;
    private CancellationTokenSource? _lastFmScrobbleCts;
    private CancellationTokenSource? _animatedArtworkCts;
    private MediaPlayer? _animatedArtPlayer;
    private DrawingImage? _animatedArtSource;
    private MediaPlayer? _heldAnimatedArtPlayer;
    private DrawingImage? _heldAnimatedArtSource;
    private DispatcherTimer? _animatedArtRevealTimer;
    private DispatcherTimer? _frozenArtHoldTimer;
    private EventHandler? _animatedArtPresentationRenderingHandler;
    private EventHandler? _heldArtStaticReleaseRenderingHandler;
    private MediaPlayer? _pendingAnimatedArtPresentationPlayer;
    private int _pendingAnimatedArtPresentationGeneration;
    private string _animatedArtworkKey = string.Empty;
    private string? _animatedArtworkFile;
    private string _lastAppliedCoverArtFingerprint = string.Empty;
    private string _heldCoverArtFingerprint = string.Empty;
    private int _animatedArtworkGeneration;
    private int _heldArtFadeEpoch;
    private int _heldArtTimerGeneration;
    private int _heldArtStaticReleaseGeneration;
    private bool _isAnimatedArtPresented;
    private string _lyricsTrackKey = string.Empty;
    private string _lastFmTrackKey = string.Empty;
    private string _lastFmLookupCompletedKey = string.Empty;
    private string _scrobblingStatusText = Loc.Get("ScrobblingDisabled");
    private string _trayNowPlayingTrackName = string.Empty;
    private ScrobblePlaybackState? _scrobbleState;
    private bool _isExpanded;
    private bool _isCollapsingExpanded;
    private bool _isResizingPlayer;
    private bool _isLeavingFullscreen;
    private Rect _fullscreenReturnArtScreen;
    private Rect _expandedReturnArt;
    private bool _isLyricsMode;
    private bool _restoreExpandedAfterLyrics;
    private Point? _lyricsReturnCardOrigin;
    private bool _isFullscreen;
    private bool _isFullscreenLyrics;
    private LyricsResult? _renderedFullscreenLyrics;
    private double _preFullscreenLeft;
    private double _preFullscreenTop;
    private double _preFullscreenWidth;
    private double _preFullscreenHeight;
    private bool _preFullscreenExpanded;
    private bool _preFullscreenLyrics;
    private int _activeFullscreenLyricIndex = -1;
    private int _activeFullscreenLyricWaitIndicatorIndex = -1;
    private double _fullscreenLyricsScrollTarget;
    private readonly List<TextBlock> _fullscreenLyricBlocks = [];
    private readonly List<LyricVisual> _fullscreenLyricVisuals = [];
    private readonly List<LyricWaitIndicator> _fullscreenLyricWaitIndicators = [];
    private bool _isMinimizing;
    private bool _isClosing;
    private bool _allowClose;
    private HwndSource? _windowHwndSource;
    private bool _progressSliderUpdating;
    private bool _isBurnDiscPointerDown;
    private bool _isBurnDiscDragging;
    private bool _isBurnDiscInserting;
    private bool _isOpeningBurningWindow;
    private BurningWindow? _burningWindow;
    private ArtistPhotoPreviewWindow? _artistPhotoPreviewWindow;
    private bool _isBurnPresentationDetached;
    private bool _isBurnPresentationReading;
    private bool _isBurningWindowHiddenByDiscRemoval;
    private bool _isWaitingForBurningWindowClose;
    private bool _isWaitingForArtistPhotoPreviewWindowClose;
    private bool _isWaitingForSettingsWindowClose;
    private BitmapSource? _defaultCompactBurnDiscArtwork;
    private BitmapSource? _burnPresentationDiscSource;
    private CancellationTokenSource? _burnPresentationArtworkCts;
    private CancellationTokenSource? _burnDiscReadingCts;
    private int _burnPresentationArtworkGeneration;
    private int _burnDiscReadingGeneration;
    private bool _isBurnDiscOverflowActive;
    private bool _suppressBurnDiscHoverUntilLeave;
    private double _burnDiscDragStartY;
    private double _burnDiscDragStartAngle;
    private double _burnDiscPullDistance;
    private double _burnDiscLastPointerY;
    private double _burnDiscReleaseVelocityY;
    private long _burnDiscDragStartedAt;
    private long _burnDiscLastSampleAt;
    private int _burnDiscAnimationGeneration;
    private bool _isUserBrowsingLyrics;
    private bool _isUserBrowsingFullscreenLyrics;
    private bool _isLyricsScrollAnimating;
    private readonly DispatcherTimer _fullscreenLyricsInactivityTimer;
    private readonly DispatcherTimer _pausedLyricsScrollTimer;
    private readonly DispatcherTimer _compactHoverLeaveTimer;
    private FrameworkElement? _lyricsFooterPanel;
    private FrameworkElement? _fullscreenLyricsFooterPanel;
    private Border? _fullscreenLyricsTopSpacer;
    private Border? _fullscreenLyricsBottomSpacer;
    private SettingsWindow? _settingsWindow;
    private System.Windows.Forms.NotifyIcon? _notifyIcon;
    private ContextMenu? _trayContextMenu;
    private int _activeLyricIndex = -1;
    private int _activeLyricWaitIndicatorIndex = -1;
    private double _lyricsScrollTarget;
    private TimeSpan _lastLyricsPosition = TimeSpan.Zero;
    private int _seekRequestGeneration;
    private int _loadingIconFrameIndex;
    private int _musicInfoTransitionGeneration;
    private bool _isMusicInfoMode;
    private bool _isMusicInfoTransitioning;
    private bool _isMusicInfoLyricsVisible;
    private bool _isMusicInfoLyricsTransitioning;
    private bool _isMusicInfoLyricsScrollAnimating;
    private bool _isUserBrowsingMusicInfoLyrics;
    private bool _isMusicInfoLyricsContentDirty = true;
    private bool _wasMusicInfoLyricsWindowDragged;
    private int _musicInfoLyricsTransitionGeneration;
    private int _activeMusicInfoLyricIndex = -1;
    private int _activeMusicInfoLyricWaitIndicatorIndex = -1;
    private double _musicInfoLyricsScrollTarget;
    private double _musicInfoLyricsWindowLeftBeforeOpen = double.NaN;
    private double _musicInfoLyricsWindowLeftWhenOpen = double.NaN;
    private double _musicInfoLyricsRestingTranslateX;
    private FrameworkElement? _musicInfoLyricsFooterPanel;
    private EventHandler? _musicInfoExitRenderingHandler;
    private DispatcherTimer? _musicInfoExitRenderingFallbackTimer;
    private MusicInfoPage? _pendingMusicInfoPageAfterFullscreen;
    private Rect _musicInfoCompactBounds = Rect.Empty;
    private Rect _musicInfoCompactArtworkBounds = Rect.Empty;
    private Rect _musicInfoWorkArea = Rect.Empty;
    private double _musicInfoScale = 1;
    private Brush? _musicInfoTitleBarChromeBackground;
    private Brush? _musicInfoTitleBarChromeBorderBrush;
    private Thickness _musicInfoTitleBarChromeBorderThickness;
    private Thickness _musicInfoProgressRowMargin;
    private HorizontalAlignment _musicInfoProgressRowHorizontalAlignment;
    private VerticalAlignment _musicInfoProgressRowVerticalAlignment;
    private int _musicInfoProgressRowGridRow;
    private Visibility _musicInfoPlayerCardVisibility;
    private Visibility _musicInfoMediaPanelVisibility;
    private bool _musicInfoControlsOnlyPresentation;
    private bool _restoreExpandedAfterMusicInfo;
    private bool _restoreLyricsAfterMusicInfo;
    private bool _restoreExpandedBehindLyricsAfterMusicInfo;
    private bool _restoreFullscreenAfterMusicInfo;
    private bool _restoreFullscreenLyricsAfterMusicInfo;
    private int _compactChromeFadeGeneration;
    private int _compactPillAnimationGeneration;
    private bool _isCompactPillVisible;
    private bool _isCompactContextMenuOpen;
    private bool _isSideRailActive;
    private bool _preFullscreenSideRail;
    private const double CompactWidth = 352;
    private const double CompactHeight = 172;
    private const double CompactSideRailWidth = 34;
    private const double CompactSideWidth = CompactWidth + (CompactSideRailWidth * 2);
    private const double CompactTitleRowHeight = 25;
    private const double CompactMediaRowHeight = 90;
    private const double CompactSideHeight = CompactHeight - CompactTitleRowHeight;
    private const double CompactPillHiddenOffsetY = -54;
    private const int CompactHoverLeaveDelayMilliseconds = 160;
    private const double BurnDiscOverflowExtraHeight = 80;
    private const double ExpandedSize = 352;
    private const double LyricsHeight = 620;
    private const double MusicInfoWidth = 720;
    private const double MusicInfoHeight = 520;
    private const double MusicInfoSurfaceWidth = 980;
    private const double MusicInfoLyricsJoinPlaneX = MusicInfoWidth - 12;
    private const double MusicInfoLyricsUnderlap = 8;
    private const double MusicInfoLyricsPanelLeft =
        MusicInfoLyricsJoinPlaneX - MusicInfoLyricsUnderlap;
    private const double MusicInfoLyricsPanelTop = 142;
    private const double MusicInfoLyricsPanelWidth = 260;
    private const double MusicInfoLyricsPanelHeight = 342;
    private const double MusicInfoLyricsShadowPadding = 17;
    private const double MusicInfoLyricsStackTopPadding = 10;
    private const double MusicInfoLyricsEndTailSpacerHeight = 180;
    private const double MusicInfoLyricsTuckedTranslateX =
        MusicInfoLyricsJoinPlaneX
        - MusicInfoLyricsPanelLeft
        - MusicInfoLyricsPanelWidth;
    private const int MusicInfoLyricsEntranceDurationMilliseconds = 310;
    private const int MusicInfoLyricsExitDurationMilliseconds = 265;
    private const double MusicInfoPlayerOffsetX = MusicInfoWidth - CompactWidth - 12;
    private const double MusicInfoPlayerOffsetY = 10;
    private const double MusicInfoControlsOffsetY = 91;
    private const double MusicInfoControlsHeight = 91;
    private const double MusicInfoTitleBarGapHeight = 7;
    private const double BurnDiscRetractedOffsetY = 1.30;
    private const double BurnDiscEjectedOffsetY = 1.03;
    private const double BurnDiscMaxPulledOffsetY = 0.28;
    private const double BurnDiscEjectedAngle = 72;
    private const double BurnDiscPullSpinPerDip = 3.6;
    private const double BurnDiscMaxPullDistance = 100;
    private const double BurnDiscPresentationDetachDistance = BurnDiscMaxPullDistance * 0.65;
    private static readonly TimeSpan BurnDiscReadingDelay = TimeSpan.FromSeconds(2);
    private const double BurnDiscCollapsedSurfaceHeight = 10;
    private const double BurnDiscEjectedSurfaceHeight = 43;
    private const double BurnDiscMaxSurfaceHeight = 142;
    private const double BurnDiscPullOffsetPerDip =
        (BurnDiscEjectedOffsetY - BurnDiscMaxPulledOffsetY) / BurnDiscMaxPullDistance;
    private const double LyricsStackVerticalPadding = 132;
    private const double LyricsActiveRowTopInset = 12;
    private const double LyricsEndTailSpacerHeight = 180;
    private static readonly TimeSpan LyricWaitMinimumGap = TimeSpan.FromMilliseconds(4200);
    private static readonly TimeSpan LyricWaitAfterLineDelay = TimeSpan.FromMilliseconds(1300);
    private static readonly TimeSpan LyricWaitMinimumDuration = TimeSpan.FromMilliseconds(1600);
    private static readonly string WindowPlacementPath = Path.Combine(
        AppMetadata.LocalApplicationDataDirectory,
        "window-placement.json");
    private static readonly string LastRunVersionPath = Path.Combine(
        AppMetadata.LocalApplicationDataDirectory,
        "last-version.txt");
    private static readonly Color DefaultTint = Color.FromRgb(74, 82, 88);
    private static readonly ImageSource ActiveLyricHighlightSource =
        IconImageSource.LoadSiteImage("Resources/Images/cd_thing.png");
    private static readonly TimeSpan LyricActivationLead = TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan WordTimedLyricActivationLead = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan LyricRegressionTolerance = TimeSpan.FromMilliseconds(250);
    private const double RegularLyricsDuetInset = 28;
    private const double MusicInfoLyricsDuetInset = 18;
    private const double FullscreenLyricsDuetInset = 84;
    private bool _hasAppliedArtworkTint;
    private BitmapSource? _lastArtworkTintSource;
    private bool _isExitingFromTray;
    private bool _hasStartedBackgroundServices;
    private bool _hasShownWindow;
    private string _lastNotificationTrackTitle = string.Empty;
    private string _lastNotificationTrackArtist = string.Empty;
    private bool _globeRevocationWarningPending;
    private bool _globeServerWarningPending;
    private bool _listenBrainzRevocationWarningPending;
    private bool _listenBrainzServerWarningPending;
    private bool _discordUnavailableWarningPending;
    private readonly Dictionary<string, ListenBrainzConnectionStatus> _lastListenBrainzStatuses = new(StringComparer.Ordinal);

    private MediaSnapshot Snapshot { get; set; } = MediaSnapshot.Empty;
    private MediaSnapshot _latestRawSnapshot = MediaSnapshot.Empty;
    private LyricsResult Lyrics { get; set; } = LyricsResult.Empty;
    private LastFmTrackInfo? CurrentLastFmInfo { get; set; }

    public MainWindow(AppSettingsService settings)
    {
        InitializeComponent();
        PlaybackPills = [CompactPill, ExpandedPill, FullscreenPill];
        VolumeSliders = PlaybackPills.Select(pill => pill.VolumeSlider).ToArray();
        foreach (var pill in PlaybackPills)
        {
            pill.ControlSurface.Effect = _playbackAccent;
        }
        foreach (var slider in ProgressSliders)
        {
            slider.Effect = _playbackAccent;
        }

        _settingsService = settings;
        _assetCacheService = new AssetCacheService(_settingsService);
        _assetCacheService.PrepareForClearAsync = PrepareForAssetCacheClearAsync;
        _assetCacheService.CacheCleared += AssetCacheService_CacheCleared;
        _mediaService = new MediaSessionService(_assetCacheService);
        _lyricsService = new LyricsService(_assetCacheService)
        {
            Provider = _settingsService.Settings.Behavior.PlayerLyricsProvider
        };
        _animatedArtworkService = new AnimatedArtworkService(_assetCacheService);
        _volumeService = new VolumeService();
        _lastFmService = new LastFmService(_settingsService);
        _musicBrainzService = new MusicBrainzService(_assetCacheService);
        _itunesCoverArtService = new ItunesCoverArtService(_assetCacheService);
        _downloadMetadata = new DownloadMetadataService(_musicBrainzService, _lyricsService, _itunesCoverArtService);
        _artistArtworkService = new ArtistArtworkService(_assetCacheService);
        _wikimediaSummaryService = new WikimediaSummaryService(_assetCacheService);
        _globeConnectionService = new GlobeConnectionService(_settingsService, assetCache: _assetCacheService);
        _listenBrainzService = new ListenBrainzConnectionService(_settingsService);
        _classicalComposerResolver = new ClassicalComposerResolver(_musicBrainzService);
        _discordRichPresenceService = new DiscordRichPresenceService(
            _settingsService.Settings.DiscordRichPresence,
            onlineCoverArtUrlProvider: ResolveOnlineCoverArtUrlAsync,
            classicalComposerResolver: (snapshot, cancellationToken) =>
                _classicalComposerResolver.ResolveComposerAsync(snapshot, cancellationToken),
            deferStart: true);
        MusicInfoPanel.Initialize(
            _musicBrainzService,
            _artistArtworkService,
            _wikimediaSummaryService,
            _lastFmService,
            _globeConnectionService,
            _itunesCoverArtService);
        _mediaService.OnlineCoverArtProvider = ResolveOnlineCoverArtAsync;
        _mediaService.PreferOnlineCoverArt = _settingsService.Settings.Behavior.PreferOnlineCoverArt;
        _mediaService.SetSourceFilter(_settingsService.Settings.MediaSource);
        MusicInfoPanel.TintChanged += MusicInfoPanel_TintChanged;
        MusicInfoPanel.ArtistPhotoPreviewRequested += MusicInfoPanel_ArtistPhotoPreviewRequested;
        _mediaService.SnapshotChanged += OnSnapshotChanged;
        _volumeService.Changed += VolumeService_Changed;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _globeConnectionService.LinkRevoked += GlobeConnectionService_LinkRevoked;
        _globeConnectionService.BackOnline += ServiceBackOnline;
        _listenBrainzService.BackOnline += NotifyBackOnline;
        _discordRichPresenceService.BackOnline += ServiceBackOnline;
        _lastFmService.BackOnline += ServiceBackOnline;
        _globeConnectionService.ServerUnavailable += GlobeConnectionService_ServerUnavailable;
        _listenBrainzService.StateChanged += ListenBrainzService_StateChanged;
        _listenBrainzService.TokenRevoked += ListenBrainzService_TokenRevoked;
        _listenBrainzService.ServerUnavailable += ListenBrainzService_ServerUnavailable;
        _discordRichPresenceService.PresenceUnavailable += DiscordRichPresenceService_PresenceUnavailable;
        foreach (var lbConnection in _listenBrainzService.Connections)
        {
            _lastListenBrainzStatuses[lbConnection.ConnectionId] = lbConnection.Status;
        }
        InitializeLyricOffsetOverlays();

        _mediaPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _mediaPollTimer.Tick += async (_, _) =>
        {
            // Picks up audio sessions the media app opened (or closed) since the last tick.
            if (_volumeService.Refresh())
            {
                SyncVolumeControls();
            }

            await _mediaService.RefreshAsync();
        };

        _fullscreenLyricsInactivityTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.0) };
        _fullscreenLyricsInactivityTimer.Tick += (_, _) =>
        {
            _fullscreenLyricsInactivityTimer.Stop();
            if (_isFullscreen
                && _isFullscreenLyrics
                && !_isLyricPlaybackPaused
                && Lyrics.Status == LyricsStatus.Synced)
            {
                _isUserBrowsingFullscreenLyrics = false;
                ApplyLyricBlockVisualState(_activeFullscreenLyricIndex, isFullscreen: true);
                CenterActiveLyric(_activeFullscreenLyricIndex, isFullscreen: true);
            }
        };

        _pausedLyricsScrollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(LyricPlaybackDimming.ScrollLitDurationMilliseconds)
        };
        _pausedLyricsScrollTimer.Tick += (_, _) =>
        {
            _pausedLyricsScrollTimer.Stop();
            if (_pausedScrollLitSurface is not { } surface)
            {
                return;
            }

            _pausedScrollLitSurface = null;
            if (_isLyricPlaybackPaused)
            {
                ApplyPausedScrollPresentation(surface);
            }
        };

        _compactHoverLeaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(CompactHoverLeaveDelayMilliseconds)
        };
        _compactHoverLeaveTimer.Tick += (_, _) =>
        {
            _compactHoverLeaveTimer.Stop();
            if (UsesFloatingControls && !ShouldKeepCompactHoverControlsOpen())
            {
                SetCompactHoverControlsVisible(false, animate: true);
            }
        };

        _loadingIconTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
        _loadingIconTimer.Tick += (_, _) => AdvanceLoadingIconFrame();
        _seekToolTipHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _seekToolTipHideTimer.Tick += (_, _) => HideSliderToolTip(_seekSliderInteraction);
        _volumeToolTipHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _volumeToolTipHideTimer.Tick += (_, _) => HideSliderToolTip(_volumeSliderInteraction);
        LoadLoadingIconFrames();
        _ = LoadCompactBurnDiscArtworkAsync();

        RootCard.Opacity = 0;
        WindowScale.ScaleX = 0.96;
        WindowScale.ScaleY = 0.96;
        foreach (var pill in PlaybackPills)
        {
            pill.PreviousButton.Click += PreviousButton_Click;
            pill.NextButton.Click += NextButton_Click;
            pill.PlayPauseButton.Click += PlayPauseButton_Click;
            pill.StopButton.Click += async (_, _) => await _mediaService.StopAsync();
            pill.VolumeButton.Click += VolumeButton_Click;
            pill.VolumeSlider.ValueChanged += VolumeSlider_ValueChanged;
            pill.InfoButton.Click += InfoButton_Click;
            pill.DownloadButton.Click += DownloadButton_Click;
            pill.LyricsButton.Click += LyricsButton_Click;
        }
        InitializeInteractiveToolTips();
        ApplyPlayerAppearance();
        HandleLyricOffsetSettingsChanged();
        InitializeTrayIcon();
        UpdateTaskbarPlaybackButtons(MediaSnapshot.Empty);
    }

    internal void StartInTray()
    {
        ShowInTaskbar = false;
        EnsureBackgroundServicesStarted();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _hasShownWindow = true;
        RestoreWindowPlacement();
        Topmost = _settingsService.Settings.Behavior.AlwaysOnTop;
        SetTopmostUi();
        if (UsesFloatingControls)
        {
            SetCompactHoverControlsVisible(ShouldKeepCompactHoverControlsOpen(), animate: false);
        }
        PlayOpenAnimation();
        CompositionTarget.Rendering += TimelineCompositionTarget_Rendering;
        ShowUpdatedSuccessfullyIfNeeded();

        EnsureBackgroundServicesStarted();
    }

    private void EnsureBackgroundServicesStarted()
    {
        if (_hasStartedBackgroundServices)
        {
            return;
        }

        _hasStartedBackgroundServices = true;
        ConfigureUpdates();
        SetStartup(
            _settingsService.Settings.Behavior.StartWithWindows,
            _settingsService.Settings.Behavior.StartWithWindowsInTray);
        _assetCacheService.StartBackgroundMaintenance();
        _mediaPollTimer.Start();
        _ = StartGlobeConnectionAsync();
        _ = StartListenBrainzConnectionAsync();
        _discordRichPresenceService.Start();
        _ = StartMediaServiceAsync();
    }

    private async Task StartMediaServiceAsync()
    {
        try
        {
            await _mediaService.StartAsync();
        }
        catch (Exception ex)
        {
            TitleText.Text = Loc.Get("MediaControlsUnavailable");
            DescriptionText.Text = ex.Message;
            foreach (var pill in PlaybackPills) pill.SetPlaybackState(MediaSnapshot.Empty);
            foreach (var slider in ProgressSliders) SetControlDisabledState(slider, false);
        }
    }

    private async Task StartGlobeConnectionAsync()
    {
        try
        {
            await _globeConnectionService.StartAsync();
        }
        catch (Exception ex)
        {
            if (IsLoaded && !_isClosing)
            {
                AppDialogWindow.ShowWarning(
                    this,
                    Loc.Get("CouldNotCheckGlobeLink"),
                    ex.Message);
            }
        }
    }

    private async Task StartListenBrainzConnectionAsync()
    {
        try
        {
            await _listenBrainzService.StartAsync();
        }
        catch (Exception ex)
        {
            if (IsLoaded && !_isClosing)
            {
                AppDialogWindow.ShowWarning(
                    this,
                    Loc.Get("CouldNotCheckScrobblingServer"),
                    ex.Message);
            }
        }
    }

    private void ShowUpdatedSuccessfullyIfNeeded()
    {
        try
        {
            Directory.CreateDirectory(AppMetadata.LocalApplicationDataDirectory);
            var previousVersion = File.Exists(LastRunVersionPath)
                ? File.ReadAllText(LastRunVersionPath).Trim()
                : string.Empty;

            if (!string.IsNullOrWhiteSpace(previousVersion)
                && AppUpdateService.IsNewerRelease(AppMetadata.Version, previousVersion))
            {
                var message = Loc.Get("MystralWasUpdatedToVersion", AppMetadata.Version);
                var compareUri = GitHubReleaseLinks.CreateCompareUri(
                    previousVersion,
                    AppMetadata.Version);
                if (compareUri is null)
                {
                    AppDialogWindow.ShowConfirmationWithIcon(this, Loc.Get("UpdateInstalled"), message, UpdateIcon);
                }
                else
                {
                    AppDialogWindow.ShowConfirmationWithLink(
                        this,
                        Loc.Get("UpdateInstalled"),
                        message,
                        Loc.Get("WhatsNew"),
                        compareUri, UpdateIcon);
                }
            }

            File.WriteAllText(LastRunVersionPath, AppMetadata.Version);
        }
        catch
        {
        }
    }

    private void InitializeInteractiveToolTips()
    {
        AlbumArtSurface.ToolTip = null;

        RegisterInteractiveSliders(
            ProgressSliders,
            _seekSliderInteraction,
            CreateSeekToolTip);
        RegisterInteractiveSliders(
            VolumeSliders,
            _volumeSliderInteraction,
            CreateVolumeToolTip);
    }

    private PlaybackPill[] PlaybackPills { get; }
    private Slider[] ProgressSliders => [ProgressSlider, ExpandedProgressSlider, FullscreenProgressSlider];
    private Slider[] VolumeSliders { get; }
    private TextBlock[] ElapsedTexts => [ElapsedText, ExpandedElapsedText, FullscreenElapsedText];
    private TextBlock[] DurationTexts => [DurationText, ExpandedDurationText, FullscreenDurationText];

    private void RegisterInteractiveSliders(
        IEnumerable<Slider> sliders,
        SliderPointerInteraction interaction,
        Func<Slider, ToolTip> createToolTip)
    {
        foreach (var slider in sliders)
        {
            _sliderPointerInteractions.Add(slider, interaction);
            slider.ToolTip = createToolTip(slider);
            ToolTipService.SetInitialShowDelay(slider, 0);
            ToolTipService.SetBetweenShowDelay(slider, 0);
            ToolTipService.SetShowDuration(slider, 60000);
            slider.ToolTipOpening += InteractiveSlider_ToolTipOpening;
            slider.SizeChanged += InteractiveSlider_SizeChanged;
            slider.ValueChanged += InteractiveSlider_ValueChanged;
            slider.AddHandler(
                UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(InteractiveSlider_PreviewMouseLeftButtonDown),
                handledEventsToo: true);
            slider.AddHandler(
                UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(InteractiveSlider_PreviewMouseLeftButtonUp),
                handledEventsToo: true);
            slider.AddHandler(
                UIElement.MouseMoveEvent,
                new MouseEventHandler(InteractiveSlider_MouseMove),
                handledEventsToo: true);
            slider.MouseLeave += InteractiveSlider_MouseLeave;
            slider.LostMouseCapture += InteractiveSlider_LostMouseCapture;
        }
    }

    private static void InteractiveSlider_ToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is Slider slider && slider.ToolTip is ToolTip toolTip)
        {
            toolTip.PlacementTarget = slider;
            UpdateSliderToolTipPlacement(slider, toolTip);
        }
    }

    private static void InteractiveSlider_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Slider slider
            && slider.ToolTip is ToolTip { IsOpen: true } toolTip)
        {
            UpdateSliderToolTipPlacement(slider, toolTip);
        }
    }

    private static void InteractiveSlider_ValueChanged(
        object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider slider
            && slider.ToolTip is ToolTip { IsOpen: true } toolTip)
        {
            UpdateSliderToolTipPlacement(slider, toolTip);
        }
    }

    private void InteractiveSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider
            || !_sliderPointerInteractions.TryGetValue(slider, out var interaction))
        {
            return;
        }

        if (IsControlDisabled(slider))
        {
            CancelSliderPointerInteraction(interaction);
            e.Handled = true;
            return;
        }

        BeginSliderPointerInteraction(interaction, slider, e);
    }

    private async void InteractiveSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider
            || !_sliderPointerInteractions.TryGetValue(slider, out var interaction))
        {
            return;
        }

        if (IsControlDisabled(slider))
        {
            CancelSliderPointerInteraction(interaction);
            e.Handled = true;
            return;
        }

        if (!interaction.IsPointerDown || !ReferenceEquals(interaction.ActiveSlider, slider))
        {
            return;
        }

        if (!interaction.IsThumbDrag)
        {
            SetSliderValueFromPointer(slider, e);
            e.Handled = true;
        }

        if (interaction.Kind == SliderInteractionKind.Seek)
        {
            await CompleteSeekAsync(slider);
        }
        else
        {
            CompleteVolumeInteraction(slider);
        }
    }

    private void InteractiveSlider_MouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not Slider slider
            || !_sliderPointerInteractions.TryGetValue(slider, out var interaction)
            || !interaction.IsPointerDown
            || !ReferenceEquals(interaction.ActiveSlider, slider)
            || IsControlDisabled(slider))
        {
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed && !interaction.IsThumbDrag)
        {
            SetSliderValueFromPointer(slider, e);
        }

        ShowSliderToolTip(interaction, slider, includeSeekPosition: true);
    }

    private void InteractiveSlider_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Slider slider
            && _sliderPointerInteractions.TryGetValue(slider, out var interaction)
            && !interaction.IsPointerDown
            && ReferenceEquals(interaction.ActiveSlider, slider))
        {
            BeginSliderToolTipLinger(interaction);
        }
    }

    private async void InteractiveSlider_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (sender is not Slider slider
            || !_sliderPointerInteractions.TryGetValue(slider, out var interaction)
            || !ReferenceEquals(interaction.ActiveSlider, slider))
        {
            return;
        }

        interaction.OwnsMouseCapture = false;
        if (interaction.IsPointerDown)
        {
            if (Mouse.LeftButton != MouseButtonState.Pressed)
            {
                if (interaction.Kind == SliderInteractionKind.Seek)
                {
                    await CompleteSeekAsync(slider);
                }
                else
                {
                    CompleteVolumeInteraction(slider);
                }

                return;
            }

            _ = Dispatcher.BeginInvoke(() =>
            {
                if (interaction.IsPointerDown
                    && ReferenceEquals(interaction.ActiveSlider, slider)
                    && !slider.IsMouseCaptureWithin)
                {
                    CancelSliderPointerInteraction(interaction);
                }
            }, DispatcherPriority.Input);
            return;
        }

        BeginSliderToolTipLinger(interaction);
    }

    private void BeginSliderPointerInteraction(
        SliderPointerInteraction interaction,
        Slider slider,
        MouseButtonEventArgs e)
    {
        if (interaction.IsPointerDown && !ReferenceEquals(interaction.ActiveSlider, slider))
        {
            CancelSliderPointerInteraction(interaction);
        }

        if (interaction.ActiveSlider is { } previous
            && !ReferenceEquals(previous, slider))
        {
            CloseSliderToolTip(interaction, previous);
        }

        GetSliderToolTipTimer(interaction).Stop();
        interaction.ActiveSlider = slider;
        interaction.IsPointerDown = true;
        interaction.IsThumbDrag = IsPointerOverSliderThumb(e, slider);
        interaction.OwnsMouseCapture = false;

        if (!interaction.IsThumbDrag)
        {
            SetSliderValueFromPointer(slider, e);
            interaction.OwnsMouseCapture = slider.CaptureMouse();
            e.Handled = true;
        }

        ShowSliderToolTip(interaction, slider, includeSeekPosition: true);
    }

    private void CompleteVolumeInteraction(Slider slider)
    {
        var interaction = _volumeSliderInteraction;
        if (!interaction.IsPointerDown || !ReferenceEquals(interaction.ActiveSlider, slider))
        {
            return;
        }

        EndSliderPointerInteraction(interaction, slider, releaseNativeCapture: false);
        ShowSliderToolTip(interaction, slider, includeSeekPosition: false);
        BeginSliderToolTipLinger(interaction);
    }

    private void CancelSliderPointerInteraction(SliderPointerInteraction interaction)
    {
        var slider = interaction.ActiveSlider;
        interaction.IsPointerDown = false;
        interaction.IsThumbDrag = false;
        if (slider is not null)
        {
            ReleaseSliderMouseCapture(interaction, slider, releaseNativeCapture: true);
        }

        HideSliderToolTip(interaction);
        if (interaction.Kind == SliderInteractionKind.Seek)
        {
            UpdateTimelineUi();
        }
        if (UsesFloatingControls && !ShouldKeepCompactHoverControlsOpen())
        {
            ScheduleCompactHoverLeave();
        }
    }

    private void EndSliderPointerInteraction(
        SliderPointerInteraction interaction,
        Slider slider,
        bool releaseNativeCapture)
    {
        interaction.IsPointerDown = false;
        interaction.IsThumbDrag = false;
        ReleaseSliderMouseCapture(interaction, slider, releaseNativeCapture);
        if (UsesFloatingControls && !ShouldKeepCompactHoverControlsOpen())
        {
            ScheduleCompactHoverLeave();
        }
    }

    private static void ReleaseSliderMouseCapture(
        SliderPointerInteraction interaction,
        Slider slider,
        bool releaseNativeCapture)
    {
        var ownsMouseCapture = interaction.OwnsMouseCapture;
        interaction.OwnsMouseCapture = false;
        if (ownsMouseCapture && slider.IsMouseCaptured)
        {
            slider.ReleaseMouseCapture();
            return;
        }

        if (releaseNativeCapture && IsMouseCaptureWithinSlider(slider))
        {
            Mouse.Capture(null);
        }
    }

    private static bool IsMouseCaptureWithinSlider(Slider slider)
    {
        if (Mouse.Captured is not DependencyObject captured)
        {
            return false;
        }

        return ReferenceEquals(captured, slider) || IsVisualDescendantOf(captured, slider);
    }

    private async Task LoadCompactBurnDiscArtworkAsync()
    {
        try
        {
            var artwork = await CdArtworkComposer.ComposeDefaultAsync(_burnDiscArtworkCts.Token);
            if (!_burnDiscArtworkCts.IsCancellationRequested)
            {
                _defaultCompactBurnDiscArtwork = artwork;
                if (_burningWindow is null || Snapshot.HasSession)
                {
                    CompactBurnDiscImage.Source = artwork;
                }
            }
        }
        catch (OperationCanceledException) when (_burnDiscArtworkCts.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Unable to compose the burn CD artwork: {ex}");
        }
    }

    private void CompactBurnSlot_MouseEnter(object sender, MouseEventArgs e)
    {
        if (Snapshot.HasSession
            || _isBurnDiscPointerDown
            || _isBurnDiscInserting
            || _suppressBurnDiscHoverUntilLeave)
        {
            return;
        }

        CompactBurnSlot.Height = BurnDiscEjectedSurfaceHeight;
        AnimateCompactBurnDisc(
            BurnDiscEjectedOffsetY,
            BurnDiscEjectedAngle,
            TimeSpan.FromMilliseconds(280),
            EasingMode.EaseOut);
    }

    private void CompactBurnSlot_MouseLeave(object sender, MouseEventArgs e)
    {
        var wasSuppressingHover = _suppressBurnDiscHoverUntilLeave;
        _suppressBurnDiscHoverUntilLeave = false;
        if (_isBurnDiscPointerDown
            || _isBurnDiscDragging
            || _isBurnDiscInserting
            || wasSuppressingHover)
        {
            return;
        }

        AnimateCompactBurnDisc(
            BurnDiscRetractedOffsetY,
            0,
            TimeSpan.FromMilliseconds(220),
            EasingMode.EaseIn,
            collapseSurfaceWhenComplete: true);
    }

    private void CompactBurnSlot_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Snapshot.HasSession || _isBurnDiscInserting || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        e.Handled = true;
        _suppressBurnDiscHoverUntilLeave = false;
        if (!Mouse.Capture(CompactBurnSlot, CaptureMode.Element))
        {
            return;
        }

        _isBurnDiscPointerDown = true;
        _isBurnDiscDragging = false;
        _burnDiscAnimationGeneration++;
        CompactBurnDiscEject.BeginAnimation(TranslateTransform3D.OffsetYProperty, null);
        CompactBurnDiscSpin.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
        CompactBurnSlot.Height = BurnDiscEjectedSurfaceHeight;
        CompactBurnDiscEject.OffsetY = BurnDiscEjectedOffsetY;
        CompactBurnDiscSpin.Angle = BurnDiscEjectedAngle;

        var point = e.GetPosition(this);
        var now = Stopwatch.GetTimestamp();
        _burnDiscDragStartY = point.Y;
        _burnDiscDragStartAngle = BurnDiscEjectedAngle;
        _burnDiscPullDistance = 0;
        _burnDiscLastPointerY = point.Y;
        _burnDiscReleaseVelocityY = 0;
        _burnDiscDragStartedAt = now;
        _burnDiscLastSampleAt = now;
    }

    private void CompactBurnSlot_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isBurnDiscPointerDown)
        {
            return;
        }

        e.Handled = true;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CompleteCompactBurnDiscPointerInteraction(
                releaseMouseCapture: true,
                allowClickAction: false);
            return;
        }

        var point = e.GetPosition(this);
        var downwardDelta = point.Y - _burnDiscDragStartY;
        if (!_isBurnDiscDragging)
        {
            if (downwardDelta < SystemParameters.MinimumVerticalDragDistance)
            {
                UpdateBurnDiscVelocitySample(point.Y);
                return;
            }

            _isBurnDiscDragging = true;
            EnableCompactBurnDiscOverflow();
            CompactBurnSlot.Height = BurnDiscMaxSurfaceHeight;
            CompactBurnSlot.Cursor = Cursors.SizeAll;
            Mouse.OverrideCursor = Cursors.SizeAll;
        }

        _burnDiscPullDistance = Math.Clamp(
            downwardDelta - SystemParameters.MinimumVerticalDragDistance,
            0,
            BurnDiscMaxPullDistance);
        if (!_isBurnPresentationDetached
            && _burningWindow is not null
            && !Snapshot.HasSession
            && _burnDiscPullDistance >= BurnDiscPresentationDetachDistance)
        {
            DetachBurnPresentationForDiscRemoval();
        }

        CompactBurnDiscEject.OffsetY = Math.Max(
            BurnDiscMaxPulledOffsetY,
            BurnDiscEjectedOffsetY - (_burnDiscPullDistance * BurnDiscPullOffsetPerDip));
        CompactBurnDiscSpin.Angle = _burnDiscDragStartAngle
            + (_burnDiscPullDistance * BurnDiscPullSpinPerDip);

        UpdateBurnDiscVelocitySample(point.Y);
    }

    private void CompactBurnSlot_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isBurnDiscPointerDown)
        {
            return;
        }

        e.Handled = true;
        UpdateBurnDiscVelocitySample(e.GetPosition(this).Y);
        CompleteCompactBurnDiscPointerInteraction(releaseMouseCapture: true);
    }

    private void CompactBurnSlot_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_isBurnDiscPointerDown)
        {
            CompleteCompactBurnDiscPointerInteraction(
                releaseMouseCapture: false,
                allowClickAction: false);
        }
    }

    private void UpdateBurnDiscVelocitySample(double pointerY)
    {
        var now = Stopwatch.GetTimestamp();
        var elapsedSeconds = (now - _burnDiscLastSampleAt) / (double)Stopwatch.Frequency;
        if (elapsedSeconds is > 0 and <= 0.14)
        {
            var instantVelocity = (pointerY - _burnDiscLastPointerY) / elapsedSeconds;
            _burnDiscReleaseVelocityY = (_burnDiscReleaseVelocityY * 0.55) + (instantVelocity * 0.45);
        }
        else if (elapsedSeconds > 0.14)
        {
            _burnDiscReleaseVelocityY = 0;
        }

        _burnDiscLastPointerY = pointerY;
        _burnDiscLastSampleAt = now;
    }

    private void CompleteCompactBurnDiscPointerInteraction(
        bool releaseMouseCapture,
        bool allowClickAction = true)
    {
        if (!_isBurnDiscPointerDown)
        {
            return;
        }

        var wasDragging = _isBurnDiscDragging;
        var now = Stopwatch.GetTimestamp();
        var secondsSinceLastSample = (now - _burnDiscLastSampleAt) / (double)Stopwatch.Frequency;
        var releaseVelocityY = secondsSinceLastSample <= 0.14
            ? _burnDiscReleaseVelocityY
            : 0;
        var interactionSeconds = Math.Max(
            0.05,
            (now - _burnDiscDragStartedAt) / (double)Stopwatch.Frequency);

        _isBurnDiscPointerDown = false;
        _isBurnDiscDragging = false;
        CompactBurnSlot.Cursor = Cursors.Hand;
        Mouse.OverrideCursor = null;

        if (!wasDragging)
        {
            if (releaseMouseCapture && CompactBurnSlot.IsMouseCaptured)
            {
                Mouse.Capture(null);
            }

            var shouldOpenBurningWindow = allowClickAction && CompactBurnSlot.IsMouseOver;
            if (shouldOpenBurningWindow)
            {
                CompactBurnSlot.Height = BurnDiscEjectedSurfaceHeight;
                AnimateCompactBurnDisc(
                    BurnDiscEjectedOffsetY,
                    BurnDiscEjectedAngle,
                    TimeSpan.FromMilliseconds(120),
                    EasingMode.EaseOut);
            }
            else
            {
                AnimateCompactBurnDisc(
                    BurnDiscRetractedOffsetY,
                    0,
                    TimeSpan.FromMilliseconds(220),
                    EasingMode.EaseIn,
                    collapseSurfaceWhenComplete: true);
            }

            if (shouldOpenBurningWindow)
            {
                Dispatcher.BeginInvoke(
                    () => _ = OpenBurningWindowAsync(),
                    DispatcherPriority.Input);
            }
            if (UsesFloatingControls && !ShouldKeepCompactHoverControlsOpen())
            {
                ScheduleCompactHoverLeave();
            }
            return;
        }

        _isBurnDiscInserting = true;
        if (releaseMouseCapture && CompactBurnSlot.IsMouseCaptured)
        {
            Mouse.Capture(null);
        }
        _suppressBurnDiscHoverUntilLeave = CompactBurnSlot.IsMouseOver;

        var pullRate = _burnDiscPullDistance / interactionSeconds;
        var inwardFlickSpeed = Math.Max(0, -releaseVelocityY);
        var speed = Math.Max(pullRate, inwardFlickSpeed * 0.75);
        var speedFactor = Math.Clamp((speed - 45) / 430, 0, 1);
        var remainingPull = BurnDiscMaxPullDistance - _burnDiscPullDistance;
        var coastDistance = Math.Clamp(
            Math.Max(0, releaseVelocityY) * 0.035,
            0,
            Math.Min(12, remainingPull));
        AnimateCompactBurnDiscInsertion(coastDistance, speedFactor);
        if (UsesFloatingControls && !ShouldKeepCompactHoverControlsOpen())
        {
            ScheduleCompactHoverLeave();
        }
    }

    private void AnimateCompactBurnDiscInsertion(double coastDistance, double speedFactor)
    {
        var currentOffsetY = CompactBurnDiscEject.OffsetY;
        var currentAngle = CompactBurnDiscSpin.Angle;
        var coastMilliseconds = coastDistance > 0.25
            ? Math.Clamp(45 + (coastDistance * 3), 45, 80)
            : 0;
        var insertMilliseconds = 360 - (230 * speedFactor);
        var coastTime = TimeSpan.FromMilliseconds(coastMilliseconds);
        var totalTime = coastTime + TimeSpan.FromMilliseconds(insertMilliseconds);
        var coastOffsetY = Math.Max(
            BurnDiscMaxPulledOffsetY,
            currentOffsetY - (coastDistance * BurnDiscPullOffsetPerDip));
        var coastAngle = currentAngle + (coastDistance * BurnDiscPullSpinPerDip);
        var finalAngle = currentAngle + 96 + (150 * speedFactor);
        var generation = ++_burnDiscAnimationGeneration;

        var offsetAnimation = new DoubleAnimationUsingKeyFrames();
        var spinAnimation = new DoubleAnimationUsingKeyFrames();
        if (coastMilliseconds > 0)
        {
            var coastSpline = new KeySpline(0.1, 0.7, 0.25, 1);
            offsetAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(
                coastOffsetY,
                KeyTime.FromTimeSpan(coastTime),
                coastSpline));
            spinAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(
                coastAngle,
                KeyTime.FromTimeSpan(coastTime),
                coastSpline));
        }

        var insertSpline = new KeySpline(0.5, 0, 0.85, 0.45);
        offsetAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(
            BurnDiscRetractedOffsetY,
            KeyTime.FromTimeSpan(totalTime),
            insertSpline));
        spinAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(
            finalAngle,
            KeyTime.FromTimeSpan(totalTime),
            insertSpline));
        offsetAnimation.Completed += (_, _) =>
        {
            if (generation != _burnDiscAnimationGeneration)
            {
                return;
            }

            _isBurnDiscInserting = false;
            CompactBurnDiscEject.BeginAnimation(TranslateTransform3D.OffsetYProperty, null);
            CompactBurnDiscSpin.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
            CompactBurnDiscEject.OffsetY = BurnDiscRetractedOffsetY;
            CompactBurnDiscSpin.Angle = 0;
            CompactBurnSlot.Height = BurnDiscCollapsedSurfaceHeight;
            ClearStaleBurnDiscHoverSuppression();
            DisableCompactBurnDiscOverflow();
            RestoreBurnPresentationAfterDiscInsertion();
        };

        CompactBurnDiscEject.BeginAnimation(
            TranslateTransform3D.OffsetYProperty,
            offsetAnimation,
            HandoffBehavior.SnapshotAndReplace);
        CompactBurnDiscSpin.BeginAnimation(
            AxisAngleRotation3D.AngleProperty,
            spinAnimation,
            HandoffBehavior.SnapshotAndReplace);
    }

    private void ClearStaleBurnDiscHoverSuppression()
    {
        if (!_suppressBurnDiscHoverUntilLeave)
        {
            return;
        }

        var pointer = Mouse.GetPosition(CompactBurnSlot);
        if (pointer.X < 0
            || pointer.X > CompactBurnSlot.ActualWidth
            || pointer.Y < 0
            || pointer.Y > BurnDiscCollapsedSurfaceHeight)
        {
            _suppressBurnDiscHoverUntilLeave = false;
        }
    }

    private async Task OpenBurningWindowAsync(bool allowDuringPlayback = false, bool folder = false)
    {
        if (_burningWindow is { } openBurningWindow)
        {
            if (_isBurningWindowHiddenByDiscRemoval || !openBurningWindow.IsVisible)
            {
                CancelBurnDiscReading();
                _isBurnPresentationDetached = false;
                _isBurningWindowHiddenByDiscRemoval = false;
                openBurningWindow.ShowAfterDiscInsertion();
                RefreshCompactBurnPresentation();
                return;
            }

            openBurningWindow.BringToFront();
            return;
        }

        if (_isOpeningBurningWindow || (!allowDuringPlayback && Snapshot.HasSession))
        {
            return;
        }

        _isOpeningBurningWindow = true;
        // Suppress topmost only while the modal file picker is up; the player keeps
        // its always-on-top state for the whole life of the burning window.
        PushDisableTopmost();
        try
        {
            string[] files;
            string? selectedFolder = null;
            if (folder)
            {
                var picker = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("ChooseAFolderOfAudioTracks") };
                if ((IsVisible ? picker.ShowDialog(this) : picker.ShowDialog()) != true) return;
                try
                {
                    selectedFolder = picker.FolderName;
                    files = await Task.Run(() => BurnDiscService.FindTracks(selectedFolder));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AppDialogWindow.ShowWarning(this, Loc.Get("CouldNotOpenFolder"), ex.Message);
                    return;
                }
            }
            else
            {
                var picker = new Microsoft.Win32.OpenFileDialog
                {
                    Title = Loc.Get("ChooseOneOrMoreAudioFilesTo"),
                    CheckFileExists = true,
                    Multiselect = true,
                    Filter = BurnDiscService.Filter
                };
                if ((IsVisible ? picker.ShowDialog(this) : picker.ShowDialog()) != true) return;
                files = picker.FileNames;
            }

            if (files.Length is 0 or > GlobeBurnShareRequest.MaximumTrackCount)
            {
                AppDialogWindow.ShowWarning(this, Loc.Get("ChooseAudioFiles"),
                    Loc.Get("AudioSelectionLimit", GlobeBurnShareRequest.MaximumTrackCount));
                return;
            }

            var artworkLoader = new ImageArtworkLoader();
            var audioTagService = new AudioTagService();
            var tracks = new List<BurnTrackDraft>();
            var failed = new List<string>();
            var artwork = new Dictionary<string, ArtworkAsset>();
            ArtworkAsset? Reuse(ArtworkAsset? asset)
            {
                if (asset == null) return null;
                var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(asset.Data));
                if (!artwork.TryGetValue(key, out var existing)) artwork[key] = existing = asset;
                return existing;
            }
            using var cancel = new CancellationTokenSource();
            Exception? importError = null;
            var progress = new OperationProgressWindow(this, Loc.Get("Burn"), Loc.Get("ReadingAudioFiles"),
                Loc.Get("LoadingTrackDetailsAndArtwork"), false, cancel.Cancel);
            progress.ContentRendered += async (_, _) =>
            {
                try
                {
                    foreach (var file in files)
                    {
                        progress.SetProgress((double)(tracks.Count + failed.Count) / files.Length, Path.GetFileName(file));
                        try
                        {
                            var track = await audioTagService.ReadAsync(file, cancel.Token);
                            if (files.Length > 1)
                            {
                                track.CoverArtwork = Reuse(track.CoverArtwork);
                                if (!track.CoverArtworkWasCropped)
                                    track.CoverArtworkOriginalData = track.CoverArtwork?.Data;
                                track.DiscArtwork = Reuse(track.DiscArtwork);
                            }
                            tracks.Add(track);
                        }
                        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
                        {
                            failed.Add(Path.GetFileName(file));
                        }
                    }
                }
                catch (Exception ex) { importError = ex; }
                finally { progress.CloseOperationWindow(); }
            };
            progress.ShowDialog();
            if (importError != null) throw importError;
            if (cancel.IsCancellationRequested) return;
            if (tracks.Count == 0)
            {
                AppDialogWindow.ShowWarning(this, Loc.Get("UnsupportedAudio"), Loc.Get("NoReadableAudioFilesWereFound"));
                return;
            }
            if (failed.Count > 0 && AppDialogWindow.ShowQuestion(this, Loc.Get("SomeFilesCouldNotBeRead"),
                Loc.Get("SkipUnreadableFilesPrompt", failed.Count, tracks.Count) +
                string.Join(Environment.NewLine, failed.Take(5))) != MessageBoxResult.Yes)
                return;

            var disc = tracks.Count > 1 ? new BurnDisc(tracks) : null;
            if (disc != null && selectedFolder != null)
                await Task.Run(() => BurnDiscService.RestoreFolder(disc, selectedFolder));
            var burningWindow = new BurningWindow(
                tracks[0], disc,
                audioTagService,
                artworkLoader,
                _settingsService,
                _globeConnectionService);
            _burningWindow = burningWindow;
            CancelBurnDiscReading();
            _isBurnPresentationDetached = false;
            _isBurningWindowHiddenByDiscRemoval = false;
            burningWindow.Closed += BurningWindow_Closed;
            burningWindow.PresentationChanged += BurningWindow_PresentationChanged;
            burningWindow.TrackReplaced += BurningWindow_TrackReplaced;
            burningWindow.BurnCompleted += BurningWindow_BurnCompleted;
            burningWindow.CloseRequestCanceled += BurningWindow_CloseRequestCanceled;
            try
            {
                ShowGlassToolWindow(burningWindow);
                RefreshCompactBurnPresentation();
            }
            catch
            {
                burningWindow.Closed -= BurningWindow_Closed;
                burningWindow.PresentationChanged -= BurningWindow_PresentationChanged;
                burningWindow.TrackReplaced -= BurningWindow_TrackReplaced;
                burningWindow.BurnCompleted -= BurningWindow_BurnCompleted;
                burningWindow.CloseRequestCanceled -= BurningWindow_CloseRequestCanceled;
                _burningWindow = null;
                throw;
            }
        }
        catch (Exception ex)
        {
            AppDialogWindow.ShowError(
                this,
                Loc.Get("CouldNotOpenTheCDBurner"),
                ex.Message);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            ResetCompactBurnDisc();
            PopRestoreTopmost();
            _isOpeningBurningWindow = false;
        }
    }

    private void ShowGlassToolWindow(GlassToolWindow window)
    {
        if (_glassTransparencyPreview is { } previewTransparency)
        {
            window.PreviewGlassTransparency(previewTransparency);
        }

        window.Show();
        window.Activate();
    }

    private IEnumerable<GlassToolWindow> GetOpenGlassToolWindows()
    {
        if (_burningWindow is not null)
        {
            yield return _burningWindow;
        }

        if (_artistPhotoPreviewWindow is not null)
        {
            yield return _artistPhotoPreviewWindow;
        }
    }

    private void MusicInfoPanel_ArtistPhotoPreviewRequested(
        string artistName,
        IReadOnlyList<ArtistPreviewPhotoItem> photos,
        int initialIndex)
    {
        OpenArtistPhotoPreview(artistName, photos, initialIndex);
    }

    private void OpenArtistPhotoPreview(
        string artistName,
        IReadOnlyList<ArtistPreviewPhotoItem> photos,
        int initialIndex)
    {
        if (photos.Count == 0)
        {
            return;
        }

        if (_artistPhotoPreviewWindow is { IsClosingOrClosed: false } openWindow)
        {
            openWindow.ShowGallery(artistName, photos, initialIndex);
            openWindow.BringToFront();
            return;
        }

        var window = new ArtistPhotoPreviewWindow(
            artistName,
            photos,
            initialIndex,
            _artistArtworkService,
            _settingsService);
        _artistPhotoPreviewWindow = window;
        window.Closed += ArtistPhotoPreviewWindow_Closed;
        try
        {
            ShowGlassToolWindow(window);
        }
        catch
        {
            window.Closed -= ArtistPhotoPreviewWindow_Closed;
            if (ReferenceEquals(_artistPhotoPreviewWindow, window))
            {
                _artistPhotoPreviewWindow = null;
            }
            throw;
        }
    }

    private void ArtistPhotoPreviewWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is ArtistPhotoPreviewWindow window)
        {
            window.Closed -= ArtistPhotoPreviewWindow_Closed;
        }

        if (!ReferenceEquals(_artistPhotoPreviewWindow, sender))
        {
            return;
        }

        _artistPhotoPreviewWindow = null;
        if (_isWaitingForArtistPhotoPreviewWindowClose)
        {
            _isWaitingForArtistPhotoPreviewWindowClose = false;
            Dispatcher.BeginInvoke(PlayCloseAnimation, DispatcherPriority.Normal);
        }
    }

    private void BurningWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is BurningWindow burningWindow)
        {
            burningWindow.Closed -= BurningWindow_Closed;
            burningWindow.PresentationChanged -= BurningWindow_PresentationChanged;
            burningWindow.TrackReplaced -= BurningWindow_TrackReplaced;
            burningWindow.BurnCompleted -= BurningWindow_BurnCompleted;
            burningWindow.CloseRequestCanceled -= BurningWindow_CloseRequestCanceled;
        }

        if (ReferenceEquals(_burningWindow, sender))
        {
            _burningWindow = null;
        }

        CancelBurnDiscReading();
        _isBurnPresentationDetached = false;
        _isBurningWindowHiddenByDiscRemoval = false;
        RefreshCompactBurnPresentation();
        if (_isWaitingForBurningWindowClose)
        {
            _isWaitingForBurningWindowClose = false;
            Dispatcher.BeginInvoke(PlayCloseAnimation, DispatcherPriority.Normal);
        }
    }

    private void BurningWindow_PresentationChanged(object? sender, EventArgs e)
    {
        if (ReferenceEquals(_burningWindow, sender))
        {
            RefreshCompactBurnPresentation();
        }
    }

    private void BurningWindow_TrackReplaced(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(_burningWindow, sender))
        {
            return;
        }

        CancelBurnDiscReading();
        _isBurnPresentationDetached = false;
        _isBurningWindowHiddenByDiscRemoval = false;
        RefreshCompactBurnPresentation();
    }

    private void BurningWindow_BurnCompleted(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(_burningWindow, sender) || sender is not BurningWindow burningWindow)
        {
            return;
        }

        var details = string.Join(
            " — ",
            new[] { burningWindow.PresentationTitle, burningWindow.PresentationArtist }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
        ShowNotification(
            Loc.Get("YourCDHasBeenBurned"),
            details,
            burningWindow.PresentationCover);
    }

    private void BurningWindow_CloseRequestCanceled(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(_burningWindow, sender))
        {
            return;
        }

        if (!_isWaitingForBurningWindowClose)
        {
            if (_isBurningWindowHiddenByDiscRemoval && sender is BurningWindow hiddenBurningWindow)
            {
                Dispatcher.BeginInvoke(
                    hiddenBurningWindow.HideForDiscRemoval,
                    DispatcherPriority.Normal);
            }
            return;
        }

        _isWaitingForBurningWindowClose = false;
        _isExitingFromTray = false;
        if (_isBurningWindowHiddenByDiscRemoval && sender is BurningWindow burningWindow)
        {
            CancelBurnDiscReading();
            _isBurnPresentationDetached = false;
            _isBurningWindowHiddenByDiscRemoval = false;
            burningWindow.ShowAfterDiscInsertion();
            RefreshCompactBurnPresentation();
        }
    }

    private void RefreshCompactBurnPresentation()
    {
        var burningWindow = _burningWindow;
        var isBurningPresentationActive = !Snapshot.HasSession
            && burningWindow is not null
            && !_isBurnPresentationDetached;
        if (!isBurningPresentationActive)
        {
            TitleText.Text = Snapshot.Title;
            DescriptionText.Text = Snapshot.Description;
            DescriptionText.Visibility = Visibility.Visible;
            SetImageSourceIfChanged(ArtImage, Snapshot.CoverArt);
            SetImageSourceIfChanged(BlurredArtImage, GetArtworkBackdropSource(Snapshot.CoverArt));
            ArtImage.BeginAnimation(OpacityProperty, null);
            ArtImage.Opacity = 1;
            ArtPlaceholderText.Visibility = Snapshot.CoverArt is null
                ? Visibility.Visible
                : Visibility.Collapsed;
            ApplyArtworkTint(Snapshot.CoverArt);
            if (burningWindow is null || Snapshot.HasSession)
            {
                ResetBurnPresentationDiscArtwork();
            }
            return;
        }

        if (_isBurnPresentationReading)
        {
            TitleText.Text = Loc.Get("Reading");
            DescriptionText.Text = string.Empty;
            DescriptionText.Visibility = Visibility.Collapsed;
            SetImageSourceIfChanged(ArtImage, null);
            SetImageSourceIfChanged(BlurredArtImage, null);
            ArtImage.BeginAnimation(OpacityProperty, null);
            ArtImage.Opacity = 1;
            ArtPlaceholderText.Visibility = Visibility.Visible;
            ApplyArtworkTint(null);
            _ = UpdateBurnPresentationDiscArtworkAsync(burningWindow!.PresentationDisc);
            return;
        }

        TitleText.Text = Loc.Get("Burning");
        var details = string.Join(
            " — ",
            new[] { burningWindow!.PresentationTitle, burningWindow.PresentationArtist }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
        DescriptionText.Text = details;
        DescriptionText.Visibility = details.Length == 0
            ? Visibility.Collapsed
            : Visibility.Visible;

        var cover = burningWindow.PresentationCover;
        SetImageSourceIfChanged(ArtImage, cover);
        SetImageSourceIfChanged(BlurredArtImage, cover);
        ArtImage.BeginAnimation(OpacityProperty, null);
        ArtImage.Opacity = 1;
        ArtPlaceholderText.Visibility = cover is null ? Visibility.Visible : Visibility.Collapsed;
        ApplyArtworkTint(cover);
        _ = UpdateBurnPresentationDiscArtworkAsync(burningWindow.PresentationDisc);
    }

    private async Task UpdateBurnPresentationDiscArtworkAsync(BitmapSource artwork)
    {
        if (ReferenceEquals(_burnPresentationDiscSource, artwork))
        {
            return;
        }

        _burnPresentationDiscSource = artwork;
        var generation = ++_burnPresentationArtworkGeneration;
        var cancellation = new CancellationTokenSource();
        var previousCancellation = Interlocked.Exchange(ref _burnPresentationArtworkCts, cancellation);
        previousCancellation?.Cancel();
        previousCancellation?.Dispose();
        try
        {
            var composed = await CdArtworkComposer.ComposeAsync(artwork, cancellation.Token);
            if (generation == _burnPresentationArtworkGeneration
                && !cancellation.IsCancellationRequested
                && _burningWindow is not null
                && !Snapshot.HasSession)
            {
                CompactBurnDiscImage.Source = composed;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Unable to compose the active burn CD artwork: {ex}");
        }
        finally
        {
            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _burnPresentationArtworkCts, null, cancellation),
                    cancellation))
            {
                cancellation.Dispose();
            }
        }
    }

    private void ResetBurnPresentationDiscArtwork()
    {
        _burnPresentationDiscSource = null;
        _burnPresentationArtworkGeneration++;
        var cancellation = Interlocked.Exchange(ref _burnPresentationArtworkCts, null);
        cancellation?.Cancel();
        cancellation?.Dispose();
        if (_defaultCompactBurnDiscArtwork is not null)
        {
            CompactBurnDiscImage.Source = _defaultCompactBurnDiscArtwork;
        }
    }

    private void AnimateCompactBurnDisc(
        double offsetY,
        double angle,
        TimeSpan duration,
        EasingMode easingMode,
        bool collapseSurfaceWhenComplete = false)
    {
        var generation = ++_burnDiscAnimationGeneration;
        var offsetAnimation = new DoubleAnimation(offsetY, duration)
        {
            EasingFunction = new CubicEase { EasingMode = easingMode }
        };
        if (collapseSurfaceWhenComplete)
        {
            offsetAnimation.Completed += (_, _) =>
            {
                if (generation == _burnDiscAnimationGeneration
                    && !_isBurnDiscPointerDown
                    && !_isBurnDiscInserting)
                {
                    CompactBurnSlot.Height = BurnDiscCollapsedSurfaceHeight;
                }
            };
        }

        CompactBurnDiscEject.BeginAnimation(
            TranslateTransform3D.OffsetYProperty,
            offsetAnimation,
            HandoffBehavior.SnapshotAndReplace);

        CompactBurnDiscSpin.BeginAnimation(
            AxisAngleRotation3D.AngleProperty,
            new DoubleAnimation(angle, duration)
            {
                EasingFunction = new CubicEase { EasingMode = easingMode }
            },
            HandoffBehavior.SnapshotAndReplace);
    }

    private void EnableCompactBurnDiscOverflow()
    {
        if (_isBurnDiscOverflowActive || _isExpanded || _isLyricsMode || _isFullscreen)
        {
            return;
        }

        _isBurnDiscOverflowActive = true;
        var compactHeight = CurrentCompactHeight;
        RootCard.Height = compactHeight;
        RootCard.VerticalAlignment = VerticalAlignment.Top;
        ClearRoundedWindowRegion();
        SetWindowSize(CurrentCompactWidth, compactHeight + BurnDiscOverflowExtraHeight);
    }

    private void DisableCompactBurnDiscOverflow()
    {
        if (!_isBurnDiscOverflowActive)
        {
            return;
        }

        _isBurnDiscOverflowActive = false;
        SetWindowSize(CurrentCompactWidth, CurrentCompactHeight);
        RootCard.ClearValue(HeightProperty);
        RootCard.ClearValue(VerticalAlignmentProperty);
        UpdateLayout();
        ApplyRoundedWindowRegion();
    }

    private void ResetCompactBurnDisc()
    {
        _burnDiscAnimationGeneration++;
        _isBurnDiscPointerDown = false;
        _isBurnDiscDragging = false;
        _isBurnDiscInserting = false;
        _suppressBurnDiscHoverUntilLeave = false;
        CompactBurnSlot.Cursor = Cursors.Hand;
        Mouse.OverrideCursor = null;
        if (CompactBurnSlot.IsMouseCaptured)
        {
            Mouse.Capture(null);
        }

        CompactBurnDiscEject.BeginAnimation(TranslateTransform3D.OffsetYProperty, null);
        CompactBurnDiscSpin.BeginAnimation(AxisAngleRotation3D.AngleProperty, null);
        CompactBurnDiscEject.OffsetY = BurnDiscRetractedOffsetY;
        CompactBurnDiscSpin.Angle = 0;
        CompactBurnSlot.Height = BurnDiscCollapsedSurfaceHeight;
        DisableCompactBurnDiscOverflow();
    }

    private void RestoreBurnPresentationAfterDiscInsertion()
    {
        if (!_isBurnPresentationDetached || _burningWindow is not { } burningWindow)
        {
            return;
        }

        _isBurnPresentationDetached = false;
        if (!_isBurningWindowHiddenByDiscRemoval)
        {
            RefreshCompactBurnPresentation();
            return;
        }

        BeginBurnDiscReading(burningWindow);
    }

    private void DetachBurnPresentationForDiscRemoval()
    {
        if (_isBurnPresentationDetached || _burningWindow is not { } burningWindow)
        {
            return;
        }

        CancelBurnDiscReading();
        _isBurnPresentationDetached = true;
        _isBurningWindowHiddenByDiscRemoval = true;
        burningWindow.HideForDiscRemoval();

        RefreshCompactBurnPresentation();
    }

    private void BeginBurnDiscReading(BurningWindow burningWindow)
    {
        CancelBurnDiscReading();
        _isBurnPresentationReading = true;
        RefreshCompactBurnPresentation();

        var cancellation = new CancellationTokenSource();
        _burnDiscReadingCts = cancellation;
        var generation = ++_burnDiscReadingGeneration;
        _ = CompleteBurnDiscReadingAsync(burningWindow, generation, cancellation);
    }

    private async Task CompleteBurnDiscReadingAsync(
        BurningWindow burningWindow,
        int generation,
        CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(BurnDiscReadingDelay, cancellation.Token);
            if (generation != _burnDiscReadingGeneration
                || cancellation.IsCancellationRequested
                || !ReferenceEquals(_burningWindow, burningWindow)
                || _isBurnPresentationDetached
                || !_isBurnPresentationReading)
            {
                return;
            }

            _isBurnPresentationReading = false;
            _isBurningWindowHiddenByDiscRemoval = false;
            burningWindow.ShowAfterDiscInsertion();
            RefreshCompactBurnPresentation();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _burnDiscReadingCts, null, cancellation),
                    cancellation))
            {
                cancellation.Dispose();
            }
        }
    }

    private void CancelBurnDiscReading()
    {
        _isBurnPresentationReading = false;
        _burnDiscReadingGeneration++;
        var cancellation = Interlocked.Exchange(ref _burnDiscReadingCts, null);
        cancellation?.Cancel();
        cancellation?.Dispose();
    }

    private static ToolTip CreateSeekToolTip(Slider slider)
    {
        return CreateSliderToolTip(Loc.Get("Seek"), slider);
    }

    private static ToolTip CreateSliderToolTip(object content, Slider slider)
    {
        var toolTip = new ToolTip
        {
            Content = content,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Custom,
            PlacementTarget = slider,
            StaysOpen = true,
            CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
            [
                // Center the tooltip above the placement rectangle (the thumb).
                new System.Windows.Controls.Primitives.CustomPopupPlacement(
                    new Point((targetSize.Width - popupSize.Width) / 2, -popupSize.Height - 5),
                    System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)
            ]
        };
        return toolTip;
    }

    // Anchor to the real template thumb whenever possible. The fallback mirrors
    // its value fraction for templates that have not completed layout yet.
    private static void UpdateSliderToolTipPlacement(Slider slider, ToolTip toolTip)
    {
        const double thumbWidth = 16;
        slider.ApplyTemplate();
        if (slider.Template.FindName("PART_Track", slider)
                is System.Windows.Controls.Primitives.Track
                {
                    Orientation: Orientation.Horizontal,
                    Thumb: { } thumb
                } track)
        {
            try
            {
                var trackOrigin = track
                    .TransformToAncestor(slider)
                    .Transform(new Point(0, 0));
                var trackRange = slider.Maximum - slider.Minimum;
                var trackFraction = trackRange > 0
                    ? Math.Clamp((slider.Value - slider.Minimum) / trackRange, 0, 1)
                    : 0;
                if (track.IsDirectionReversed)
                {
                    trackFraction = 1 - trackFraction;
                }

                if (track.ActualWidth > 0
                    && track.ActualHeight > 0
                    && thumb.ActualWidth > 0
                    && thumb.ActualHeight > 0
                    && IsFinite(trackOrigin.X)
                    && IsFinite(trackOrigin.Y))
                {
                    var thumbLeft = trackOrigin.X
                        + (trackFraction * Math.Max(0, track.ActualWidth - thumb.ActualWidth));
                    var top = trackOrigin.Y
                        + Math.Max(0, (track.ActualHeight - thumb.ActualHeight) * 0.5);
                    toolTip.PlacementRectangle = new Rect(
                        thumbLeft,
                        top,
                        thumb.ActualWidth,
                        thumb.ActualHeight);
                    NudgeOpenToolTip(toolTip);
                    return;
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        var range = slider.Maximum - slider.Minimum;
        var fraction = range > 0
            ? Math.Clamp((slider.Value - slider.Minimum) / range, 0, 1)
            : 0;
        var width = Math.Max(slider.ActualWidth, thumbWidth);
        var left = fraction * (width - thumbWidth);
        toolTip.PlacementRectangle = new Rect(left, 0, thumbWidth, slider.ActualHeight);
        NudgeOpenToolTip(toolTip);
    }

    private static void NudgeOpenToolTip(ToolTip toolTip)
    {
        if (toolTip.IsOpen)
        {
            // Popups only re-place themselves when an offset changes; nudge it so
            // the tooltip follows the thumb while dragging.
            toolTip.HorizontalOffset = toolTip.HorizontalOffset == 0 ? 0.01 : 0;
        }
    }

    private static void UpdateSeekToolTip(Slider slider, bool includePosition)
    {
        if (slider.ToolTip is not ToolTip toolTip)
        {
            slider.ToolTip = toolTip = CreateSeekToolTip(slider);
        }

        toolTip.Content = includePosition
            ? Loc.Get("SeekPosition", FormatTime(TimeSpan.FromSeconds(slider.Value)))
            : Loc.Get("Seek");
    }

    private ToolTip CreateVolumeToolTip(Slider slider)
    {
        return CreateSliderToolTip(FormatVolume(GetVolumeTitleValue(slider)), slider);
    }

    private void UpdateVolumeToolTip(Slider slider)
    {
        if (slider.ToolTip is not ToolTip toolTip)
        {
            slider.ToolTip = toolTip = CreateVolumeToolTip(slider);
        }

        toolTip.Content = FormatVolume(GetVolumeTitleValue(slider));
    }

    private void ShowSliderToolTip(
        SliderPointerInteraction interaction,
        Slider slider,
        bool includeSeekPosition)
    {
        GetSliderToolTipTimer(interaction).Stop();
        if (interaction.ActiveSlider is { } previous
            && !ReferenceEquals(previous, slider))
        {
            CloseSliderToolTip(interaction, previous);
        }

        interaction.ActiveSlider = slider;
        if (interaction.Kind == SliderInteractionKind.Seek)
        {
            UpdateSeekToolTip(slider, includeSeekPosition);
        }
        else
        {
            UpdateVolumeToolTip(slider);
        }

        if (slider.ToolTip is ToolTip toolTip)
        {
            toolTip.PlacementTarget = slider;
            UpdateSliderToolTipPlacement(slider, toolTip);
            toolTip.IsOpen = true;
        }
    }

    private void BeginSliderToolTipLinger(SliderPointerInteraction interaction)
    {
        var timer = GetSliderToolTipTimer(interaction);
        timer.Stop();
        timer.Start();
    }

    private void HideSliderToolTip(SliderPointerInteraction interaction)
    {
        GetSliderToolTipTimer(interaction).Stop();
        if (interaction.ActiveSlider is { } activeSlider)
        {
            CloseSliderToolTip(interaction, activeSlider);
        }

        if (!interaction.IsPointerDown)
        {
            interaction.ActiveSlider = null;
        }
    }

    private DispatcherTimer GetSliderToolTipTimer(SliderPointerInteraction interaction)
    {
        return interaction.Kind == SliderInteractionKind.Seek
            ? _seekToolTipHideTimer
            : _volumeToolTipHideTimer;
    }

    private static void ResetSliderToolTipContent(
        SliderPointerInteraction interaction,
        ToolTip toolTip)
    {
        if (interaction.Kind == SliderInteractionKind.Seek)
        {
            toolTip.Content = Loc.Get("Seek");
        }
    }

    private static void CloseSliderToolTip(
        SliderPointerInteraction interaction,
        Slider slider)
    {
        if (slider.ToolTip is ToolTip toolTip)
        {
            toolTip.IsOpen = false;
            ResetSliderToolTipContent(interaction, toolTip);
        }
    }

    private static string FormatVolume(double value)
    {
        return Loc.Get("VolumePercent", (int)Math.Round(Math.Clamp(value, 0, 100)));
    }

    private double GetVolumeTitleValue(Slider slider)
    {
        if (_volumeService.IsAvailable)
        {
            return _volumeService.IsMuted ? 0 : _volumeService.Volume * 100;
        }

        return CompactPill.VolumeSlider.Value > 0 ? CompactPill.VolumeSlider.Value : slider.Value;
    }

    private void OnSnapshotChanged(object? sender, MediaSnapshot snapshot)
    {
        Dispatcher.Invoke(() =>
        {
            var observedAt = DateTimeOffset.Now;
            var mediaKey = CreateTimelineMediaKey(snapshot);
            var stabilizedPosition = _timelineStabilizer.Observe(
                mediaKey,
                snapshot.HasSession,
                snapshot.Position,
                snapshot.Duration,
                snapshot.IsPlaying,
                snapshot.TimelineUpdatedAt,
                snapshot.HasReliableTimelineUpdatedAt,
                observedAt,
                snapshot.PlaybackRate);
            if (snapshot.HasSession
                && snapshot.Duration <= TimeSpan.Zero
                && _timelineStabilizer.Duration > TimeSpan.Zero)
            {
                snapshot = snapshot with
                {
                    Position = stabilizedPosition,
                    Duration = _timelineStabilizer.Duration
                };
            }

            var didRestartPlayback = _timelineStabilizer.LastObservationWasPlaybackRestart;
            var didCorrectBackward = _timelineStabilizer.LastObservationCorrectedBackward;
            _latestRawSnapshot = snapshot;
            _discordRichPresenceService.UpdatePlayback(snapshot, stabilizedPosition, observedAt);

            snapshot = ResolveDisplayedArtwork(snapshot);
            Snapshot = snapshot;
            if (didRestartPlayback)
            {
                ResetLyricsForPlaybackRestart();
            }
            else if (didCorrectBackward)
            {
                _lastLyricsPosition = GetEffectiveLyricPosition(stabilizedPosition);
            }

            ApplySnapshot(snapshot);
        });
    }

    private void ShowNotification(string title, string artist, ImageSource? coverArt, NotificationKind kind = NotificationKind.Track)
    {
        if (!_settingsService.Settings.Behavior.EnableNotifications)
        {
            return;
        }

        var popup = new TrackNotificationWindow(title, artist, coverArt, kind);
        popup.Show();
    }

    private void ApplySnapshot(MediaSnapshot snapshot)
    {
        RefreshDownloadMatches(snapshot);
        // While a track change holds the outgoing cover, a new popup must not
        // show it; the popup picks up the real cover once it settles.
        var notificationArt = IsCoverArtLoadingVeiled ? null : snapshot.CoverArt;
        if (snapshot.HasSession && !string.IsNullOrWhiteSpace(snapshot.Title))
        {
            if (snapshot.Title != _lastNotificationTrackTitle || snapshot.Description != _lastNotificationTrackArtist)
            {
                _lastNotificationTrackTitle = snapshot.Title;
                _lastNotificationTrackArtist = snapshot.Description;
                ShowNotification(snapshot.Title, snapshot.Description, notificationArt);
            }
            else
            {
                // Update any existing notification popups with the latest cover art / tint when they settle
                foreach (var popup in Application.Current.Windows.OfType<TrackNotificationWindow>().ToArray())
                {
                    if (popup.Kind == NotificationKind.Track && popup.TrackTitleText.Text == snapshot.Title &&
                        popup.TrackArtistText.Text == snapshot.Description)
                    {
                        popup.UpdateArtwork(notificationArt);
                    }
                }
            }
        }
        else
        {
            _lastNotificationTrackTitle = string.Empty;
            _lastNotificationTrackArtist = string.Empty;
        }

        TitleText.Text = snapshot.Title;
        ExpandedTitleText.Text = snapshot.Title;
        DescriptionText.Text = snapshot.Description;
        ExpandedDescriptionText.Text = snapshot.Description;

        // Establish the outgoing animated-art shield before replacing the
        // static thumbnails underneath it. WPF presents these retained visuals
        // later, so tearing down the video first leaves a one-frame gap.
        RefreshAnimatedArtworkForSnapshot(snapshot);
        SetImageSourceIfChanged(ArtImage, snapshot.CoverArt);
        SetImageSourceIfChanged(ExpandedArtImage, snapshot.CoverArt);
        var backdropSource = GetArtworkBackdropSource(snapshot.CoverArt);
        SetImageSourceIfChanged(BlurredArtImage, backdropSource);
        SetImageSourceIfChanged(LyricsArtImage, backdropSource);
        SetImageSourceIfChanged(MusicInfoLyricsBackdropImage, backdropSource);
        _lastAppliedCoverArtFingerprint = snapshot.CoverArtFingerprint;
        ReleaseHeldArtworkWhenStaticCoverIsReady(snapshot);
        ArtImage.BeginAnimation(OpacityProperty, null);
        ArtImage.Opacity = 1;
        ArtPlaceholderText.Visibility = snapshot.CoverArt is null ? Visibility.Visible : Visibility.Collapsed;
        UpdateAlbumAction();
        ApplyArtworkTint(snapshot.CoverArt);
        if (_isMusicInfoMode)
        {
            if (!snapshot.HasSession || string.IsNullOrWhiteSpace(snapshot.Title))
            {
                CloseMusicInfoMode(animate: false, restorePreviousMode: false);
            }
            else
            {
                MusicInfoPanel.ShowTrack(snapshot);
            }
        }

        if (_isExpanded && snapshot.CoverArt is null)
        {
            SetExpandedMode(false);
        }

        var canGoFullscreen = snapshot.HasSession && !string.IsNullOrWhiteSpace(snapshot.Title) && snapshot.CoverArt != null;
        FullscreenButton.Visibility = canGoFullscreen ? Visibility.Visible : Visibility.Collapsed;
        CollapseExpandedButton.Tag = canGoFullscreen ? null : "ChromeRightEdge";

        if (_isFullscreen && !canGoFullscreen)
        {
            SetFullscreenMode(false);
        }

        UpdateLyricsButtonVisibility(snapshot);
        _volumeService.SetTargetApp(snapshot.HasSession ? snapshot.SourceApp : null);
        SyncVolumeControls();

        foreach (var pill in PlaybackPills)
        {
            pill.SetPlaybackState(snapshot);
        }

        UpdateTaskbarPlaybackButtons(snapshot);
        var canSeek = snapshot.CanSeek && snapshot.Duration > TimeSpan.Zero;
        foreach (var slider in ProgressSliders)
        {
            SetControlDisabledState(slider, canSeek);
            slider.Maximum = Math.Max(1, snapshot.Duration.TotalSeconds);
        }
        UpdateSyncedLyricLineSeekability(snapshot);

        CompactProgressRow.Visibility = snapshot.HasSession ? Visibility.Visible : Visibility.Collapsed;
        MusicInfoTimelinePanel.Visibility = _isMusicInfoMode && snapshot.HasSession
            ? Visibility.Visible
            : Visibility.Collapsed;
        CompactBurnSlot.Visibility = snapshot.HasSession ? Visibility.Collapsed : Visibility.Visible;
        if (snapshot.HasSession)
        {
            ResetCompactBurnDisc();
        }

        if (_isFullscreen)
        {
            SyncFullscreenPlaybackState();
        }

        RefreshCompactBurnPresentation();
        UpdateLyricPlaybackPresentation(snapshot);
        RefreshLyricsForSnapshot(snapshot);
        RefreshLastFmForSnapshot(snapshot);
        UpdateScrobblingForSnapshot(snapshot);
        UpdateTimelineUi();
    }

    private void HideCompactContentImmediately()
    {
        MediaPanel.BeginAnimation(OpacityProperty, null);
        MediaPanel.Opacity = 0;
        MediaPanel.IsHitTestVisible = false;
        SetCompactPillVisible(false, animate: false);
    }

    private void UpdateLyricsButtonVisibility(MediaSnapshot snapshot)
    {
        var lyricsVisibility = ShouldShowLyricsButton(snapshot) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var pill in PlaybackPills)
        {
            pill.LyricsButton.Visibility = lyricsVisibility;
        }
    }

    private bool ShouldShowLyricsButton(MediaSnapshot snapshot)
    {
        return snapshot.HasSession && Lyrics.Status is LyricsStatus.Loading or LyricsStatus.Synced or LyricsStatus.Plain;
    }

    private static void SetControlDisabledState(Slider element, bool isEnabled)
    {
        element.IsEnabled = isEnabled;
        element.Opacity = isEnabled ? 1.0 : 0.42;
        element.Cursor = isEnabled
            ? System.Windows.Input.Cursors.Hand
            : System.Windows.Input.Cursors.No;
        element.ForceCursor = !isEnabled;
    }

    private static bool IsControlDisabled(object sender)
    {
        return sender is FrameworkElement { IsEnabled: false };
    }

    private static ImageSource GetSiteImageSource(string relativePath)
    {
        return IconImageSource.LoadSiteImage(relativePath);
    }

    private void UpdateTaskbarPlaybackButtons(MediaSnapshot snapshot)
    {
        var state = TaskbarPlaybackPolicy.FromSnapshot(snapshot);
        var theme = TaskbarPlaybackPolicy.DetectTaskbarTheme();
        ApplyTaskbarPlaybackButtonState(TaskbarPreviousButton, state.Previous, theme);
        ApplyTaskbarPlaybackButtonState(TaskbarPlayPauseButton, state.PlayPause, theme);
        ApplyTaskbarPlaybackButtonState(TaskbarNextButton, state.Next, theme);
    }

    private static void ApplyTaskbarPlaybackButtonState(
        ThumbButtonInfo button,
        TaskbarPlaybackButtonState state,
        TaskbarPlaybackTheme theme)
    {
        var visibility = state.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        if (button.Visibility != visibility)
        {
            button.Visibility = visibility;
        }

        if (button.IsEnabled != state.IsEnabled)
        {
            button.IsEnabled = state.IsEnabled;
        }

        if (!string.Equals(button.Description, state.Description, StringComparison.Ordinal))
        {
            button.Description = state.Description;
        }

        var icon = IconImageSource.CreateTaskbarPlaybackIcon(state.Glyph, state.IsEnabled, theme);
        if (!ReferenceEquals(button.ImageSource, icon))
        {
            button.ImageSource = icon;
        }
    }

    private static void SetImageSourceIfChanged(Image image, ImageSource? source)
    {
        if (!ReferenceEquals(image.Source, source))
        {
            image.Source = source;
        }
    }

    private void RoundedSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not FrameworkElement element || e.NewSize.Width <= 0 || e.NewSize.Height <= 0)
        {
            return;
        }

        if (ReferenceEquals(element, MusicInfoLyricsSurface))
        {
            ApplyMusicInfoLyricsSurfaceClip(e.NewSize);
            return;
        }

        if (ReferenceEquals(element, RootCard))
        {
            ApplyRoundedWindowRegion();
            return;
        }

        double radius;
        if (ReferenceEquals(element, PlayerCardBorder))
        {
            radius = _isFullscreen ? 0.0 : 9.0;
        }
        else if (ReferenceEquals(element, PlayerCardSurface)
            || ReferenceEquals(element, ExpandedSurface)
            || ReferenceEquals(element, LyricsSurface))
        {
            radius = _isFullscreen ? 0.0 : 8.0;
        }
        else
        {
            radius = 5.0;
        }

        ApplyRoundedSurfaceClip(element, e.NewSize, radius);

        if (ReferenceEquals(element, LyricsSurface))
        {
            CenterLyricsBackgroundArtwork(e.NewSize);
        }
    }

    private static void ApplyRoundedSurfaceClip(FrameworkElement element, Size size, double radius)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        var clip = new RectangleGeometry(new Rect(0, 0, size.Width, size.Height), radius, radius);
        if (clip.CanFreeze)
        {
            clip.Freeze();
        }

        element.Clip = clip;
    }

    private void ApplyMusicInfoLyricsSurfaceClip(Size size)
    {
        if (_musicInfoLyricsRestingTranslateX < -0.5)
        {
            ApplyRoundedSurfaceClip(MusicInfoLyricsSurface, size, 9);
            return;
        }

        const double radius = 9;
        var width = size.Width;
        var height = size.Height;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(0, 0), isFilled: true, isClosed: true);
            context.LineTo(new Point(width - radius, 0), isStroked: true, isSmoothJoin: false);
            context.ArcTo(
                new Point(width, radius),
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: false,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
            context.LineTo(new Point(width, height - radius), isStroked: true, isSmoothJoin: false);
            context.ArcTo(
                new Point(width - radius, height),
                new Size(radius, radius),
                rotationAngle: 0,
                isLargeArc: false,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
            context.LineTo(new Point(0, height), isStroked: true, isSmoothJoin: false);
        }

        if (geometry.CanFreeze)
        {
            geometry.Freeze();
        }

        MusicInfoLyricsSurface.Clip = geometry;
    }

    private void CenterLyricsBackgroundArtwork(Size surfaceSize)
    {
        var backgroundSize = Math.Max(surfaceSize.Width, surfaceSize.Height);
        LyricsArtImage.Width = backgroundSize;
        LyricsArtImage.Height = backgroundSize;
    }

    private void FullscreenArtGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement element && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 16.0, 16.0);
            if (clip.CanFreeze)
            {
                clip.Freeze();
            }

            element.Clip = clip;
        }
    }

    private void UpdateTimelineUi()
    {
        var playbackPosition = GetCurrentPosition();
        var duration = Snapshot.Duration;
        var position = _seekSliderInteraction.IsPointerDown
            && _seekSliderInteraction.ActiveSlider is { } activeSlider
            ? TimeSpan.FromSeconds(activeSlider.Value)
            : playbackPosition;

        if (!_seekSliderInteraction.IsPointerDown)
        {
            var progressValue = duration > TimeSpan.Zero
                ? Math.Clamp(position.TotalSeconds, 0, Math.Max(1, duration.TotalSeconds))
                : 0;
            foreach (var slider in ProgressSliders)
            {
                SetSliderValueIfChanged(slider, progressValue);
            }
        }

        var elapsedText = FormatTime(position);
        foreach (var textBlock in ElapsedTexts)
        {
            SetTextIfChanged(textBlock, elapsedText);
        }

        var remaining = duration > TimeSpan.Zero ? duration - position : TimeSpan.Zero;
        if (remaining < TimeSpan.Zero)
        {
            remaining = TimeSpan.Zero;
        }

        var remainingText = "-" + FormatTime(remaining);
        foreach (var textBlock in DurationTexts)
        {
            SetTextIfChanged(textBlock, remainingText);
        }

        UpdateSyncedLyricsUi(playbackPosition);

        if (_isMusicInfoLyricsVisible)
        {
            UpdateMusicInfoSyncedLyricsUi(playbackPosition);
        }

        if (_isFullscreen && _isFullscreenLyrics)
        {
            UpdateSyncedLyricsUi(playbackPosition, isFullscreen: true);
        }

        UpdateKaraokeFill();
    }

    private void TimelineCompositionTarget_Rendering(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
        {
            UpdateTimelineUi();
        }
    }

    private void ResetLyricsForPlaybackRestart()
    {
        var initialPosition = GetEffectiveLyricPosition(TimeSpan.Zero);
        _lastLyricsPosition = initialPosition;
        _activeLyricIndex = -1;
        _activeFullscreenLyricIndex = -1;
        _activeMusicInfoLyricIndex = -1;
        _activeLyricWaitIndicatorIndex = -1;
        _activeFullscreenLyricWaitIndicatorIndex = -1;
        _activeMusicInfoLyricWaitIndicatorIndex = -1;
        _isUserBrowsingLyrics = false;
        _isUserBrowsingFullscreenLyrics = false;
        _isUserBrowsingMusicInfoLyrics = false;
        _fullscreenLyricsInactivityTimer.Stop();
        ClearPausedScrollLighting();
        ScrollLyricsToTop();

        if (Lyrics.Status == LyricsStatus.Synced)
        {
            ApplyLyricBlockVisualState(-1);
            ApplyLyricBlockVisualState(-1, isFullscreen: true);
            ApplyMusicInfoLyricBlockVisualState(-1);
            UpdateLyricWaitIndicators(initialPosition);
            UpdateFullscreenLyricWaitIndicators(initialPosition);
            UpdateMusicInfoLyricWaitIndicators(initialPosition);
        }
    }

    private void ScrollLyricsToTop()
    {
        StopLyricsScrollAnimation();
        StopMusicInfoLyricsScrollAnimation();
        _lyricsScrollTarget = 0;
        _fullscreenLyricsScrollTarget = 0;
        _musicInfoLyricsScrollTarget = 0;
        LyricsScrollViewer.ScrollToVerticalOffset(0);
        FullscreenLyricsScrollViewer.ScrollToVerticalOffset(0);
        MusicInfoLyricsScrollViewer.ScrollToVerticalOffset(0);
    }

    private static void SetSliderValueIfChanged(Slider slider, double value)
    {
        if (Math.Abs(slider.Value - value) > 0.001)
        {
            slider.Value = value;
        }
    }

    private static void SetTextIfChanged(TextBlock textBlock, string text)
    {
        if (!string.Equals(textBlock.Text, text, StringComparison.Ordinal))
        {
            textBlock.Text = text;
        }
    }

    private void RefreshLyricsForSnapshot(MediaSnapshot snapshot, bool force = false)
    {
        var key = LyricsService.CreateTrackKey(snapshot);
        if (!force && key == _lyricsTrackKey)
        {
            return;
        }

        _lyricsTrackKey = key;
        LoadLyricOffsetForTrack(key);
        _activeLyricIndex = -1;
        _lastLyricsPosition = GetEffectiveLyricPosition(TimeSpan.Zero);
        _lyricsRefreshCts?.Cancel();
        _lyricsRefreshCts?.Dispose();
        _lyricsRefreshCts = null;

        if (!snapshot.HasSession || string.IsNullOrWhiteSpace(snapshot.Title))
        {
            Lyrics = LyricsResult.Empty;
            RenderLyricsState();
            return;
        }

        Lyrics = LyricsResult.Loading;
        RenderLyricsState();

        var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromSeconds(32));
        _lyricsRefreshCts = cts;
        _ = LoadLyricsAsync(snapshot, key, cts.Token);
    }

    private async Task LoadLyricsAsync(MediaSnapshot snapshot, string key, CancellationToken cancellationToken)
    {
        try
        {
            var lyrics = await _lyricsService.GetLyricsAsync(snapshot, cancellationToken);
            await Dispatcher.InvokeAsync(() =>
            {
                if (_lyricsTrackKey != key || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                Lyrics = lyrics;
                _activeLyricIndex = -1;
                RenderLyricsState();
                UpdateSyncedLyricsUi(GetCurrentPosition());
            });
        }
        catch (OperationCanceledException)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (_lyricsTrackKey != key)
                {
                    return;
                }

                Lyrics = LyricsResult.TimedOut();
                RenderLyricsState();
            });
        }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (_lyricsTrackKey != key || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                Lyrics = LyricsResult.Error(Loc.Get("LyricsUnavailable"), LoadingFailureClassifier.ClassifyException(ex));
                RenderLyricsState();
            });
        }
    }

    private Image[] AnimatedArtOverlays =>
        [ArtVideoImage, ExpandedArtVideoImage, FullscreenArtVideoImage, MusicInfoPanel.AnimatedArtworkOverlay];

    private Image[] FrozenArtOverlays =>
        [ArtFrozenFrameImage, ExpandedArtFrozenFrameImage, FullscreenArtFrozenFrameImage, MusicInfoPanel.FrozenArtworkOverlay];

    private void RefreshAnimatedArtworkForSnapshot(MediaSnapshot snapshot)
    {
        var key = AnimatedArtworkService.CreateArtworkKey(snapshot);
        if (key == _animatedArtworkKey)
        {
            return;
        }

        var generation = ++_animatedArtworkGeneration;
        CancelHeldArtStaticRelease();
        _animatedArtworkKey = key;
        _animatedArtworkCts?.Cancel();
        _animatedArtworkCts?.Dispose();
        _animatedArtworkCts = null;

        // Keep the outgoing MediaPlayer alive on the top artwork layer. A
        // bitmap capture plus Close/Open is not a presentation barrier in WPF:
        // the video surface can disappear one compositor frame before the
        // captured image is visible.
        if (_isAnimatedArtPresented)
        {
            HoldAnimatedArtworkFrame();
        }
        else
        {
            ReleaseActiveAnimatedArtPlayer();
            if (_heldAnimatedArtPlayer is not null)
            {
                RestartFrozenArtHoldTimer();
            }
            else
            {
                ClearAnimatedArtOverlays();
            }
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromSeconds(90));
        _animatedArtworkCts = cts;
        _ = LoadAnimatedArtworkAsync(snapshot, key, generation, cts.Token);
    }

    private async Task LoadAnimatedArtworkAsync(
        MediaSnapshot snapshot,
        string key,
        int generation,
        CancellationToken cancellationToken)
    {
        try
        {
            var file = await _animatedArtworkService.GetAnimatedArtworkAsync(snapshot, cancellationToken);
            await Dispatcher.InvokeAsync(() =>
            {
                if (_animatedArtworkGeneration != generation
                    || _animatedArtworkKey != key
                    || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (file is null)
                {
                    // A cached negative can belong to a provisional artist/album
                    // pair while Windows is still settling the new metadata and
                    // thumbnail. Static-cover readiness or the bounded hold
                    // timeout decides when the outgoing surface may leave.
                    return;
                }

                StartAnimatedArtwork(file, generation);
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Animated artwork is a best-effort enhancement; static art stays visible.
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (_animatedArtworkGeneration == generation
                    && _animatedArtworkKey == key
                    && _heldAnimatedArtPlayer is not null)
                {
                    RestartFrozenArtHoldTimer();
                }
            });
        }
    }

    private void StartAnimatedArtwork(string file, int generation)
    {
        // A resolved animated replacement takes precedence over a pending
        // static swap. Its separate player can preroll under the held frame.
        CancelHeldArtStaticRelease();
        ReleaseActiveAnimatedArtPlayer();
        EnsureAnimatedArtPlayer(generation);
        _animatedArtworkFile = file;
        if (_heldAnimatedArtPlayer is not null)
        {
            RestartFrozenArtHoldTimer();
        }

        _animatedArtPlayer!.Open(new Uri(file));
    }

    private void EnsureAnimatedArtPlayer(int generation)
    {
        if (_animatedArtPlayer is not null)
        {
            return;
        }

        var player = new MediaPlayer { IsMuted = true, Volume = 0, ScrubbingEnabled = true };
        player.MediaOpened += (_, _) => OnAnimatedArtPlayerOpened(player, generation);
        player.MediaEnded += (_, _) => OnAnimatedArtPlayerEnded(player, generation);
        player.MediaFailed += (_, _) => OnAnimatedArtPlayerFailed(player, generation);
        _animatedArtPlayer = player;
        _animatedArtSource = new DrawingImage(new VideoDrawing { Player = player, Rect = new Rect(0, 0, 1, 1) });
    }

    private void OnAnimatedArtPlayerOpened(MediaPlayer player, int generation)
    {
        if (!ReferenceEquals(player, _animatedArtPlayer)
            || generation != _animatedArtworkGeneration
            || _animatedArtworkFile is null
            || _animatedArtSource is null)
        {
            return;
        }

        if (_animatedArtSource.Drawing is VideoDrawing drawing && player.NaturalVideoWidth > 0)
        {
            drawing.Rect = new Rect(0, 0, player.NaturalVideoWidth, player.NaturalVideoHeight);
        }

        // Scrubbing renders the first frame while paused, so the reveal fades in
        // real footage instead of a not-yet-decoded black surface.
        player.Position = TimeSpan.FromMilliseconds(1);
        ScheduleAnimatedArtworkReveal(player, generation);
    }

    private void ScheduleAnimatedArtworkReveal(MediaPlayer player, int generation)
    {
        _animatedArtRevealTimer?.Stop();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(timer, _animatedArtRevealTimer))
            {
                _animatedArtRevealTimer = null;
            }

            RevealAnimatedArtwork(player, generation);
        };
        _animatedArtRevealTimer = timer;
        timer.Start();
    }

    private void RevealAnimatedArtwork(MediaPlayer player, int generation)
    {
        if (!ReferenceEquals(player, _animatedArtPlayer)
            || generation != _animatedArtworkGeneration
            || _animatedArtworkFile is null
            || _animatedArtSource is null)
        {
            return;
        }

        player.Play();
        var heldPlayer = _heldAnimatedArtPlayer;
        foreach (var overlay in AnimatedArtOverlays)
        {
            overlay.Source = _animatedArtSource;
            if (heldPlayer is not null)
            {
                // The held player above covers this source until WPF has
                // presented it on actual composition frames.
                overlay.BeginAnimation(OpacityProperty, null);
                overlay.Opacity = 1;
            }
            else
            {
                AnimateDouble(overlay, OpacityProperty, 1.0, 640);
            }
        }

        ScheduleAnimatedArtworkPresentation(player, heldPlayer, generation);
    }

    private void ScheduleAnimatedArtworkPresentation(
        MediaPlayer player,
        MediaPlayer? heldPlayer,
        int generation)
    {
        CancelAnimatedArtworkPresentation();
        _pendingAnimatedArtPresentationPlayer = player;
        _pendingAnimatedArtPresentationGeneration = generation;
        var remainingFrames = 2;
        TimeSpan? lastRenderingTime = null;
        EventHandler? handler = null;
        handler = (_, eventArgs) =>
        {
            if (eventArgs is RenderingEventArgs renderingArgs)
            {
                if (lastRenderingTime == renderingArgs.RenderingTime)
                {
                    return;
                }

                lastRenderingTime = renderingArgs.RenderingTime;
            }

            if (--remainingFrames > 0)
            {
                return;
            }

            CompositionTarget.Rendering -= handler;
            if (ReferenceEquals(_animatedArtPresentationRenderingHandler, handler))
            {
                _animatedArtPresentationRenderingHandler = null;
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (generation != _animatedArtworkGeneration
                    || !ReferenceEquals(player, _animatedArtPlayer)
                    || !ReferenceEquals(player, _pendingAnimatedArtPresentationPlayer)
                    || generation != _pendingAnimatedArtPresentationGeneration)
                {
                    return;
                }

                _pendingAnimatedArtPresentationPlayer = null;
                _pendingAnimatedArtPresentationGeneration = 0;
                _isAnimatedArtPresented = true;
                if (heldPlayer is not null
                    && ReferenceEquals(heldPlayer, _heldAnimatedArtPlayer))
                {
                    FadeOutFrozenArtOverlays();
                }
            }, DispatcherPriority.Background);
        };
        _animatedArtPresentationRenderingHandler = handler;
        CompositionTarget.Rendering += handler;
    }

    private void CancelAnimatedArtworkPresentation()
    {
        if (_animatedArtPresentationRenderingHandler is not null)
        {
            CompositionTarget.Rendering -= _animatedArtPresentationRenderingHandler;
            _animatedArtPresentationRenderingHandler = null;
        }

        _pendingAnimatedArtPresentationPlayer = null;
        _pendingAnimatedArtPresentationGeneration = 0;
    }

    // Track-change hand-off: pause the outgoing player and keep its live video
    // surface on the top layer. The incoming cover gets a separate MediaPlayer,
    // so no visible surface is ever closed or reused during the swap.
    private void HoldAnimatedArtworkFrame()
    {
        var player = _animatedArtPlayer;
        var source = _animatedArtSource;
        if (!_isAnimatedArtPresented || player is null || source is null)
        {
            ReleaseActiveAnimatedArtPlayer();
            if (_heldAnimatedArtPlayer is not null)
            {
                RestartFrozenArtHoldTimer();
            }
            return;
        }

        _animatedArtRevealTimer?.Stop();
        var previousHeldPlayer = _heldAnimatedArtPlayer;
        foreach (var overlay in FrozenArtOverlays)
        {
            overlay.BeginAnimation(OpacityProperty, null);
            overlay.Source = source;
            overlay.Opacity = 1;
        }

        _heldAnimatedArtPlayer = player;
        _heldAnimatedArtSource = source;
        _heldCoverArtFingerprint = _lastAppliedCoverArtFingerprint;
        _animatedArtPlayer = null;
        _animatedArtSource = null;
        _animatedArtworkFile = null;
        _isAnimatedArtPresented = false;
        player.Pause();

        // The normal video overlays deliberately keep showing this same source
        // underneath the held layer until the destination is ready.
        if (previousHeldPlayer is not null && !ReferenceEquals(previousHeldPlayer, player))
        {
            previousHeldPlayer.Close();
        }

        RestartFrozenArtHoldTimer();
    }

    private void RestartFrozenArtHoldTimer()
    {
        if (_heldAnimatedArtPlayer is not null && _heldAnimatedArtSource is not null)
        {
            // A rapid metadata change or failed incoming player can arrive while
            // the previous fade is in flight. Restore full coverage before
            // extending the hold for the newest generation.
            foreach (var overlay in FrozenArtOverlays)
            {
                overlay.BeginAnimation(OpacityProperty, null);
                overlay.Source = _heldAnimatedArtSource;
                overlay.Opacity = 1;
            }
        }

        _heldArtFadeEpoch++;
        _frozenArtHoldTimer?.Stop();
        var heldPlayer = _heldAnimatedArtPlayer;
        if (heldPlayer is null)
        {
            _frozenArtHoldTimer = null;
            return;
        }

        var timerGeneration = ++_heldArtTimerGeneration;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(timer, _frozenArtHoldTimer))
            {
                _frozenArtHoldTimer = null;
            }

            OnFrozenArtHoldTimeout(heldPlayer, timerGeneration);
        };
        _frozenArtHoldTimer = timer;
        timer.Start();
    }

    private void OnFrozenArtHoldTimeout(MediaPlayer heldPlayer, int timerGeneration)
    {
        if (timerGeneration != _heldArtTimerGeneration
            || !ReferenceEquals(heldPlayer, _heldAnimatedArtPlayer))
        {
            return;
        }

        // Last-resort fallback for a provider that never publishes a distinct
        // thumbnail. The normal path releases as soon as the new cover bytes
        // differ, without making the user wait for this timeout.
        if (_animatedArtPlayer is not null && !_isAnimatedArtPresented)
        {
            ReleaseActiveAnimatedArtPlayer();
            ClearAnimatedArtOverlays();
        }

        ScheduleHeldArtStaticRelease(
            heldPlayer,
            _animatedArtworkGeneration,
            expectedFingerprint: null,
            force: true);
    }

    private void ReleaseHeldArtworkWhenStaticCoverIsReady(MediaSnapshot snapshot)
    {
        var heldPlayer = _heldAnimatedArtPlayer;
        if (heldPlayer is null
            || snapshot.CoverArt is null
            || string.IsNullOrWhiteSpace(snapshot.CoverArtFingerprint)
            || string.IsNullOrWhiteSpace(_heldCoverArtFingerprint)
            || string.Equals(
                snapshot.CoverArtFingerprint,
                _heldCoverArtFingerprint,
                StringComparison.Ordinal))
        {
            CancelHeldArtStaticRelease();
            return;
        }

        ScheduleHeldArtStaticRelease(
            heldPlayer,
            _animatedArtworkGeneration,
            snapshot.CoverArtFingerprint,
            force: false);
    }

    private void ScheduleHeldArtStaticRelease(
        MediaPlayer heldPlayer,
        int generation,
        string? expectedFingerprint,
        bool force)
    {
        CancelHeldArtStaticRelease();
        var releaseGeneration = _heldArtStaticReleaseGeneration;
        var remainingFrames = 2;
        TimeSpan? lastRenderingTime = null;
        EventHandler? handler = null;
        handler = (_, eventArgs) =>
        {
            if (eventArgs is RenderingEventArgs renderingArgs)
            {
                if (lastRenderingTime == renderingArgs.RenderingTime)
                {
                    return;
                }

                lastRenderingTime = renderingArgs.RenderingTime;
            }

            if (--remainingFrames > 0)
            {
                return;
            }

            CompositionTarget.Rendering -= handler;
            if (ReferenceEquals(_heldArtStaticReleaseRenderingHandler, handler))
            {
                _heldArtStaticReleaseRenderingHandler = null;
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (generation != _animatedArtworkGeneration
                    || releaseGeneration != _heldArtStaticReleaseGeneration
                    || !ReferenceEquals(heldPlayer, _heldAnimatedArtPlayer))
                {
                    return;
                }

                if (expectedFingerprint is not null
                    && (!string.Equals(
                            expectedFingerprint,
                            _lastAppliedCoverArtFingerprint,
                            StringComparison.Ordinal)
                        || string.Equals(
                            expectedFingerprint,
                            _heldCoverArtFingerprint,
                            StringComparison.Ordinal)))
                {
                    return;
                }

                if (!force && _animatedArtPlayer is not null)
                {
                    // A cached animated destination is already opening or
                    // crossing its presentation barrier. Keep the known-good
                    // held surface until that player wins or fails.
                    return;
                }

                if (!_isAnimatedArtPresented)
                {
                    ClearAnimatedArtOverlays();
                }

                ReleaseHeldAnimatedArtPlayer(heldPlayer);
            }, DispatcherPriority.Background);
        };
        _heldArtStaticReleaseRenderingHandler = handler;
        CompositionTarget.Rendering += handler;
    }

    private void CancelHeldArtStaticRelease()
    {
        _heldArtStaticReleaseGeneration++;
        if (_heldArtStaticReleaseRenderingHandler is null)
        {
            return;
        }

        CompositionTarget.Rendering -= _heldArtStaticReleaseRenderingHandler;
        _heldArtStaticReleaseRenderingHandler = null;
    }

    // The freshly opened video surface may not have composited a frame yet, so
    // the paused outgoing player stays on top and dissolves only after the new
    // player has been attached and playing underneath it.
    private void FadeOutFrozenArtOverlays()
    {
        FadeOutHeldAnimatedArtwork(beginDelayMilliseconds: 160, durationMilliseconds: 360);
    }

    private void FadeOutHeldAnimatedArtwork(int beginDelayMilliseconds, int durationMilliseconds)
    {
        var heldPlayer = _heldAnimatedArtPlayer;
        if (heldPlayer is null)
        {
            return;
        }

        _frozenArtHoldTimer?.Stop();
        _frozenArtHoldTimer = null;
        _heldArtTimerGeneration++;
        var fadeEpoch = ++_heldArtFadeEpoch;
        var fade = new DoubleAnimation
        {
            To = 0,
            BeginTime = TimeSpan.FromMilliseconds(beginDelayMilliseconds),
            Duration = TimeSpan.FromMilliseconds(durationMilliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) => ReleaseHeldAnimatedArtPlayer(heldPlayer, fadeEpoch);
        foreach (var overlay in FrozenArtOverlays)
        {
            overlay.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        }
    }

    private void ReleaseHeldAnimatedArtPlayer(MediaPlayer expectedPlayer, int? expectedFadeEpoch = null)
    {
        if (!ReferenceEquals(expectedPlayer, _heldAnimatedArtPlayer)
            || expectedFadeEpoch is not null && expectedFadeEpoch != _heldArtFadeEpoch)
        {
            return;
        }

        _heldArtFadeEpoch++;
        _heldArtTimerGeneration++;
        _heldAnimatedArtPlayer = null;
        _heldAnimatedArtSource = null;
        _heldCoverArtFingerprint = string.Empty;
        _frozenArtHoldTimer?.Stop();
        _frozenArtHoldTimer = null;
        CancelHeldArtStaticRelease();
        expectedPlayer.Close();
        foreach (var overlay in FrozenArtOverlays)
        {
            overlay.BeginAnimation(OpacityProperty, null);
            overlay.Source = null;
            overlay.Opacity = 0;
        }
    }

    private void OnAnimatedArtPlayerEnded(MediaPlayer player, int generation)
    {
        if (!ReferenceEquals(player, _animatedArtPlayer)
            || generation != _animatedArtworkGeneration
            || _animatedArtworkFile is null)
        {
            return;
        }

        // The cached file is remuxed into a seekable MP4, so looping is a plain
        // rewind on the warm pipeline.
        player.Position = TimeSpan.Zero;
        player.Play();
    }

    private void OnAnimatedArtPlayerFailed(MediaPlayer player, int generation)
    {
        if (ReferenceEquals(player, _heldAnimatedArtPlayer))
        {
            if (!_isAnimatedArtPresented)
            {
                ClearAnimatedArtOverlays();
            }

            ReleaseHeldAnimatedArtPlayer(player);
            return;
        }

        if (!ReferenceEquals(player, _animatedArtPlayer)
            || generation != _animatedArtworkGeneration)
        {
            return;
        }

        var file = _animatedArtworkFile;
        if (_heldAnimatedArtPlayer is not null)
        {
            // Restore the last known-good surface before the failed incoming
            // player is detached from the layer underneath it.
            RestartFrozenArtHoldTimer();
        }

        ReleaseActiveAnimatedArtPlayer();
        ClearAnimatedArtOverlays();
        ReleaseHeldArtworkWhenStaticCoverIsReady(Snapshot);

        if (file is not null)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
            }
        }
    }

    private void ReleaseActiveAnimatedArtPlayer()
    {
        _animatedArtRevealTimer?.Stop();
        _animatedArtRevealTimer = null;
        CancelAnimatedArtworkPresentation();
        var player = _animatedArtPlayer;
        _animatedArtPlayer = null;
        _animatedArtSource = null;
        _animatedArtworkFile = null;
        _isAnimatedArtPresented = false;
        player?.Close();
    }

    private void ClearAnimatedArtOverlays()
    {
        foreach (var overlay in AnimatedArtOverlays)
        {
            overlay.BeginAnimation(OpacityProperty, null);
            overlay.Source = null;
            overlay.Opacity = 0;
        }
    }

    private void StopAnimatedArtwork()
    {
        _animatedArtRevealTimer?.Stop();
        _animatedArtRevealTimer = null;
        _frozenArtHoldTimer?.Stop();
        _frozenArtHoldTimer = null;
        _heldArtFadeEpoch++;
        _heldArtTimerGeneration++;
        CancelAnimatedArtworkPresentation();
        CancelHeldArtStaticRelease();
        ReleaseActiveAnimatedArtPlayer();
        ClearAnimatedArtOverlays();

        var heldPlayer = _heldAnimatedArtPlayer;
        _heldAnimatedArtPlayer = null;
        _heldAnimatedArtSource = null;
        _heldCoverArtFingerprint = string.Empty;
        heldPlayer?.Close();
        foreach (var overlay in FrozenArtOverlays)
        {
            overlay.BeginAnimation(OpacityProperty, null);
            overlay.Source = null;
            overlay.Opacity = 0;
        }
    }

    private void RenderLyricsState()
    {
        LyricsStackPanel.Children.Clear();
        _lyricBlocks.Clear();
        _lyricVisuals.Clear();
        _lyricWaitIndicators.Clear();
        _lyricsFooterPanel = null;
        _activeLyricIndex = -1;
        _activeLyricWaitIndicatorIndex = -1;
        _isUserBrowsingLyrics = false;
        ClearPausedScrollLighting();
        _lastLyricsPosition = GetEffectiveLyricPosition(TimeSpan.Zero);
        StopLyricsScrollAnimation();
        LyricsScrollViewer.ScrollToVerticalOffset(0);
        SetLyricsMessageIcon(Lyrics);

        RenderFullscreenLyricsState();
        _isMusicInfoLyricsContentDirty = true;
        if (_isMusicInfoLyricsVisible)
        {
            RenderMusicInfoLyricsState();
        }
        else if (MusicInfoLyricsPanel.Visibility != Visibility.Visible)
        {
            ClearMusicInfoLyricsContent();
        }

        var hasLyrics = Lyrics.Status is LyricsStatus.Synced or LyricsStatus.Plain;
        var isLoading = Lyrics.Status == LyricsStatus.Loading;
        UpdateLyricsButtonVisibility(Snapshot);

        if (Lyrics.Status == LyricsStatus.Synced)
        {
            LyricsMessagePanel.Visibility = Visibility.Collapsed;
            RenderSyncedLyrics(
                LyricsStackPanel,
                _lyricBlocks,
                _lyricVisuals,
                _lyricWaitIndicators,
                isFullscreen: false);
            AddLyricsInfoFooter();
            UpdateAllLyricOffsetOverlayVisibility();
            Dispatcher.BeginInvoke(() => UpdateSyncedLyricsUi(GetCurrentPosition()), DispatcherPriority.Loaded);
            if (_isFullscreen && _isFullscreenLyrics)
            {
                Dispatcher.BeginInvoke(() => UpdateSyncedLyricsUi(GetCurrentPosition(), isFullscreen: true), DispatcherPriority.Loaded);
            }
            return;
        }

        UpdateAllLyricOffsetOverlayVisibility();

        if (Lyrics.Status == LyricsStatus.Plain)
        {
            LyricsMessagePanel.Visibility = Visibility.Collapsed;
            RenderPlainLyrics(LyricsStackPanel, _lyricBlocks, isFullscreen: false);
            AddLyricsInfoFooter();
            return;
        }

        LyricsMessagePanel.Visibility = Visibility.Visible;
        LyricsMessageText.Text = Lyrics.Message;

        if (_isLyricsMode && !isLoading)
        {
            SetLyricsMode(false);
        }

        if (_isFullscreen)
        {
            SetFullscreenLyricsVisible(_isFullscreenLyrics && hasLyrics);
        }
    }

    private void RenderMusicInfoLyricsState()
    {
        ClearMusicInfoLyricsContent();
        _isMusicInfoLyricsContentDirty = false;
        MusicInfoLyricsMessageText.Text = Lyrics.Message;

        if (Lyrics.Status == LyricsStatus.Synced)
        {
            MusicInfoLyricsMessagePanel.Visibility = Visibility.Collapsed;
            RenderSyncedMusicInfoLyrics();
            _musicInfoLyricsFooterPanel = AddLyricsInfoFooter(
                MusicInfoLyricsStackPanel,
                isFullscreen: false);
            if (_musicInfoLyricsFooterPanel is not null)
            {
                AddMusicInfoLyricsEndTailSpacer();
            }
            Dispatcher.BeginInvoke(
                () => UpdateMusicInfoSyncedLyricsUi(GetCurrentPosition()),
                DispatcherPriority.Loaded);
            return;
        }

        if (Lyrics.Status == LyricsStatus.Plain)
        {
            MusicInfoLyricsMessagePanel.Visibility = Visibility.Collapsed;
            RenderPlainMusicInfoLyrics();
            _musicInfoLyricsFooterPanel = AddLyricsInfoFooter(
                MusicInfoLyricsStackPanel,
                isFullscreen: false);
            if (_musicInfoLyricsFooterPanel is not null)
            {
                AddMusicInfoLyricsEndTailSpacer();
            }
            return;
        }

        MusicInfoLyricsMessagePanel.Visibility = Visibility.Visible;
        if (_isMusicInfoLyricsVisible && Lyrics.Status != LyricsStatus.Loading)
        {
            SetMusicInfoLyricsVisible(false);
        }
    }

    private void ClearMusicInfoLyricsContent()
    {
        MusicInfoLyricsStackPanel.Children.Clear();
        _musicInfoLyricBlocks.Clear();
        _musicInfoLyricVisuals.Clear();
        _musicInfoLyricWaitIndicators.Clear();
        _musicInfoLyricsFooterPanel = null;
        _activeMusicInfoLyricIndex = -1;
        _activeMusicInfoLyricWaitIndicatorIndex = -1;
        _isUserBrowsingMusicInfoLyrics = false;
        ClearPausedScrollLighting(LyricSurface.MusicInfo);
        StopMusicInfoLyricsScrollAnimation();
        _musicInfoLyricsScrollTarget = 0;
        MusicInfoLyricsScrollViewer.ScrollToVerticalOffset(0);
    }

    private void ResetMusicInfoLyricsPresentationForOpen()
    {
        StopMusicInfoLyricsScrollAnimation();
        _musicInfoLyricsScrollTarget = 0;
        _activeMusicInfoLyricIndex = -1;
        _activeMusicInfoLyricWaitIndicatorIndex = -1;
        _isUserBrowsingMusicInfoLyrics = false;
        ClearPausedScrollLighting(LyricSurface.MusicInfo);
        MusicInfoLyricsScrollViewer.ScrollToVerticalOffset(0);
        if (Lyrics.Status == LyricsStatus.Synced)
        {
            ApplyMusicInfoLyricBlockVisualState(-1);
            UpdateMusicInfoLyricWaitIndicators(GetCurrentPosition());
        }
    }

    private void RenderSyncedMusicInfoLyrics()
    {
        var duetInset = Lyrics.HasSecondaryVocals ? MusicInfoLyricsDuetInset : 0;
        for (var i = 0; i < Lyrics.SyncedLines.Count; i++)
        {
            var line = Lyrics.SyncedLines[i];
            var previousLineTime = i == 0 ? TimeSpan.Zero : Lyrics.SyncedLines[i - 1].Time;
            AddLyricWaitIndicatorIfNeeded(
                i,
                previousLineTime,
                line.Time,
                MusicInfoLyricsStackPanel,
                _musicInfoLyricWaitIndicators,
                isFullscreen: false,
                isSecondaryVocal: line.IsSecondaryVocal);
            var block = AddMusicInfoLyricBlock(
                line.Text,
                15.5,
                0.28,
                new Thickness(0, 8, 0, 8),
                Color.FromRgb(124, 132, 132),
                line,
                duetInset);
            ConfigureSyncedLyricBlock(block, line.Time);
        }
    }

    private void RenderPlainMusicInfoLyrics()
    {
        foreach (var line in Lyrics.PlainLines)
        {
            AddMusicInfoLyricBlock(
                line,
                14.5,
                0.72,
                new Thickness(0, 7, 0, 7),
                Color.FromRgb(221, 226, 226));
        }

        foreach (var block in _musicInfoLyricBlocks)
        {
            block.FontWeight = FontWeights.SemiBold;
        }

        ApplyPlainLyricPlaybackState(
            _musicInfoLyricBlocks,
            isFullscreen: false,
            isDimmed: IsLyricSurfaceDimmed(LyricSurface.MusicInfo),
            animate: false);
    }

    private TextBlock AddMusicInfoLyricBlock(
        string text,
        double fontSize,
        double opacity,
        Thickness margin,
        Color foreground,
        LyricLine? karaokeLine = null,
        double duetOppositeInset = 0)
    {
        return AddHighlightedLyricBlock(
            MusicInfoLyricsStackPanel,
            _musicInfoLyricBlocks,
            _musicInfoLyricVisuals,
            text,
            fontSize,
            opacity,
            margin,
            foreground,
            karaokeLine,
            duetOppositeInset);
    }

    private static readonly LinearGradientBrush LyricHighlightFade = CreateLyricHighlightFade();

    private static LinearGradientBrush CreateLyricHighlightFade()
    {
        var fade = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
            GradientStops =
            {
                new GradientStop(Colors.Transparent, 0),
                new GradientStop(Colors.White, 0.13),
                new GradientStop(Colors.White, 0.87),
                new GradientStop(Colors.Transparent, 1)
            }
        };
        fade.Freeze();
        return fade;
    }

    internal static TextBlock AddHighlightedLyricBlock(
        Panel targetPanel,
        ICollection<TextBlock> blocks,
        ICollection<LyricVisual> visuals,
        string text,
        double fontSize,
        double opacity,
        Thickness margin,
        Color foreground,
        LyricLine? karaokeLine = null,
        double duetOppositeInset = 0)
    {
        // Each lyric view keeps its text insets inside the scroll viewer.
        // Let the highlight span both margins without changing word wrapping.
        var gutters = targetPanel.Margin;
        var row = new Grid
        {
            Margin = new Thickness(-gutters.Left, 0, -gutters.Right, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        static Image CreateHighlightLayer(VerticalAlignment alignment, double? height = null)
        {
            var layer = new Image
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = alignment,
                Source = ActiveLyricHighlightSource,
                Stretch = Stretch.Fill,
                OpacityMask = LyricHighlightFade,
                Opacity = 0,
                SnapsToDevicePixels = height.HasValue,
                IsHitTestVisible = false
            };
            if (height is { } fixedHeight)
            {
                layer.Height = fixedHeight;
            }

            return layer;
        }

        var fillLayer = CreateHighlightLayer(VerticalAlignment.Stretch);
        var topEdgeLayer = CreateHighlightLayer(VerticalAlignment.Top, 1);
        var bottomEdgeLayer = CreateHighlightLayer(VerticalAlignment.Bottom, 1);
        row.Children.Add(fillLayer);
        row.Children.Add(topEdgeLayer);
        row.Children.Add(bottomEdgeLayer);

        TextBlock block;
        KaraokeRow? karaoke = null;
        var contentMargin = new Thickness(gutters.Left, margin.Top, gutters.Right, margin.Bottom);
        if (karaokeLine is not null)
        {
            (var content, block, karaoke) = CreateKaraokeLyricContent(
                karaokeLine,
                fontSize,
                opacity,
                contentMargin,
                foreground,
                duetOppositeInset);
            blocks.Add(block);
            row.Children.Add(content);
        }
        else
        {
            block = AddLyricBlock(row, blocks, text, fontSize, opacity, contentMargin, foreground);
        }

        targetPanel.Children.Add(row);
        visuals.Add(new LyricVisual(
            row,
            fillLayer,
            topEdgeLayer,
            bottomEdgeLayer,
            karaoke));
        return block;
    }

    private void AddMusicInfoLyricsEndTailSpacer()
    {
        MusicInfoLyricsStackPanel.Children.Add(new Border
        {
            Height = MusicInfoLyricsEndTailSpacerHeight,
            IsHitTestVisible = false,
            Opacity = 0
        });
    }

    private void LoadLoadingIconFrames()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Resources", "Images");
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(directory, "Windows 7 Busy_page_*.png").OrderBy(static file => file))
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(file, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            _loadingIconFrames.Add(image);
        }

        if (_loadingIconFrames.Count > 0)
        {
            LyricsLoadingIcon.Source = _loadingIconFrames[0];
            MusicInfoLyricsLoadingIcon.Source = _loadingIconFrames[0];
            FullscreenLyricsLoadingIcon.Source = _loadingIconFrames[0];
        }
    }

    private void SetLyricsMessageIcon(LyricsResult lyrics)
    {
        var isLoading = lyrics.Status == LyricsStatus.Loading && _loadingIconFrames.Count > 0;
        var statusIcon = isLoading ? null : LoadingVeilAssets.GetStatusIcon(lyrics.EffectiveStatusIcon);
        var statusVisibility = statusIcon is not null ? Visibility.Visible : Visibility.Collapsed;

        LyricsLoadingIcon.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        MusicInfoLyricsLoadingIcon.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        FullscreenLyricsLoadingIcon.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;

        if (statusIcon is not null)
        {
            LyricsWarningIcon.Source = statusIcon;
            MusicInfoLyricsWarningIcon.Source = statusIcon;
            FullscreenLyricsWarningIcon.Source = statusIcon;
        }

        LyricsWarningIcon.Visibility = statusVisibility;
        MusicInfoLyricsWarningIcon.Visibility = statusVisibility;
        FullscreenLyricsWarningIcon.Visibility = statusVisibility;

        if (isLoading)
        {
            if (LyricsLoadingIcon.Source is null)
            {
                LyricsLoadingIcon.Source = _loadingIconFrames[0];
            }
            if (FullscreenLyricsLoadingIcon.Source is null)
            {
                FullscreenLyricsLoadingIcon.Source = _loadingIconFrames[0];
            }
            if (MusicInfoLyricsLoadingIcon.Source is null)
            {
                MusicInfoLyricsLoadingIcon.Source = _loadingIconFrames[0];
            }

            if (!_loadingIconTimer.IsEnabled)
            {
                _loadingIconTimer.Start();
            }
        }
        else
        {
            _loadingIconTimer.Stop();
        }
    }

    private void AdvanceLoadingIconFrame()
    {
        if (_loadingIconFrames.Count == 0)
        {
            _loadingIconTimer.Stop();
            return;
        }

        _loadingIconFrameIndex = (_loadingIconFrameIndex + 1) % _loadingIconFrames.Count;
        LyricsLoadingIcon.Source = _loadingIconFrames[_loadingIconFrameIndex];
        MusicInfoLyricsLoadingIcon.Source = _loadingIconFrames[_loadingIconFrameIndex];
        FullscreenLyricsLoadingIcon.Source = _loadingIconFrames[_loadingIconFrameIndex];
    }

    private static TextBlock AddLyricBlock(
        Panel panel,
        ICollection<TextBlock> blocks,
        string text,
        double fontSize,
        double opacity,
        Thickness margin,
        Color foreground)
    {
        var block = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(foreground),
            FontSize = fontSize,
            FontWeight = FontWeights.Bold,
            Margin = margin,
            Opacity = opacity,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

        blocks.Add(block);
        panel.Children.Add(block);
        return block;
    }

    private void AddLyricWaitIndicatorIfNeeded(
        int lineIndex,
        TimeSpan previousLineTime,
        TimeSpan nextLineTime,
        Panel panel,
        ICollection<LyricWaitIndicator> indicators,
        bool isFullscreen,
        bool isSecondaryVocal = false)
    {
        var gap = nextLineTime - previousLineTime;
        if (gap < LyricWaitMinimumGap)
        {
            return;
        }

        var start = lineIndex == 0
            ? TimeSpan.Zero
            : previousLineTime + LyricWaitAfterLineDelay;
        var end = nextLineTime - GetLyricActivationLead();

        if (end <= start || end - start < LyricWaitMinimumDuration)
        {
            return;
        }

        AddLyricWaitIndicator(start, end, lineIndex, panel, indicators, isFullscreen, isSecondaryVocal);
    }

    private void AddLyricWaitIndicator(
        TimeSpan start,
        TimeSpan end,
        int lineIndex,
        Panel targetPanel,
        ICollection<LyricWaitIndicator> indicators,
        bool isFullscreen,
        bool isSecondaryVocal = false)
    {
        var indicatorPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = isSecondaryVocal ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Height = isFullscreen ? 24 : 18,
            Margin = isFullscreen ? new Thickness(0, 22, 0, 22) : new Thickness(0, 16, 0, 12),
            Opacity = isFullscreen ? 0.0 : 0.24,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };

        var dotBrushes = new List<SolidColorBrush>();
        for (var i = 0; i < 3; i++)
        {
            var brush = new SolidColorBrush(Color.FromRgb(94, 101, 101));
            dotBrushes.Add(brush);

            indicatorPanel.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = isFullscreen ? 7.5 : 5.5,
                Height = isFullscreen ? 7.5 : 5.5,
                Margin = new Thickness(i == 0 ? 0 : isFullscreen ? 9 : 7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = brush,
                SnapsToDevicePixels = true
            });
        }

        var indicator = new LyricWaitIndicator(start, end, indicatorPanel, dotBrushes, isFullscreen ? lineIndex : -1);
        SetLyricWaitIndicatorProgress(indicator, 0);
        indicators.Add(indicator);
        targetPanel.Children.Add(indicatorPanel);
    }

    private void UpdateLyricWaitIndicators(TimeSpan position)
    {
        UpdateLyricWaitIndicators(
            _lyricWaitIndicators,
            position,
            ref _activeLyricWaitIndicatorIndex,
            _activeLyricIndex,
            _isUserBrowsingLyrics,
            isFullscreen: false);
    }

    private void UpdateMusicInfoLyricWaitIndicators(TimeSpan position)
    {
        UpdateLyricWaitIndicators(
            _musicInfoLyricWaitIndicators,
            position,
            ref _activeMusicInfoLyricWaitIndicatorIndex,
            _activeMusicInfoLyricIndex,
            _isUserBrowsingMusicInfoLyrics,
            isFullscreen: false);
    }

    private void UpdateLyricWaitIndicators(
        IReadOnlyList<LyricWaitIndicator> indicators,
        TimeSpan position,
        ref int activeWaitIndicatorIndex,
        int activeLyricIndex,
        bool isUserBrowsing,
        bool isFullscreen)
    {
        if (indicators.Count == 0)
        {
            return;
        }

        var activeIndex = -1;
        for (var i = 0; i < indicators.Count; i++)
        {
            var indicator = indicators[i];
            if (position >= indicator.Start && position < indicator.End)
            {
                activeIndex = i;
            }

            SetLyricWaitIndicatorProgress(indicator, GetLyricWaitProgress(indicator, position));
        }

        var changed = activeIndex != activeWaitIndicatorIndex;
        activeWaitIndicatorIndex = activeIndex;

        if (isFullscreen || changed || !IsLoaded)
        {
            for (var i = 0; i < indicators.Count; i++)
            {
                var targetOpacity = isFullscreen
                    ? GetFullscreenWaitIndicatorOpacity(indicators[i], i == activeIndex, activeLyricIndex, isUserBrowsing)
                    : i == activeIndex && !isUserBrowsing
                        ? 1.0
                        : position < indicators[i].Start ? 0.28 : 0.18;
                AnimateDouble(indicators[i].Element, OpacityProperty, targetOpacity, 220);
            }
        }
    }

    private static double GetFullscreenWaitIndicatorOpacity(
        LyricWaitIndicator indicator,
        bool isActive,
        int activeLyricIndex,
        bool isUserBrowsing)
    {
        if (isActive)
        {
            return 1.0;
        }

        if (activeLyricIndex < 0)
        {
            return 0.0;
        }

        if (isUserBrowsing)
        {
            return 0.28;
        }

        if (indicator.LineIndex < activeLyricIndex)
        {
            return 0.0;
        }

        return indicator.LineIndex == activeLyricIndex ? 0.28 : 0.18;
    }

    private static double GetLyricWaitProgress(LyricWaitIndicator indicator, TimeSpan position)
    {
        if (position <= indicator.Start)
        {
            return 0;
        }

        if (position >= indicator.End)
        {
            return 1;
        }

        var duration = (indicator.End - indicator.Start).TotalMilliseconds;
        if (duration <= 0)
        {
            return 1;
        }

        return Math.Clamp((position - indicator.Start).TotalMilliseconds / duration, 0, 1);
    }

    private static void SetLyricWaitIndicatorProgress(LyricWaitIndicator indicator, double progress)
    {
        var dim = Color.FromRgb(94, 101, 101);
        var bright = Color.FromRgb(246, 249, 244);

        for (var i = 0; i < indicator.DotBrushes.Count; i++)
        {
            var dotProgress = Math.Clamp((progress * indicator.DotBrushes.Count) - i, 0, 1);
            dotProgress = dotProgress * dotProgress * (3 - (2 * dotProgress));
            var brush = indicator.DotBrushes[i];
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = Blend(dim, bright, dotProgress);
        }
    }

    private void AddLyricsInfoFooter()
    {
        var panel = AddLyricsInfoFooter(LyricsStackPanel, isFullscreen: false);
        if (panel is null)
        {
            return;
        }

        _lyricsFooterPanel = panel;
        LyricsStackPanel.Children.Add(new Border
        {
            Height = LyricsEndTailSpacerHeight,
            IsHitTestVisible = false,
            Opacity = 0
        });
    }

    private void AddFullscreenLyricsInfoFooter()
    {
        _fullscreenLyricsFooterPanel = AddLyricsInfoFooter(FullscreenLyricsStackPanel, isFullscreen: true);
    }

    private StackPanel? AddLyricsInfoFooter(Panel targetPanel, bool isFullscreen)
    {
        var infoLines = BuildLyricsInfoLines();
        if (infoLines.Count == 0)
        {
            return null;
        }

        var panel = new StackPanel
        {
            Margin = isFullscreen ? new Thickness(0, 24, 0, 24) : new Thickness(0, 22, 0, 24),
            Opacity = 0.84,
            HorizontalAlignment = isFullscreen ? HorizontalAlignment.Left : HorizontalAlignment.Stretch
        };

        var divider = new Border
        {
            Height = 1,
            Margin = new Thickness(0, 0, 0, 12),
            Background = new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF))
        };
        if (isFullscreen)
        {
            divider.Width = 350;
            divider.HorizontalAlignment = HorizontalAlignment.Left;
        }
        panel.Children.Add(divider);

        foreach (var (label, value) in infoLines)
        {
            var block = new TextBlock
            {
                Margin = isFullscreen ? new Thickness(0, 4, 0, 4) : new Thickness(0, 3, 0, 3),
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 228)),
                FontSize = isFullscreen ? 13.5 : 12.6,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Effect = TryFindResource("TextShadow") as System.Windows.Media.Effects.Effect
            };

            block.Inlines.Add(new Run(label + ": ")
            {
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 247))
            });
            block.Inlines.Add(new Run(value));
            panel.Children.Add(block);
        }

        targetPanel.Children.Add(panel);
        return panel;
    }

    private List<(string Label, string Value)> BuildLyricsInfoLines()
    {
        var lines = new List<(string Label, string Value)>();
        var lyricsInfo = Lyrics.TrackInfo;
        var trackName = FirstNonEmpty(lyricsInfo?.TrackName, CurrentLastFmInfo?.TrackName, Snapshot.Title);
        var artistName = FirstNonEmpty(
            lyricsInfo?.ArtistName,
            CurrentLastFmInfo?.ArtistName,
            LastFmMetadataCleaner.CreateQuery(Snapshot).ArtistName,
            Snapshot.Artist);
        var albumName = FirstNonEmpty(lyricsInfo?.AlbumName, Snapshot.Album);
        var duration = lyricsInfo is { Duration: > 0 }
            ? TimeSpan.FromSeconds(lyricsInfo.Duration)
            : Snapshot.Duration;
        var source = FirstNonEmpty(lyricsInfo?.SourceName);

        AddInfoLine(lines, Loc.Get("Song"), trackName);
        AddInfoLine(lines, Loc.Get("Artist"), artistName);
        AddInfoLine(lines, Loc.Get("Album"), albumName);
        if (duration > TimeSpan.Zero)
        {
            AddInfoLine(lines, Loc.Get("Duration"), FormatTime(duration));
        }

        AddInfoLine(lines, Loc.Get("LyricsSource"), source);
        return lines;
    }

    private static void AddInfoLine(List<(string Label, string Value)> lines, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            lines.Add((label, value.Trim()));
        }
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    private void SetPlainLyricStyle(IEnumerable<TextBlock> blocks)
    {
        foreach (var block in blocks)
        {
            block.Foreground = new SolidColorBrush(Color.FromRgb(221, 226, 226));
            block.FontWeight = FontWeights.SemiBold;
            block.Margin = new Thickness(0, 10, 0, 10);
            block.Opacity = 0.72;
        }
    }

    private TimeSpan GetLyricActivationLead()
    {
        return Lyrics.HasWordTiming ? WordTimedLyricActivationLead : LyricActivationLead;
    }

    private void UpdateSyncedLyricsUi(TimeSpan position, bool isFullscreen = false)
    {
        if (Lyrics.Status != LyricsStatus.Synced || Lyrics.SyncedLines.Count == 0)
        {
            return;
        }

        var stabilizedPosition = StabilizeLyricPosition(position);
        if (isFullscreen)
        {
            UpdateFullscreenLyricWaitIndicators(stabilizedPosition);
        }
        else
        {
            UpdateLyricWaitIndicators(stabilizedPosition);
        }

        var activeIndex = FindActiveLyricIndex(Lyrics.SyncedLines, stabilizedPosition + GetLyricActivationLead());

        if (isFullscreen)
        {
            if (activeIndex == _activeFullscreenLyricIndex)
            {
                return;
            }

            _isUserBrowsingFullscreenLyrics = false;
            _fullscreenLyricsInactivityTimer.Stop();
            ClearPausedScrollLighting(LyricSurface.Fullscreen);
            _activeFullscreenLyricIndex = activeIndex;
            ApplyLyricBlockVisualState(activeIndex, isFullscreen: true);

            Dispatcher.BeginInvoke(() => CenterActiveLyric(activeIndex, isFullscreen: true), DispatcherPriority.Loaded);

            return;
        }

        if (activeIndex == _activeLyricIndex)
        {
            return;
        }

        SetActiveLyricIndex(activeIndex);
    }

    private void UpdateMusicInfoSyncedLyricsUi(TimeSpan position)
    {
        if (!_isMusicInfoLyricsVisible
            || Lyrics.Status != LyricsStatus.Synced
            || Lyrics.SyncedLines.Count == 0)
        {
            return;
        }

        var stabilizedPosition = StabilizeLyricPosition(position);
        UpdateMusicInfoLyricWaitIndicators(stabilizedPosition);
        var activeIndex = FindActiveLyricIndex(
            Lyrics.SyncedLines,
            stabilizedPosition + GetLyricActivationLead());
        if (activeIndex == _activeMusicInfoLyricIndex)
        {
            return;
        }

        _activeMusicInfoLyricIndex = activeIndex;
        _isUserBrowsingMusicInfoLyrics = false;
        ClearPausedScrollLighting(LyricSurface.MusicInfo);
        ApplyMusicInfoLyricBlockVisualState(activeIndex);
        Dispatcher.BeginInvoke(
            () => CenterActiveMusicInfoLyric(activeIndex),
            DispatcherPriority.Loaded);
    }

    private TimeSpan StabilizeLyricPosition(TimeSpan position)
    {
        if (position < TimeSpan.Zero)
        {
            position = TimeSpan.Zero;
        }

        position = GetEffectiveLyricPosition(position);

        if (!Snapshot.IsPlaying)
        {
            _lastLyricsPosition = position;
            return position;
        }

        if (position < _lastLyricsPosition)
        {
            var regression = _lastLyricsPosition - position;
            if (regression < LyricRegressionTolerance)
            {
                return _lastLyricsPosition;
            }
        }

        _lastLyricsPosition = position;
        return position;
    }

    private static int FindActiveLyricIndex(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        var low = 0;
        var high = lines.Count - 1;
        var result = -1;

        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (lines[mid].Time <= position)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return result;
    }

    private void SetActiveLyricIndex(int activeIndex)
    {
        _activeLyricIndex = activeIndex;
        _isUserBrowsingLyrics = false;
        ClearPausedScrollLighting(LyricSurface.Regular);
        ApplyLyricBlockVisualState(activeIndex);

        Dispatcher.BeginInvoke(() => CenterActiveLyric(activeIndex), DispatcherPriority.Loaded);
    }

    private void ApplyLyricBlockVisualState(int activeIndex, bool isFullscreen = false, int? milliseconds = null)
    {
        var blocks = isFullscreen ? _fullscreenLyricBlocks : _lyricBlocks;
        var visuals = isFullscreen ? _fullscreenLyricVisuals : _lyricVisuals;
        var isUserBrowsing = isFullscreen ? _isUserBrowsingFullscreenLyrics : _isUserBrowsingLyrics;
        var isDimmed = IsLyricSurfaceDimmed(isFullscreen ? LyricSurface.Fullscreen : LyricSurface.Regular);

        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var distance = activeIndex < 0 ? 4 : Math.Abs(i - activeIndex);
            var isActive = i == activeIndex;
            var targetOpacity = isFullscreen
                ? isActive ? 1.0 : isUserBrowsing || i > activeIndex ? 0.35 : 0.0
                : !isUserBrowsing && i < activeIndex
                    ? 0.0
                    : isActive ? 1.0 : distance == 1 ? 0.48 : distance == 2 ? 0.28 : 0.18;
            var targetColor = isFullscreen
                ? isActive ? Color.FromRgb(255, 255, 255) : Color.FromRgb(180, 185, 185)
                : isActive
                    ? Color.FromRgb(246, 249, 244)
                    : distance == 1
                        ? Color.FromRgb(150, 158, 158)
                        : Color.FromRgb(94, 101, 101);
            (targetOpacity, targetColor) = LyricPlaybackDimming.ApplyToSyncedRow(isDimmed, isActive, targetOpacity, targetColor);

            if (block.Foreground is SolidColorBrush existingBrush && !existingBrush.IsFrozen)
            {
                AnimateBrushColor(existingBrush, targetColor);
            }
            else
            {
                block.Foreground = new SolidColorBrush(targetColor);
            }

            block.FontWeight = isActive ? FontWeights.Bold : FontWeights.SemiBold;
            var duration = milliseconds ?? (isFullscreen && isUserBrowsing ? 150 : 380);
            var hasKaraoke = i < visuals.Count && visuals[i].Karaoke is not null;
            AnimateDouble(block, OpacityProperty, isActive && hasKaraoke ? KaraokeActiveUnsungOpacity : targetOpacity, duration);
            ApplyLyricHighlightVisualState(visuals, i, isActive, isDimmed, milliseconds ?? 220);
            ApplyKaraokeVisualState(visuals, i, isActive, isDimmed, targetOpacity, targetColor, duration);
        }
    }

    private void ApplyMusicInfoLyricBlockVisualState(int activeIndex, int? milliseconds = null)
    {
        var isDimmed = IsLyricSurfaceDimmed(LyricSurface.MusicInfo);
        var shouldHidePreviousFinalLine = !_isUserBrowsingMusicInfoLyrics
            && activeIndex == _musicInfoLyricBlocks.Count - 1;

        for (var i = 0; i < _musicInfoLyricBlocks.Count; i++)
        {
            var block = _musicInfoLyricBlocks[i];
            var distance = activeIndex < 0 ? 4 : Math.Abs(i - activeIndex);
            var isActive = i == activeIndex;
            var targetOpacity = shouldHidePreviousFinalLine && i == activeIndex - 1
                ? 0.0
                : isActive ? 1.0 : distance == 1 ? 0.50 : distance == 2 ? 0.30 : 0.18;
            var targetColor = isActive
                ? Color.FromRgb(246, 249, 244)
                : distance == 1
                    ? Color.FromRgb(150, 158, 158)
                    : Color.FromRgb(94, 101, 101);
            (targetOpacity, targetColor) = LyricPlaybackDimming.ApplyToSyncedRow(isDimmed, isActive, targetOpacity, targetColor);

            if (block.Foreground is SolidColorBrush existingBrush && !existingBrush.IsFrozen)
            {
                AnimateBrushColor(existingBrush, targetColor);
            }
            else
            {
                block.Foreground = new SolidColorBrush(targetColor);
            }

            block.FontWeight = isActive ? FontWeights.Bold : FontWeights.SemiBold;
            var duration = milliseconds ?? (_isUserBrowsingMusicInfoLyrics ? 150 : 320);
            var hasKaraoke = i < _musicInfoLyricVisuals.Count && _musicInfoLyricVisuals[i].Karaoke is not null;
            AnimateDouble(block, OpacityProperty, isActive && hasKaraoke ? KaraokeActiveUnsungOpacity : targetOpacity, duration);
            ApplyLyricHighlightVisualState(_musicInfoLyricVisuals, i, isActive, isDimmed, milliseconds ?? 220);
            ApplyKaraokeVisualState(_musicInfoLyricVisuals, i, isActive, isDimmed, targetOpacity, targetColor, duration);
        }
    }

    private static void ApplyLyricHighlightVisualState(
        IReadOnlyList<LyricVisual> visuals,
        int index,
        bool isActive,
        bool isDimmed,
        int milliseconds)
    {
        if (index < 0 || index >= visuals.Count)
        {
            return;
        }

        var visual = visuals[index];
        var fill = isActive ? LyricPlaybackDimming.ScaleHighlight(isDimmed, 0.42) : 0;
        var edge = isActive ? LyricPlaybackDimming.ScaleHighlight(isDimmed, 0.72) : 0;
        AnimateDouble(visual.FillLayer, OpacityProperty, fill, milliseconds);
        AnimateDouble(visual.TopEdgeLayer, OpacityProperty, edge, milliseconds);
        AnimateDouble(visual.BottomEdgeLayer, OpacityProperty, edge, milliseconds);
    }

    // ───── Paused lyrics ─────

    private enum LyricSurface
    {
        Regular,
        Fullscreen,
        MusicInfo
    }

    private bool _isLyricPlaybackPaused;
    private LyricSurface? _pausedScrollLitSurface;

    private bool IsLyricSurfaceDimmed(LyricSurface surface)
    {
        return LyricPlaybackDimming.ShouldDim(
            _isLyricPlaybackPaused,
            _pausedScrollLitSurface == surface);
    }

    /// <summary>
    /// Keeps a scrolled lyric surface lit while paused and resets the idle timer that dims it back.
    /// Returns true when the surface was dimmed and needs to animate back to play-mode brightness.
    /// </summary>
    private bool WakePausedLyricsForScroll(LyricSurface surface)
    {
        var wasLit = _pausedScrollLitSurface == surface;
        _pausedScrollLitSurface = surface;
        _pausedLyricsScrollTimer.Stop();
        _pausedLyricsScrollTimer.Start();
        return !wasLit;
    }

    private void ClearPausedScrollLighting(LyricSurface? surface = null)
    {
        if (surface is not null && _pausedScrollLitSurface != surface)
        {
            return;
        }

        _pausedScrollLitSurface = null;
        _pausedLyricsScrollTimer.Stop();
    }

    private void ApplyPausedScrollPresentation(LyricSurface surface)
    {
        const int duration = LyricPlaybackDimming.TransitionMilliseconds;
        if (Lyrics.Status == LyricsStatus.Synced)
        {
            switch (surface)
            {
                case LyricSurface.Regular when _lyricBlocks.Count > 0:
                    ApplyLyricBlockVisualState(_activeLyricIndex, milliseconds: duration);
                    break;
                case LyricSurface.Fullscreen when _fullscreenLyricBlocks.Count > 0:
                    ApplyLyricBlockVisualState(_activeFullscreenLyricIndex, isFullscreen: true, milliseconds: duration);
                    break;
                case LyricSurface.MusicInfo when _musicInfoLyricBlocks.Count > 0:
                    ApplyMusicInfoLyricBlockVisualState(_activeMusicInfoLyricIndex, duration);
                    break;
            }

            return;
        }

        if (Lyrics.Status == LyricsStatus.Plain)
        {
            switch (surface)
            {
                case LyricSurface.Regular:
                    ApplyPlainLyricPlaybackState(
                        _lyricBlocks,
                        isFullscreen: false,
                        isDimmed: IsLyricSurfaceDimmed(LyricSurface.Regular),
                        animate: true);
                    break;
                case LyricSurface.Fullscreen:
                    ApplyPlainLyricPlaybackState(
                        _fullscreenLyricBlocks,
                        isFullscreen: true,
                        isDimmed: IsLyricSurfaceDimmed(LyricSurface.Fullscreen),
                        animate: true);
                    break;
                case LyricSurface.MusicInfo:
                    ApplyPlainLyricPlaybackState(
                        _musicInfoLyricBlocks,
                        isFullscreen: false,
                        isDimmed: IsLyricSurfaceDimmed(LyricSurface.MusicInfo),
                        animate: true);
                    break;
            }
        }
    }

    /// <summary>Grays every lyric surface out while the session is paused and restores it on resume.</summary>
    private void UpdateLyricPlaybackPresentation(MediaSnapshot snapshot)
    {
        var isPaused = LyricPlaybackDimming.IsPaused(snapshot);
        if (isPaused == _isLyricPlaybackPaused)
        {
            return;
        }

        _isLyricPlaybackPaused = isPaused;
        ClearPausedScrollLighting();
        if (isPaused)
        {
            _fullscreenLyricsInactivityTimer.Stop();
        }
        else if (_isFullscreen
                 && _isFullscreenLyrics
                 && _isUserBrowsingFullscreenLyrics
                 && Lyrics.Status == LyricsStatus.Synced)
        {
            _fullscreenLyricsInactivityTimer.Stop();
            _fullscreenLyricsInactivityTimer.Start();
        }

        const int duration = LyricPlaybackDimming.TransitionMilliseconds;
        if (Lyrics.Status == LyricsStatus.Synced)
        {
            if (_lyricBlocks.Count > 0)
            {
                ApplyLyricBlockVisualState(_activeLyricIndex, milliseconds: duration);
            }

            if (_fullscreenLyricBlocks.Count > 0)
            {
                ApplyLyricBlockVisualState(_activeFullscreenLyricIndex, isFullscreen: true, milliseconds: duration);
            }

            if (_musicInfoLyricBlocks.Count > 0)
            {
                ApplyMusicInfoLyricBlockVisualState(_activeMusicInfoLyricIndex, duration);
            }

            return;
        }

        if (Lyrics.Status == LyricsStatus.Plain)
        {
            ApplyPlainLyricPlaybackState(_lyricBlocks, isFullscreen: false, isDimmed: isPaused, animate: true);
            ApplyPlainLyricPlaybackState(_fullscreenLyricBlocks, isFullscreen: true, isDimmed: isPaused, animate: true);
            ApplyPlainLyricPlaybackState(_musicInfoLyricBlocks, isFullscreen: false, isDimmed: isPaused, animate: true);
        }
    }

    private void ApplyPlainLyricPlaybackState(
        IEnumerable<TextBlock> blocks,
        bool isFullscreen,
        bool isDimmed,
        bool animate)
    {
        // The playing values match RenderPlainLyrics, SetPlainLyricStyle and RenderPlainMusicInfoLyrics.
        var (opacity, color) = LyricPlaybackDimming.ApplyToPlainLyrics(
            isDimmed,
            isFullscreen ? 0.70 : 0.72,
            isFullscreen ? Color.FromRgb(150, 158, 158) : Color.FromRgb(221, 226, 226));
        foreach (var block in blocks)
        {
            if (!animate)
            {
                block.BeginAnimation(OpacityProperty, null);
                block.Opacity = opacity;
                block.Foreground = new SolidColorBrush(color);
                continue;
            }

            AnimateDouble(block, OpacityProperty, opacity, LyricPlaybackDimming.TransitionMilliseconds);
            if (block.Foreground is SolidColorBrush brush && !brush.IsFrozen)
            {
                AnimateBrushColor(brush, color);
            }
            else
            {
                block.Foreground = new SolidColorBrush(color);
            }
        }
    }

    private void CenterActiveLyric(int activeIndex, bool isFullscreen = false)
    {
        var blocks = isFullscreen ? _fullscreenLyricBlocks : _lyricBlocks;
        var visuals = isFullscreen ? _fullscreenLyricVisuals : _lyricVisuals;
        var scrollViewer = isFullscreen ? FullscreenLyricsScrollViewer : LyricsScrollViewer;
        if (scrollViewer.ViewportHeight <= 1)
        {
            return;
        }

        if (activeIndex < 0)
        {
            AnimateLyricsScrollTo(0, isFullscreen);
            return;
        }

        if (activeIndex >= blocks.Count)
        {
            return;
        }

        FrameworkElement element = activeIndex < visuals.Count
            ? visuals[activeIndex].Row
            : blocks[activeIndex];
        CenterLyricsElement(element, isFullscreen);
    }

    private void CenterLyricsElement(FrameworkElement element, bool isFullscreen = false)
    {
        var scrollViewer = isFullscreen ? FullscreenLyricsScrollViewer : LyricsScrollViewer;
        var stackPanel = isFullscreen ? FullscreenLyricsStackPanel : LyricsStackPanel;
        if (scrollViewer.ViewportHeight <= 1)
        {
            return;
        }

        try
        {
            var artCenterY = isFullscreen ? GetCurrentArtCenterY() : 0;
            stackPanel.UpdateLayout();
            var elementTop = element.TransformToVisual(stackPanel).Transform(new Point(0, 0)).Y;
            var elementExtent = element.ActualHeight;
            var max = GetLyricsScrollMaxOffset(isFullscreen);
            var target = isFullscreen
                ? elementTop + (elementExtent * 0.5) - artCenterY
                : LyricsStackVerticalPadding + elementTop + (elementExtent * 0.5) - (scrollViewer.ViewportHeight * 0.43);
            if (!isFullscreen)
            {
                var maximumOffsetForTopInset =
                    LyricsStackPanel.Margin.Top + elementTop - LyricsActiveRowTopInset;
                target = Math.Min(target, maximumOffsetForTopInset);
            }
            AnimateLyricsScrollTo(Math.Clamp(target, 0, max), isFullscreen);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void CenterActiveMusicInfoLyric(int activeIndex)
    {
        if (!_isMusicInfoLyricsVisible || MusicInfoLyricsScrollViewer.ViewportHeight <= 1)
        {
            return;
        }

        if (activeIndex < 0)
        {
            AnimateMusicInfoLyricsScrollTo(0);
            return;
        }

        if (activeIndex >= _musicInfoLyricBlocks.Count)
        {
            return;
        }

        try
        {
            MusicInfoLyricsStackPanel.UpdateLayout();
            FrameworkElement element = activeIndex < _musicInfoLyricVisuals.Count
                ? _musicInfoLyricVisuals[activeIndex].Row
                : _musicInfoLyricBlocks[activeIndex];
            var elementTop = element
                .TransformToVisual(MusicInfoLyricsStackPanel)
                .Transform(new Point(0, 0))
                .Y;
            var target = activeIndex == _musicInfoLyricBlocks.Count - 1
                ? MusicInfoLyricsStackTopPadding + elementTop - 12
                : MusicInfoLyricsStackTopPadding
                    + elementTop
                    + (element.ActualHeight * 0.5)
                    - (MusicInfoLyricsScrollViewer.ViewportHeight * 0.47);
            AnimateMusicInfoLyricsScrollTo(
                Math.Clamp(target, 0, GetMusicInfoLyricsScrollMaxOffset()));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void MusicInfoLyricsViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Lyrics.Status is not (LyricsStatus.Synced or LyricsStatus.Plain)
            || _musicInfoLyricBlocks.Count == 0)
        {
            return;
        }

        e.Handled = true;
        StopMusicInfoLyricsScrollAnimation();
        var wasBrowsing = _isUserBrowsingMusicInfoLyrics;
        _isUserBrowsingMusicInfoLyrics = true;
        var wokeFromPause = _isLyricPlaybackPaused && WakePausedLyricsForScroll(LyricSurface.MusicInfo);
        if (Lyrics.Status == LyricsStatus.Synced)
        {
            if (!wasBrowsing || wokeFromPause)
            {
                ApplyMusicInfoLyricBlockVisualState(
                    _activeMusicInfoLyricIndex,
                    wokeFromPause ? LyricPlaybackDimming.TransitionMilliseconds : null);
            }
        }
        else if (Lyrics.Status == LyricsStatus.Plain && wokeFromPause)
        {
            ApplyPlainLyricPlaybackState(
                _musicInfoLyricBlocks,
                isFullscreen: false,
                isDimmed: false,
                animate: true);
        }

        var target = MusicInfoLyricsScrollViewer.VerticalOffset + (e.Delta > 0 ? -42 : 42);
        MusicInfoLyricsScrollViewer.ScrollToVerticalOffset(
            Math.Clamp(target, 0, GetMusicInfoLyricsScrollMaxOffset()));
    }

    private void LyricsViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        BrowseLyrics(e, isFullscreen: false);
    }

    private void BrowseLyrics(MouseWheelEventArgs e, bool isFullscreen)
    {
        var blocks = isFullscreen ? _fullscreenLyricBlocks : _lyricBlocks;
        if (Lyrics.Status is not (LyricsStatus.Synced or LyricsStatus.Plain) || blocks.Count == 0)
        {
            return;
        }

        e.Handled = true;
        StopLyricsScrollAnimation();

        if (isFullscreen)
        {
            if (Lyrics.Status == LyricsStatus.Synced)
            {
                var wasBrowsing = _isUserBrowsingFullscreenLyrics;
                _isUserBrowsingFullscreenLyrics = true;
                if (_isLyricPlaybackPaused)
                {
                    _fullscreenLyricsInactivityTimer.Stop();
                    var wokeFromPause = WakePausedLyricsForScroll(LyricSurface.Fullscreen);
                    if (!wasBrowsing || wokeFromPause)
                    {
                        ApplyLyricBlockVisualState(
                            _activeFullscreenLyricIndex,
                            isFullscreen: true,
                            milliseconds: wokeFromPause ? LyricPlaybackDimming.TransitionMilliseconds : null);
                    }
                }
                else
                {
                    _fullscreenLyricsInactivityTimer.Stop();
                    _fullscreenLyricsInactivityTimer.Start();
                    if (!wasBrowsing)
                    {
                        ApplyLyricBlockVisualState(_activeFullscreenLyricIndex, isFullscreen: true);
                    }
                }
            }
            else if (Lyrics.Status == LyricsStatus.Plain && _isLyricPlaybackPaused
                     && WakePausedLyricsForScroll(LyricSurface.Fullscreen))
            {
                ApplyPlainLyricPlaybackState(
                    _fullscreenLyricBlocks,
                    isFullscreen: true,
                    isDimmed: false,
                    animate: true);
            }
        }
        else
        {
            var wasBrowsing = _isUserBrowsingLyrics;
            _isUserBrowsingLyrics = true;
            var wokeFromPause = _isLyricPlaybackPaused && WakePausedLyricsForScroll(LyricSurface.Regular);
            if (Lyrics.Status == LyricsStatus.Synced)
            {
                if (!wasBrowsing || wokeFromPause)
                {
                    ApplyLyricBlockVisualState(
                        _activeLyricIndex,
                        milliseconds: wokeFromPause ? LyricPlaybackDimming.TransitionMilliseconds : null);
                }
            }
            else if (Lyrics.Status == LyricsStatus.Plain && wokeFromPause)
            {
                ApplyPlainLyricPlaybackState(
                    _lyricBlocks,
                    isFullscreen: false,
                    isDimmed: false,
                    animate: true);
            }
        }

        var scrollViewer = isFullscreen ? FullscreenLyricsScrollViewer : LyricsScrollViewer;
        var step = isFullscreen ? 60 : 42;
        var target = scrollViewer.VerticalOffset + (e.Delta > 0 ? -step : step);
        scrollViewer.ScrollToVerticalOffset(Math.Clamp(target, 0, GetLyricsScrollMaxOffset(isFullscreen)));
    }

    private void AnimateLyricsScrollTo(double target, bool isFullscreen = false)
    {
        if (isFullscreen)
        {
            _fullscreenLyricsScrollTarget = Math.Clamp(target, 0, GetLyricsScrollMaxOffset(isFullscreen: true));
        }
        else
        {
            _lyricsScrollTarget = Math.Clamp(target, 0, GetLyricsScrollMaxOffset());
        }

        if (!_isLyricsScrollAnimating)
        {
            StartLyricsScrollAnimation();
        }
    }

    private void StartLyricsScrollAnimation()
    {
        if (_isLyricsScrollAnimating)
        {
            return;
        }

        _isLyricsScrollAnimating = true;
        CompositionTarget.Rendering += LyricsScrollCompositionTarget_Rendering;
    }

    private void StopLyricsScrollAnimation()
    {
        if (!_isLyricsScrollAnimating)
        {
            return;
        }

        _isLyricsScrollAnimating = false;
        CompositionTarget.Rendering -= LyricsScrollCompositionTarget_Rendering;
    }

    private void LyricsScrollCompositionTarget_Rendering(object? sender, EventArgs e)
    {
        UpdateLyricsScrollAnimation();
    }

    private void UpdateLyricsScrollAnimation()
    {
        if (!_isFullscreen)
        {
            var current = LyricsScrollViewer.VerticalOffset;
            _lyricsScrollTarget = Math.Clamp(_lyricsScrollTarget, 0, GetLyricsScrollMaxOffset());
            var remaining = _lyricsScrollTarget - current;

            if (Math.Abs(remaining) < 0.3)
            {
                LyricsScrollViewer.ScrollToVerticalOffset(_lyricsScrollTarget);
                StopLyricsScrollAnimation();
                return;
            }

            var newOffset = current + remaining * 0.12;
            LyricsScrollViewer.ScrollToVerticalOffset(newOffset);
        }
        else
        {
            var current = FullscreenLyricsScrollViewer.VerticalOffset;
            _fullscreenLyricsScrollTarget = Math.Clamp(_fullscreenLyricsScrollTarget, 0, GetLyricsScrollMaxOffset(isFullscreen: true));
            var remaining = _fullscreenLyricsScrollTarget - current;

            if (Math.Abs(remaining) < 0.3)
            {
                FullscreenLyricsScrollViewer.ScrollToVerticalOffset(_fullscreenLyricsScrollTarget);
                StopLyricsScrollAnimation();
                return;
            }

            var newOffset = current + remaining * 0.12;
            FullscreenLyricsScrollViewer.ScrollToVerticalOffset(newOffset);
        }
    }

    private double GetLyricsScrollMaxOffset(bool isFullscreen = false)
    {
        var scrollViewer = isFullscreen ? FullscreenLyricsScrollViewer : LyricsScrollViewer;
        var stackPanel = isFullscreen ? FullscreenLyricsStackPanel : LyricsStackPanel;
        var footerPanel = isFullscreen ? _fullscreenLyricsFooterPanel : _lyricsFooterPanel;
        var max = Math.Max(0, scrollViewer.ExtentHeight - scrollViewer.ViewportHeight);
        if (footerPanel is null || scrollViewer.ViewportHeight <= 1)
        {
            return max;
        }

        try
        {
            var topOffset = isFullscreen ? GetCurrentArtCenterY() : 12;
            stackPanel.UpdateLayout();
            var footerTop = footerPanel.TransformToAncestor(stackPanel).Transform(new Point(0, 0)).Y;
            return Math.Clamp(footerTop - topOffset, 0, max);
        }
        catch (InvalidOperationException)
        {
            return max;
        }
    }

    private void AnimateMusicInfoLyricsScrollTo(double target)
    {
        _musicInfoLyricsScrollTarget = Math.Clamp(target, 0, GetMusicInfoLyricsScrollMaxOffset());
        if (_isMusicInfoLyricsScrollAnimating)
        {
            return;
        }

        _isMusicInfoLyricsScrollAnimating = true;
        CompositionTarget.Rendering += MusicInfoLyricsScrollCompositionTarget_Rendering;
    }

    private void StopMusicInfoLyricsScrollAnimation()
    {
        if (!_isMusicInfoLyricsScrollAnimating)
        {
            return;
        }

        _isMusicInfoLyricsScrollAnimating = false;
        CompositionTarget.Rendering -= MusicInfoLyricsScrollCompositionTarget_Rendering;
    }

    private void MusicInfoLyricsScrollCompositionTarget_Rendering(object? sender, EventArgs e)
    {
        if (!_isMusicInfoLyricsVisible)
        {
            StopMusicInfoLyricsScrollAnimation();
            return;
        }

        var current = MusicInfoLyricsScrollViewer.VerticalOffset;
        _musicInfoLyricsScrollTarget = Math.Clamp(
            _musicInfoLyricsScrollTarget,
            0,
            GetMusicInfoLyricsScrollMaxOffset());
        var remaining = _musicInfoLyricsScrollTarget - current;
        if (Math.Abs(remaining) < 0.3)
        {
            MusicInfoLyricsScrollViewer.ScrollToVerticalOffset(_musicInfoLyricsScrollTarget);
            StopMusicInfoLyricsScrollAnimation();
            return;
        }

        MusicInfoLyricsScrollViewer.ScrollToVerticalOffset(current + remaining * 0.14);
    }

    private double GetMusicInfoLyricsScrollMaxOffset()
    {
        var max = Math.Max(
            0,
            MusicInfoLyricsScrollViewer.ExtentHeight - MusicInfoLyricsScrollViewer.ViewportHeight);
        if (_musicInfoLyricsFooterPanel is null || MusicInfoLyricsScrollViewer.ViewportHeight <= 1)
        {
            return max;
        }

        try
        {
            MusicInfoLyricsStackPanel.UpdateLayout();
            var footerTop = _musicInfoLyricsFooterPanel
                .TransformToAncestor(MusicInfoLyricsStackPanel)
                .Transform(new Point(0, 0))
                .Y;
            return Math.Clamp(footerTop - 12, 0, max);
        }
        catch (InvalidOperationException)
        {
            return max;
        }
    }

    private double GetCurrentArtCenterY()
    {
        try
        {
            if (FullscreenLyricsScrollViewer.IsLoaded && FullscreenLyricsScrollViewer.ViewportHeight > 1)
            {
                // Scrolling tracks the settled layout, independent of the cover's render transform.
                var artCenterPoint = FullscreenInfoStack.TransformToVisual(FullscreenLyricsScrollViewer)
                    .Transform(new Point(FullscreenArtBorder.ActualWidth * 0.5, FullscreenArtBorder.ActualHeight * 0.5));
                var artCenterY = artCenterPoint.Y;

                if (_fullscreenLyricsTopSpacer != null && Math.Abs(_fullscreenLyricsTopSpacer.Height - artCenterY) > 0.1)
                {
                    _fullscreenLyricsTopSpacer.Height = artCenterY;
                }
                if (_fullscreenLyricsBottomSpacer != null && Math.Abs(_fullscreenLyricsBottomSpacer.Height - artCenterY) > 0.1)
                {
                    _fullscreenLyricsBottomSpacer.Height = artCenterY;
                }

                return artCenterY;
            }
        }
        catch (InvalidOperationException)
        {
        }
        return 430.0;
    }

    private static void AnimateDouble(DependencyObject target, DependencyProperty property, double value, int milliseconds)
    {
        var animation = new DoubleAnimation
        {
            To = value,
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        if (target is UIElement element)
        {
            element.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
        }
        else if (target is Animatable animatable)
        {
            animatable.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
        }
    }

    private void UpdateAlbumAction()
    {
        AlbumArtSurface.ToolTip = _isMusicInfoMode ? null
            : _isLyricsMode ? Loc.Get("Back")
            : Snapshot.CoverArt is not null ? Loc.Get("Expand") : null;
        AlbumArtSurface.Cursor = AlbumArtSurface.ToolTip is null ? Cursors.Arrow : Cursors.Hand;
    }

    private void SetLyricsHeaderAction(bool showingLyrics)
    {
        CompactPill.LyricsButton.ToolTip = showingLyrics ? Loc.Get("HideLyrics") : Loc.Get("Lyrics");
        AlbumActionGlyph.Data = Geometry.Parse(showingLyrics
            ? "M 9,1 L 2,8 L 9,15 M 3,8 L 16,8"
            : "M 1,6 L 1,1 L 6,1 M 1,1 L 7,7 M 14,9 L 14,14 L 9,14 M 14,14 L 8,8");
        UpdateAlbumAction();
    }

    private void AlbumArt_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_isMusicInfoMode || (!_isLyricsMode && Snapshot.CoverArt is null))
        {
            return;
        }

        AnimateElementOpacity(AlbumExpandHint, 1, 130);
    }

    private void AlbumArt_MouseLeave(object sender, MouseEventArgs e)
    {
        AnimateElementOpacity(AlbumExpandHint, 0, 130);
    }

    private void AlbumArt_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void AlbumArt_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_isMusicInfoMode)
        {
            CloseMusicInfoMode();
            return;
        }

        if (_isLyricsMode)
        {
            SetLyricsMode(false);
        }
        else if (Snapshot.CoverArt is not null)
        {
            SetExpandedMode(true);
        }
    }

    private void CollapseExpandedButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isMusicInfoMode)
        {
            CloseMusicInfoMode();
            return;
        }

        SetExpandedMode(false);
    }

    private void Window_Activated(object sender, EventArgs e)
    {
        KeepMusicInfoChromeVisible();
        if (_isExpanded)
        {
            SetExpandedInfoVisible(true);
        }
    }

    private bool UsesFloatingControls => !_isExpanded && !_isFullscreen && !_isMusicInfoMode;

    private bool UseCompactSideActionButtons => _settingsService.Settings.Appearance.CompactSideActionButtons;

    private double CurrentCompactWidth => UseCompactSideActionButtons ? CompactSideWidth : CompactWidth;

    private double CurrentCompactHeight => UseCompactSideActionButtons ? CompactSideHeight : CompactHeight;

    private bool ShouldKeepCompactHoverControlsOpen()
    {
        return IsMouseOver
            || _isCompactContextMenuOpen
            || _seekSliderInteraction.IsPointerDown
            || _volumeSliderInteraction.IsPointerDown
            || _isBurnDiscPointerDown
            || _isBurnDiscDragging;
    }

    private void CancelCompactHoverLeaveTimer()
    {
        _compactHoverLeaveTimer.Stop();
    }

    private void ScheduleCompactHoverLeave()
    {
        _compactHoverLeaveTimer.Stop();
        _compactHoverLeaveTimer.Start();
    }

    private void SetChromeButtonStyle(bool useFloatingStyle)
    {
        var styleKey = useFloatingStyle ? "FloatingChromeButtonStyle" : "ChromeButtonStyle";
        if (TryFindResource(styleKey) is not Style style)
        {
            return;
        }

        CloseButton.Style = style;
        MinimizeButton.Style = style;
        TopmostButton.Style = style;
        FullscreenButton.Style = style;
    }

    private void SetCompactChromeButtonsVisible(bool visible, bool animate = true)
    {
        var generation = ++_compactChromeFadeGeneration;
        if (visible)
        {
            ChromeButtons.Visibility = Visibility.Visible;
            ChromeButtons.IsHitTestVisible = true;
            if (!animate || !IsLoaded)
            {
                ChromeButtons.BeginAnimation(OpacityProperty, null);
                ChromeButtons.Opacity = 1;
                return;
            }

            AnimateElementOpacity(ChromeButtons, 1, 150);
            return;
        }

        ChromeButtons.IsHitTestVisible = false;
        if (!animate || !IsLoaded)
        {
            ChromeButtons.BeginAnimation(OpacityProperty, null);
            ChromeButtons.Opacity = 0;
            ChromeButtons.Visibility = Visibility.Collapsed;
            return;
        }

        var fade = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) =>
        {
            if (generation == _compactChromeFadeGeneration
                && UsesFloatingControls
                && !ShouldKeepCompactHoverControlsOpen())
            {
                ChromeButtons.Visibility = Visibility.Collapsed;
            }
        };
        ChromeButtons.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void SetCompactPillVisible(bool visible, bool animate = true)
    {
        var generation = ++_compactPillAnimationGeneration;
        _isCompactPillVisible = visible;
        if (visible)
        {
            ActionBar.Visibility = Visibility.Visible;
            ActionBar.IsHitTestVisible = true;
            ActionBar.BeginAnimation(OpacityProperty, null);
            ActionBar.Opacity = 1;
            if (!animate || !IsLoaded)
            {
                CompactPillSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
                CompactPillSlideTransform.Y = 0;
                CompactPill.BeginAnimation(OpacityProperty, null);
                CompactPill.Opacity = 1;
                return;
            }

            CompactPillSlideTransform.BeginAnimation(
                TranslateTransform.YProperty,
                new DoubleAnimation
                {
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(200),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                },
                HandoffBehavior.SnapshotAndReplace);
            AnimateElementOpacity(CompactPill, 1, 160);
            return;
        }

        ActionBar.IsHitTestVisible = false;
        if (!animate || !IsLoaded)
        {
            CompactPillSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
            CompactPillSlideTransform.Y = CompactPillHiddenOffsetY;
            CompactPill.BeginAnimation(OpacityProperty, null);
            CompactPill.Opacity = 0;
            ActionBar.Visibility = Visibility.Collapsed;
            return;
        }

        var slideUp = new DoubleAnimation
        {
            To = CompactPillHiddenOffsetY,
            Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        slideUp.Completed += (_, _) =>
        {
            if (generation == _compactPillAnimationGeneration
                && UsesFloatingControls
                && !_isCompactPillVisible)
            {
                ActionBar.Visibility = Visibility.Collapsed;
            }
        };
        CompactPillSlideTransform.BeginAnimation(
            TranslateTransform.YProperty,
            slideUp,
            HandoffBehavior.SnapshotAndReplace);
        CompactPill.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(150),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            },
            HandoffBehavior.SnapshotAndReplace);
    }

    private void SetCompactHoverControlsVisible(bool visible, bool animate)
    {
        SetCompactChromeButtonsVisible(visible, animate);
        SetCompactPillVisible(visible, animate);
    }

    private void UpdateCompactBurnSlotPlacement()
    {
        var left = _isSideRailActive ? 92 + CompactSideRailWidth : 92;
        var top = _isSideRailActive ? 90 - CompactTitleRowHeight : 90;
        CompactBurnSlot.Margin = new Thickness(left, top, 0, 0);
    }

    private void SetChromeStackOrientation(bool useSideRails)
    {
        if (useSideRails)
        {
            LeftChromeStack.Orientation = Orientation.Vertical;
            LeftChromeStack.HorizontalAlignment = HorizontalAlignment.Left;
            LeftChromeStack.VerticalAlignment = VerticalAlignment.Center;
            LeftChromeStack.Width = CompactSideRailWidth;
            RightChromeStack.Orientation = Orientation.Vertical;
            RightChromeStack.HorizontalAlignment = HorizontalAlignment.Right;
            RightChromeStack.VerticalAlignment = VerticalAlignment.Center;
            RightChromeStack.Width = CompactSideRailWidth;
            var verticalButtonMargin = new Thickness(0, 3, 0, 3);
            CloseButton.Margin = verticalButtonMargin;
            MinimizeButton.Margin = verticalButtonMargin;
            TopmostButton.Margin = verticalButtonMargin;
            FullscreenButton.Margin = verticalButtonMargin;
            return;
        }

        LeftChromeStack.Orientation = Orientation.Horizontal;
        LeftChromeStack.HorizontalAlignment = HorizontalAlignment.Left;
        LeftChromeStack.VerticalAlignment = VerticalAlignment.Stretch;
        LeftChromeStack.Width = double.NaN;
        RightChromeStack.Orientation = Orientation.Horizontal;
        RightChromeStack.HorizontalAlignment = HorizontalAlignment.Right;
        RightChromeStack.VerticalAlignment = VerticalAlignment.Stretch;
        RightChromeStack.Width = double.NaN;
        var defaultMargin = new Thickness(0);
        CloseButton.Margin = defaultMargin;
        MinimizeButton.Margin = defaultMargin;
        TopmostButton.Margin = defaultMargin;
        FullscreenButton.Margin = defaultMargin;
    }

    private void ApplyCompactChromeLayout(bool isCompact, bool deferHover = false)
    {
        GlassSurface.ClearValue(HeightProperty);
        GlassSurface.ClearValue(VerticalAlignmentProperty);
        if (isCompact)
        {
            var useSideRails = UseCompactSideActionButtons;
            _isSideRailActive = useSideRails;
            CompactLeftRailColumn.Width = new GridLength(useSideRails ? CompactSideRailWidth : 0);
            CompactRightRailColumn.Width = new GridLength(useSideRails ? CompactSideRailWidth : 0);
            CompactTitleRow.Height = new GridLength(useSideRails ? 0 : CompactTitleRowHeight);
            CompactMediaRow.Height = new GridLength(CompactMediaRowHeight);
            Grid.SetRow(PlayerCardBorder, 1);
            Grid.SetRowSpan(PlayerCardBorder, 1);
            if (useSideRails)
            {
                Grid.SetRow(TitleBar, 1);
                Grid.SetColumn(TitleBar, 0);
                Grid.SetColumnSpan(TitleBar, 3);
                TitleBar.Margin = new Thickness(0);
            }
            else
            {
                Grid.SetRow(TitleBar, 0);
                Grid.SetColumn(TitleBar, 1);
                Grid.SetColumnSpan(TitleBar, 1);
                TitleBar.Margin = new Thickness(1, 0, 1, 0);
            }

            TitleBar.Background = null;
            SetChromeStackOrientation(useSideRails);
            SetChromeButtonStyle(useFloatingStyle: true);
            ActionBar.ClipToBounds = true;
            UpdateCompactBurnSlotPlacement();
            SetTopmostUi();
            var keepOpen = !deferHover && ShouldKeepCompactHoverControlsOpen();
            SetCompactChromeButtonsVisible(keepOpen, animate: false);
            SetCompactPillVisible(keepOpen, animate: false);
            return;
        }

        _compactChromeFadeGeneration++;
        _isSideRailActive = false;
        // Reserve the compact rails outside the expanded square. Neither the
        // HWND nor the center column has to move when the controls return.
        var inset = _isExpanded && !_isFullscreen && ActualWidth > CompactWidth + 1
            ? CompactSideRailWidth : 0;
        CompactLeftRailColumn.Width = CompactRightRailColumn.Width = new GridLength(inset);
        CompactTitleRow.Height = new GridLength(CompactTitleRowHeight);
        CompactMediaRow.Height = new GridLength(CompactMediaRowHeight);
        Grid.SetRow(PlayerCardBorder, 0);
        Grid.SetRowSpan(PlayerCardBorder, 4);
        Grid.SetRow(TitleBar, 0);
        Grid.SetColumn(TitleBar, 1);
        Grid.SetColumnSpan(TitleBar, 1);
        TitleBar.Margin = _isFullscreen ? new Thickness(0) : new Thickness(1, 1, 1, 0);
        TitleBar.Background = Brushes.Transparent;
        SetChromeStackOrientation(useSideRails: false);
        SetChromeButtonStyle(useFloatingStyle: false);
        UpdateCompactBurnSlotPlacement();
        SetTopmostUi();
        ChromeButtons.BeginAnimation(OpacityProperty, null);
        ChromeButtons.Visibility = Visibility.Visible;
        ChromeButtons.IsHitTestVisible = true;
        ChromeButtons.Opacity = IsMouseOver ? 1 : 0;
    }

    private void SyncCompactLayoutForAppearanceSetting()
    {
        if (!UsesFloatingControls)
        {
            return;
        }

        var useSideRails = UseCompactSideActionButtons;
        if (!IsLoaded)
        {
            ApplyCompactChromeLayout(isCompact: true);
            SetWindowSize(CurrentCompactWidth, CurrentCompactHeight);
            return;
        }

        if (_isSideRailActive == useSideRails)
        {
            return;
        }

        if (_isBurnDiscOverflowActive)
        {
            DisableCompactBurnDiscOverflow();
        }

        var origin = FloatingCardOrigin;
        if (_isLyricsMode)
        {
            var bounds = PrepareLyricsLayout(origin);
            SetWindowSize(bounds.Width, bounds.Height);
            Left = bounds.Left;
            Top = bounds.Top;
        }
        else
        {
            ApplyCompactChromeLayout(isCompact: true);
            SetWindowSize(CurrentCompactWidth, CurrentCompactHeight);
            PositionFloatingCard(origin);
        }
        UpdateLayout();
        ApplyRoundedWindowRegion();
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        KeepMusicInfoChromeVisible();
        if (UsesFloatingControls && !ShouldKeepCompactHoverControlsOpen())
        {
            CancelCompactHoverLeaveTimer();
            SetCompactHoverControlsVisible(false, animate: true);
        }
        if (_isBurnDiscPointerDown || _isBurnDiscDragging || _isBurnDiscInserting)
        {
            ResetCompactBurnDisc();
            RestoreBurnPresentationAfterDiscInsertion();
        }

        if (_isExpanded)
        {
            SetExpandedInfoVisible(false);
        }
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_isCollapsingExpanded) return;
        CancelCompactHoverLeaveTimer();
        if (_isMusicInfoMode)
        {
            KeepMusicInfoChromeVisible();
            return;
        }

        if (UsesFloatingControls)
        {
            SetCompactHoverControlsVisible(true, animate: true);
            return;
        }

        AnimateElementOpacity(ChromeButtons, 1, 150);
        if (_isExpanded)
        {
            SetExpandedInfoVisible(true);
        }
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isCollapsingExpanded) return;
        if (_isMusicInfoMode)
        {
            CancelCompactHoverLeaveTimer();
            KeepMusicInfoChromeVisible();
            return;
        }

        if (UsesFloatingControls)
        {
            // Moving between the media card, floating action icons, and floating pill crosses
            // transparent gaps; hold controls briefly so they do not flicker or retract mid-move.
            ScheduleCompactHoverLeave();
            return;
        }

        CancelCompactHoverLeaveTimer();
        AnimateElementOpacity(ChromeButtons, 0, 250);

        if (_isExpanded)
        {
            SetExpandedInfoVisible(false);
        }
    }

    private void KeepMusicInfoChromeVisible()
    {
        if (!_musicInfoControlsOnlyPresentation)
        {
            return;
        }

        _compactChromeFadeGeneration++;
        TitleBar.Visibility = Visibility.Visible;
        TitleBar.IsHitTestVisible = true;
        ChromeButtons.BeginAnimation(OpacityProperty, null);
        ChromeButtons.Visibility = Visibility.Visible;
        ChromeButtons.Opacity = 1;
        ChromeButtons.IsHitTestVisible = true;
    }

    private void SetExpandedMode(bool isExpanded, bool animate = true)
    {
        if (isExpanded && _isMusicInfoMode)
        {
            CloseMusicInfoMode(animate: false, restorePreviousMode: false);
        }

        if (_isExpanded == isExpanded || _isMinimizing || _isFullscreen || _isCollapsingExpanded
            || (isExpanded && (_isLyricsMode || Snapshot.CoverArt is null)))
        {
            return;
        }

        CancelCompactHoverLeaveTimer();
        if (!isExpanded)
        {
            _isCollapsingExpanded = true;
            ExpandedPanel.IsHitTestVisible = false;
            CollapseExpandedButton.IsHitTestVisible = false;
            PlayerMotion.Fade(ExpandedInfoLayer, 0, 125);
            PlayerMotion.Fade(ExpandedScrim, 0, 185);
            PlayerMotion.Fade(ChromeButtons, 0, 110);

            // Arrange the real compact material under the still-opaque cover
            // before moving it. Scaling a square backdrop down to 90 DIPs
            // would change the blur crop, gloss and strokes on the last frame.
            var start = PlayerMotion.Bounds(PlayerCardBorder, GlassSurface);
            ArrangeCompactGlassForMotion();
            var target = new Rect((Point)VisualTreeHelper.GetOffset(PlayerCardBorder), PlayerCardBorder.RenderSize);
            if (UseCompactSideActionButtons) target.Y = 0;
            var art = _expandedReturnArt;
            art.Offset(target.X, target.Y);
            MediaPanel.RenderTransform = new TranslateTransform(0, target.Y - CompactTitleRowHeight);
            PlayerMotion.Fade(MediaPanel, 1, 135, delay: 115);
            PlayerMotion.Move(PlayerCardBorder, GlassSurface, 260, from: start, to: target,
                completed: () => PlayerCardBorder.RenderTransform = MediaPanel.RenderTransform);
            PlayerMotion.Move(ExpandedPanel, GlassSurface, 260, to: art);
            PlayerMotion.Fade(ExpandedPanel, 0, 55, delay: 245, completed: FinishExpandedCollapse);
            return;
        }

        var card = PlayerMotion.Bounds(PlayerCardBorder, GlassSurface);
        if (animate)
        {
            _expandedReturnArt = PlayerMotion.Bounds(AlbumArtSurface, GlassSurface);
            _expandedReturnArt.Offset(-card.X, -card.Y);
            if (Math.Abs(ActualHeight - ExpandedSize) > 0.5 || Math.Abs(ActualWidth - CurrentCompactWidth) > 0.5)
            {
                var bounds = new Rect(Left, Top, CurrentCompactWidth, ExpandedSize);
                ResizeAroundPlayer(() => SetPlayerBounds(bounds));
            }
        }
        _isExpanded = true;
        if (LyricsPanel.Visibility == Visibility.Visible) HideLyricsDrawer();
        SetCompactChromeVisible(false);
        ApplyCompactChromeLayout(isCompact: false);
        AnimateElementOpacity(AlbumExpandHint, 0, 90);
        CollapseExpandedButton.Visibility = Visibility.Visible;
        ExpandedPanel.Visibility = Visibility.Visible;
        ExpandedPanel.Opacity = 1;
        ExpandedPanel.IsHitTestVisible = true;
        SetExpandedInfoVisible(false, true);

        ExpandedScrim.BeginAnimation(OpacityProperty, null);
        ExpandedScrim.Opacity = 0.92;
        if (!animate)
        {
            // A fullscreen/Info return has already landed the cover. Reconcile
            // hover only after the pointer has been hit-tested at the new size.
            PlayerMotion.Fade(ExpandedScrim, 0.92, 160, from: 0);
            ChromeButtons.Opacity = 0;
            Dispatcher.BeginInvoke(() =>
            {
                if (!_isExpanded || _isCollapsingExpanded || _isFullscreen || _isMusicInfoMode) return;
                SetExpandedInfoVisible(IsMouseOver);
                AnimateElementOpacity(ChromeButtons, IsMouseOver ? 1 : 0, 150);
            }, DispatcherPriority.Background);
            return;
        }

        ExpandedInfoLayer.IsHitTestVisible = true;
        ArrangeCompactGlassForMotion();
        var origin = _expandedReturnArt;
        origin.Offset(card.X, card.Y);
        MediaPanel.RenderTransform = new TranslateTransform(0, card.Y - CompactTitleRowHeight);
        PlayerMotion.Fade(MediaPanel, 0, 140, from: 1);
        var square = new Rect(card.X, 0, card.Width, GlassSurface.ActualHeight);
        PlayerMotion.Move(PlayerCardBorder, GlassSurface, 320, from: card, to: square, completed: () =>
        {
            Grid.SetRow(PlayerCardBorder, 0);
            Grid.SetRowSpan(PlayerCardBorder, 4);
            PlayerCardBorder.RenderTransform = Transform.Identity;
        });
        PlayerMotion.Move(ExpandedPanel, GlassSurface, 320, from: origin);
        PlayerMotion.Fade(ExpandedScrim, 0.92, 210, delay: 85, from: 0);
        PlayerMotion.Fade(ExpandedInfoLayer, 1, 165, delay: 155, from: 0);
    }

    private void ArrangeCompactGlassForMotion()
    {
        Grid.SetRow(PlayerCardBorder, 1);
        Grid.SetRowSpan(PlayerCardBorder, 1);
        UpdateLayout();
    }

    private void FinishExpandedCollapse()
    {
        if (!_isCollapsingExpanded) return;

        // Only a change to the side control setting while expanded needs
        // different horizontal bounds. Leave the transparent area below the
        // compact UI empty and click-through, like the information drawer.
        if (Math.Abs(ActualWidth - CurrentCompactWidth) > 0.5)
        {
            var left = Left + CompactLeftRailColumn.Width.Value - (UseCompactSideActionButtons ? CompactSideRailWidth : 0);
            var position = ConstrainToVirtualScreen(left, Top, CurrentCompactWidth, CurrentCompactHeight);
            ResizeAroundPlayer(() => SetPlayerBounds(new Rect(position, new Size(CurrentCompactWidth, ExpandedSize))));
        }
        CollapseExpandedImmediatelyForLyrics();
        ApplyCompactChromeLayout(isCompact: true, deferHover: true);
        SizeCompactSurface();
        MediaPanel.BeginAnimation(OpacityProperty, null);
        MediaPanel.Opacity = 1;
        MediaPanel.IsHitTestVisible = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (UsesFloatingControls && !_isLyricsMode && ShouldKeepCompactHoverControlsOpen())
            {
                SetCompactHoverControlsVisible(true, animate: true);
            }
        }, DispatcherPriority.Background);
    }

    private void SizeCompactSurface()
    {
        GlassSurface.Height = CurrentCompactHeight;
        GlassSurface.VerticalAlignment = VerticalAlignment.Top;
    }

    private void ResetExpandedMotion()
    {
        _isCollapsingExpanded = false;
        CollapseExpandedButton.IsHitTestVisible = true;
        PlayerCardBorder.RenderTransform = Transform.Identity;
        MediaPanel.RenderTransform = Transform.Identity;
        ExpandedPanel.RenderTransform = Transform.Identity;
        ExpandedScrim.BeginAnimation(OpacityProperty, null);
        ExpandedScrim.Opacity = 0.92;
    }

    private void LyricsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isMusicInfoMode)
        {
            SetMusicInfoLyricsVisible(!_isMusicInfoLyricsVisible);
            return;
        }

        if (_isFullscreen)
        {
            SetFullscreenLyricsVisible(!_isFullscreenLyrics);
            return;
        }

        SetLyricsMode(!_isLyricsMode);
    }

    private Point FloatingCardOrigin => new(
        Left + (_isSideRailActive ? CompactSideRailWidth : 0),
        Top + (_isSideRailActive ? 0 : CompactTitleRowHeight));

    private void PositionFloatingCard(Point origin)
    {
        var constrained = ConstrainToVirtualScreen(
            origin.X - (_isSideRailActive ? CompactSideRailWidth : 0),
            origin.Y - (_isSideRailActive ? 0 : CompactTitleRowHeight),
            CurrentCompactWidth, CurrentCompactHeight);
        Left = constrained.X;
        Top = constrained.Y;
    }

    // Both layouts keep the same 352-DIP card. Only the space reserved for
    // floating buttons changes. Keep the pill reachable on shorter displays.
    internal static Rect GetLyricsBounds(Point cardOrigin, bool sideRails, Rect workArea)
    {
        var width = sideRails ? CompactSideWidth : CompactWidth;
        var titleHeight = sideRails ? 0 : CompactTitleRowHeight;
        var height = Math.Min(LyricsHeight - CompactTitleRowHeight + titleHeight, workArea.Height);
        var left = cardOrigin.X - (sideRails ? CompactSideRailWidth : 0);
        return new Rect(
            Math.Clamp(left, workArea.Left, Math.Max(workArea.Left, workArea.Right - width)),
            Math.Clamp(cardOrigin.Y - titleHeight, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - height)),
            width, height);
    }

    private Rect PrepareLyricsLayout(Point cardOrigin)
    {
        var bounds = GetLyricsBounds(cardOrigin, UseCompactSideActionButtons, GetCurrentMonitorWorkArea());
        ApplyCompactChromeLayout(isCompact: true);
        LyricsPanel.Height = Math.Max(0, bounds.Height - CurrentCompactHeight);
        return bounds;
    }

    private void SetLyricsMode(bool isLyricsMode, bool resuming = false)
    {
        if (_isLyricsMode == isLyricsMode || _isMinimizing)
        {
            return;
        }

        if (isLyricsMode)
        {
            _restoreExpandedAfterLyrics = _isExpanded;
            if (_isExpanded)
            {
                CollapseExpandedImmediatelyForLyrics();
            }

            var cardOrigin = _restoreExpandedAfterLyrics
                ? new Point(Left + CompactLeftRailColumn.Width.Value, Top + (UseCompactSideActionButtons ? 0 : CompactTitleRowHeight))
                : FloatingCardOrigin;
            // A temporary move to fit the lyrics sheet should not move the mini player.
            if (!resuming) _lyricsReturnCardOrigin = cardOrigin;
            _isLyricsMode = true;
            CancelCompactHoverLeaveTimer();
            var bounds = PrepareLyricsLayout(cardOrigin);
            SetCompactChromeVisible(true);
            SetLyricsHeaderAction(true);
            // Keep the pill attached to the moving lower edge, even when
            // reversing a close before its animation has finished.
            var start = LyricsPanel.Visibility == Visibility.Visible ? LyricsDrawerSlide.Y : -LyricsPanel.Height;
            LyricsDrawerSlide.BeginAnimation(TranslateTransform.YProperty, null);
            LyricsDrawerSlide.Y = start;
            LyricsPanel.Visibility = Visibility.Visible;
            RenderLyricsState();
            if (!_isLyricsMode) return;
            LyricsPanel.UpdateLayout();
            LyricsPanel.IsHitTestVisible = true;
            SetWindowSize(bounds.Width, bounds.Height);
            Left = bounds.Left;
            Top = bounds.Top;
            AnimateLyricsDrawer(opening: true);
            UpdateAllLyricOffsetOverlayVisibility();
            return;
        }

        _isLyricsMode = false;
        SetLyricsHeaderAction(false);
        ClearPausedScrollLighting(LyricSurface.Regular);
        LyricsPanel.IsHitTestVisible = false;
        UpdateAllLyricOffsetOverlayVisibility();
        var restoreExpanded = _restoreExpandedAfterLyrics;
        _restoreExpandedAfterLyrics = false;

        AnimateLyricsDrawer(opening: false, () =>
        {
            if (_isLyricsMode)
            {
                return;
            }

            HideLyricsDrawer();
            if (!UsesFloatingControls) return;
            if (_lyricsReturnCardOrigin is { } origin)
            {
                PositionFloatingCard(origin);
            }
            if (restoreExpanded && Snapshot.CoverArt is not null)
            {
                SetExpandedMode(true);
            }
            else
            {
                SetWindowSize(CurrentCompactWidth, CurrentCompactHeight);
                SetCompactHoverControlsVisible(ShouldKeepCompactHoverControlsOpen(), animate: false);
            }
        });
    }

    private void SetMusicInfoLyricsVisible(bool visible)
    {
        if (!_isMusicInfoMode || _isMusicInfoTransitioning || _isMinimizing)
        {
            return;
        }

        if (visible
            && Lyrics.Status is not (LyricsStatus.Loading or LyricsStatus.Synced or LyricsStatus.Plain))
        {
            return;
        }

        if (_isMusicInfoLyricsVisible == visible)
        {
            return;
        }

        var generation = ++_musicInfoLyricsTransitionGeneration;
        _isMusicInfoLyricsVisible = visible;
        _isMusicInfoLyricsTransitioning = true;
        StopMusicInfoLyricsScrollAnimation();
        CompactPill.LyricsButton.ToolTip = visible ? Loc.Get("HideLyrics") : Loc.Get("Lyrics");

        if (visible)
        {
            var wasVisible = MusicInfoLyricsPanel.Visibility == Visibility.Visible;
            if (_isMusicInfoLyricsContentDirty)
            {
                RenderMusicInfoLyricsState();
            }
            else if (!wasVisible)
            {
                ResetMusicInfoLyricsPresentationForOpen();
            }

            if (!wasVisible)
            {
                FreezeMusicInfoWindowLeftAnimation();
                _musicInfoLyricsWindowLeftBeforeOpen = Left;
                _wasMusicInfoLyricsWindowDragged = false;
                var placement = CalculateMusicInfoLyricsPlacement();
                _musicInfoLyricsWindowLeftWhenOpen = placement.WindowLeft;
                _musicInfoLyricsRestingTranslateX = placement.PanelTranslateX;
                MusicInfoLyricsPanel.BeginAnimation(OpacityProperty, null);
                MusicInfoLyricsPanelScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                MusicInfoLyricsPanelScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                MusicInfoLyricsPanelTranslate.BeginAnimation(TranslateTransform.XProperty, null);
                MusicInfoLyricsPanel.Opacity = 1;
                MusicInfoLyricsPanelScale.ScaleX = 1;
                MusicInfoLyricsPanelScale.ScaleY = 1;
                MusicInfoLyricsPanelTranslate.X = GetMusicInfoLyricsTuckedTranslateX();
            }
            else if (!IsFinite(_musicInfoLyricsWindowLeftWhenOpen))
            {
                var placement = CalculateMusicInfoLyricsPlacement();
                _musicInfoLyricsWindowLeftWhenOpen = placement.WindowLeft;
                _musicInfoLyricsRestingTranslateX = placement.PanelTranslateX;
            }

            ApplyMusicInfoLyricsDockingChrome();
            var revealClip = PrepareMusicInfoLyricsRevealClip(
                GetMusicInfoLyricsCollapsedClipRect());
            if (_musicInfoLyricsRestingTranslateX < -0.5)
            {
                Panel.SetZIndex(MusicInfoLyricsPanel, 7);
            }
            else
            {
                SetMusicInfoLyricsAnimatingLayer();
            }
            MusicInfoLyricsPanel.Visibility = Visibility.Visible;
            MusicInfoLyricsPanel.IsHitTestVisible = false;
            UpdateLayout();
            ApplyMusicInfoWindowRegion();
            UpdateMusicInfoSyncedLyricsUi(GetCurrentPosition());

            var duration = TimeSpan.FromMilliseconds(MusicInfoLyricsEntranceDurationMilliseconds);
            var easing = new SineEase { EasingMode = EasingMode.EaseInOut };
            AnimateMusicInfoWindowLeft(
                _musicInfoLyricsWindowLeftWhenOpen,
                duration,
                easing);
            var slide = new DoubleAnimation(_musicInfoLyricsRestingTranslateX, duration)
            {
                EasingFunction = easing
            };
            void CompleteEntrance()
            {
                if (generation != _musicInfoLyricsTransitionGeneration || !_isMusicInfoLyricsVisible)
                {
                    return;
                }

                _isMusicInfoLyricsTransitioning = false;
                MusicInfoLyricsPanel.IsHitTestVisible = true;
                FinalizeMusicInfoWindowLeft(_musicInfoLyricsWindowLeftWhenOpen);
                FreezeMusicInfoLyricsRevealClip(revealClip, GetMusicInfoLyricsFullClipRect());
                SetMusicInfoLyricsRestingLayer();
                ApplyMusicInfoWindowRegion();
                UpdateMusicInfoSyncedLyricsUi(GetCurrentPosition());
                UpdateAllLyricOffsetOverlayVisibility();
            }

            var reveal = new RectAnimation
            {
                To = GetMusicInfoLyricsFullClipRect(),
                Duration = duration,
                EasingFunction = easing
            };
            reveal.Completed += (_, _) => CompleteEntrance();
            revealClip.BeginAnimation(
                RectangleGeometry.RectProperty,
                reveal,
                HandoffBehavior.SnapshotAndReplace);

            MusicInfoLyricsPanelTranslate.BeginAnimation(
                TranslateTransform.XProperty,
                slide,
                HandoffBehavior.SnapshotAndReplace);
            return;
        }

        MusicInfoLyricsPanel.IsHitTestVisible = false;
        UpdateAllLyricOffsetOverlayVisibility();
        if (MusicInfoLyricsPanel.Visibility != Visibility.Visible || !IsLoaded)
        {
            ResetMusicInfoLyricsSidecar();
            if (_isMusicInfoMode)
            {
                ApplyMusicInfoWindowRegion();
            }
            return;
        }

        var exitDuration = TimeSpan.FromMilliseconds(MusicInfoLyricsExitDurationMilliseconds);
        var exitEasing = new SineEase { EasingMode = EasingMode.EaseInOut };
        var restoreLeft = !_wasMusicInfoLyricsWindowDragged
            && IsFinite(_musicInfoLyricsWindowLeftBeforeOpen)
                ? _musicInfoLyricsWindowLeftBeforeOpen
                : Left;
        ClearRoundedWindowRegion();
        AnimateMusicInfoWindowLeft(restoreLeft, exitDuration, exitEasing);
        var concealClip = PrepareMusicInfoLyricsRevealClip(
            GetMusicInfoLyricsFullClipRect());
        if (_musicInfoLyricsRestingTranslateX < -0.5)
        {
            Panel.SetZIndex(MusicInfoLyricsPanel, 7);
        }
        else
        {
            SetMusicInfoLyricsAnimatingLayer();
        }
        var exitSlide = new DoubleAnimation(GetMusicInfoLyricsTuckedTranslateX(), exitDuration)
        {
            EasingFunction = exitEasing
        };
        void CompleteExit()
        {
            if (generation != _musicInfoLyricsTransitionGeneration || _isMusicInfoLyricsVisible)
            {
                return;
            }

            FinalizeMusicInfoWindowLeft(restoreLeft);
            MusicInfoLyricsPanel.BeginAnimation(OpacityProperty, null);
            MusicInfoLyricsPanelScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            MusicInfoLyricsPanelScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            MusicInfoLyricsPanelTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            ClearMusicInfoLyricsRevealClip();
            MusicInfoLyricsPanel.Opacity = 0;
            _isMusicInfoLyricsTransitioning = false;
            MusicInfoLyricsPanelScale.ScaleX = 1;
            MusicInfoLyricsPanelScale.ScaleY = 1;
            MusicInfoLyricsPanelTranslate.X = MusicInfoLyricsTuckedTranslateX;
            MusicInfoLyricsPanel.Visibility = Visibility.Collapsed;
            _musicInfoLyricsWindowLeftBeforeOpen = double.NaN;
            _musicInfoLyricsWindowLeftWhenOpen = double.NaN;
            _musicInfoLyricsRestingTranslateX = 0;
            _wasMusicInfoLyricsWindowDragged = false;
            if (_isMusicInfoLyricsContentDirty)
            {
                ClearMusicInfoLyricsContent();
            }
            ApplyMusicInfoWindowRegion();
        }

        var conceal = new RectAnimation
        {
            To = GetMusicInfoLyricsCollapsedClipRect(),
            Duration = exitDuration,
            EasingFunction = exitEasing
        };
        conceal.Completed += (_, _) => CompleteExit();
        concealClip.BeginAnimation(
            RectangleGeometry.RectProperty,
            conceal,
            HandoffBehavior.SnapshotAndReplace);

        MusicInfoLyricsPanelTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            exitSlide,
            HandoffBehavior.SnapshotAndReplace);
    }

    private double GetMusicInfoLyricsTuckedTranslateX()
    {
        return Math.Min(_musicInfoLyricsRestingTranslateX, MusicInfoLyricsTuckedTranslateX);
    }

    private static Rect GetMusicInfoLyricsCollapsedClipRect()
    {
        return new Rect(
            MusicInfoLyricsPanelWidth,
            -MusicInfoLyricsShadowPadding,
            0,
            MusicInfoLyricsPanelHeight + (MusicInfoLyricsShadowPadding * 2));
    }

    private Rect GetMusicInfoLyricsFullClipRect()
    {
        var left = _musicInfoLyricsRestingTranslateX < -0.5
            ? -MusicInfoLyricsShadowPadding
            : MusicInfoLyricsUnderlap;
        var right = MusicInfoLyricsPanelWidth + MusicInfoLyricsShadowPadding;
        return new Rect(
            left,
            -MusicInfoLyricsShadowPadding,
            right - left,
            MusicInfoLyricsPanelHeight + (MusicInfoLyricsShadowPadding * 2));
    }

    private void ApplyMusicInfoLyricsDockingChrome()
    {
        var isDocked = _musicInfoLyricsRestingTranslateX >= -0.5;
        MusicInfoLyricsChrome.CornerRadius = isDocked
            ? new CornerRadius(0, 9, 9, 0)
            : new CornerRadius(9);
        MusicInfoLyricsChrome.BorderThickness = isDocked
            ? new Thickness(0, 1, 1, 1)
            : new Thickness(1);
        MusicInfoLyricsInnerBorder.CornerRadius = isDocked
            ? new CornerRadius(0, 8, 8, 0)
            : new CornerRadius(8);
        MusicInfoLyricsInnerBorder.BorderThickness = isDocked
            ? new Thickness(0, 1, 1, 1)
            : new Thickness(1);
        if (MusicInfoLyricsSurface.ActualWidth > 0 && MusicInfoLyricsSurface.ActualHeight > 0)
        {
            ApplyMusicInfoLyricsSurfaceClip(new Size(
                MusicInfoLyricsSurface.ActualWidth,
                MusicInfoLyricsSurface.ActualHeight));
        }
    }

    private RectangleGeometry PrepareMusicInfoLyricsRevealClip(Rect initialRect)
    {
        if (MusicInfoLyricsPanel.Clip is RectangleGeometry clip && !clip.IsFrozen)
        {
            var currentRect = clip.Rect;
            clip.BeginAnimation(RectangleGeometry.RectProperty, null);
            clip.Rect = currentRect;
            return clip;
        }

        var revealClip = new RectangleGeometry(initialRect);
        MusicInfoLyricsPanel.Clip = revealClip;
        return revealClip;
    }

    private static void FreezeMusicInfoLyricsRevealClip(RectangleGeometry clip, Rect rect)
    {
        clip.BeginAnimation(RectangleGeometry.RectProperty, null);
        clip.Rect = rect;
    }

    private void ClearMusicInfoLyricsRevealClip()
    {
        if (MusicInfoLyricsPanel.Clip is RectangleGeometry clip && !clip.IsFrozen)
        {
            clip.BeginAnimation(RectangleGeometry.RectProperty, null);
        }

        MusicInfoLyricsPanel.Clip = null;
    }

    private void SetMusicInfoLyricsAnimatingLayer()
    {
        Panel.SetZIndex(MusicInfoLyricsPanel, 4);
    }

    private void SetMusicInfoLyricsRestingLayer()
    {
        // The outer-host clip gives both paths a clean edge reveal. Ordinary
        // layouts remain literally below the sheet; only narrow fallback rests
        // above it so the translated pane remains usable.
        Panel.SetZIndex(MusicInfoLyricsPanel, _musicInfoLyricsRestingTranslateX < -0.5 ? 7 : 4);
    }

    private (double WindowLeft, double PanelTranslateX) CalculateMusicInfoLyricsPlacement(
        bool preserveWindowLeft = false)
    {
        var workArea = !_musicInfoWorkArea.IsEmpty
            ? _musicInfoWorkArea
            : GetCurrentMonitorWorkArea();
        var surfaceWidth = MusicInfoSurfaceWidth * _musicInfoScale;
        var maxLeft = Math.Max(workArea.Left, workArea.Right - surfaceWidth);
        var targetLeft = preserveWindowLeft
            ? Left
            : Math.Clamp(Left, workArea.Left, maxLeft);
        var panelRight = MusicInfoLyricsPanelLeft
            + MusicInfoLyricsPanelWidth
            + MusicInfoLyricsShadowPadding;
        var panelTranslateX = Math.Min(
            0,
            (workArea.Right - targetLeft - (panelRight * _musicInfoScale))
            / Math.Max(0.01, _musicInfoScale));
        return (targetLeft, panelTranslateX);
    }

    private void AnimateMusicInfoWindowLeft(
        double targetLeft,
        Duration duration,
        IEasingFunction easing)
    {
        if (!IsFinite(targetLeft)) return;

        // Park the HWND at the leftmost endpoint. The unused drawer space
        // accommodates the sheet's travel, even when the user reverses it.
        var current = Left + InformationSlide.X;
        var anchor = Math.Min(Left, targetLeft);
        if (Math.Abs(current - targetLeft) < 0.5)
        {
            FinalizeMusicInfoWindowLeft(targetLeft);
            return;
        }

        Left = anchor;
        InformationSlide.BeginAnimation(TranslateTransform.XProperty, null);
        InformationSlide.X = current - anchor;
        InformationSlide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(InformationSlide.X, targetLeft - anchor, duration) { EasingFunction = easing });
    }

    private void FinalizeMusicInfoWindowLeft(double targetLeft)
    {
        InformationSlide.BeginAnimation(TranslateTransform.XProperty, null);
        InformationSlide.X = 0;
        if (IsFinite(targetLeft) && Math.Abs(Left - targetLeft) >= 0.5) Left = targetLeft;
    }

    private void FreezeMusicInfoWindowLeftAnimation()
    {
        FinalizeMusicInfoWindowLeft(Left + InformationSlide.X);
    }

    private void HideMusicInfoLyricsForInformationExit(bool animate)
    {
        FreezeMusicInfoWindowLeftAnimation();
        var generation = ++_musicInfoLyricsTransitionGeneration;
        _isMusicInfoLyricsVisible = false;
        _isMusicInfoLyricsTransitioning = animate
            && IsLoaded
            && MusicInfoLyricsPanel.Visibility == Visibility.Visible;
        _isUserBrowsingMusicInfoLyrics = false;
        ClearPausedScrollLighting(LyricSurface.MusicInfo);
        StopMusicInfoLyricsScrollAnimation();
        MusicInfoLyricsPanel.IsHitTestVisible = false;
        CompactPill.LyricsButton.ToolTip = Loc.Get("Lyrics");

        if (!_isMusicInfoLyricsTransitioning)
        {
            ResetMusicInfoLyricsSidecar();
            return;
        }

        var duration = TimeSpan.FromMilliseconds(MusicInfoPanel.InformationShellFadeDurationMilliseconds);
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var concealClip = PrepareMusicInfoLyricsRevealClip(
            GetMusicInfoLyricsFullClipRect());
        if (_musicInfoLyricsRestingTranslateX < -0.5)
        {
            Panel.SetZIndex(MusicInfoLyricsPanel, 7);
        }
        else
        {
            SetMusicInfoLyricsAnimatingLayer();
        }
        var fade = new DoubleAnimation(0, duration) { EasingFunction = easing };
        fade.Completed += (_, _) =>
        {
            if (generation == _musicInfoLyricsTransitionGeneration && !_isMusicInfoLyricsVisible)
            {
                ClearMusicInfoLyricsRevealClip();
                MusicInfoLyricsPanel.Visibility = Visibility.Collapsed;
                _isMusicInfoLyricsTransitioning = false;
            }
        };
        MusicInfoLyricsPanel.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        concealClip.BeginAnimation(
            RectangleGeometry.RectProperty,
            new RectAnimation
            {
                To = GetMusicInfoLyricsCollapsedClipRect(),
                Duration = duration,
                EasingFunction = easing
            },
            HandoffBehavior.SnapshotAndReplace);
        MusicInfoLyricsPanelTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(GetMusicInfoLyricsTuckedTranslateX(), duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
    }

    private void ResetMusicInfoLyricsSidecar()
    {
        _musicInfoLyricsTransitionGeneration++;
        _isMusicInfoLyricsVisible = false;
        _isMusicInfoLyricsTransitioning = false;
        _isUserBrowsingMusicInfoLyrics = false;
        ClearPausedScrollLighting(LyricSurface.MusicInfo);
        StopMusicInfoLyricsScrollAnimation();
        FreezeMusicInfoWindowLeftAnimation();
        MusicInfoLyricsPanel.BeginAnimation(OpacityProperty, null);
        MusicInfoLyricsPanelScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        MusicInfoLyricsPanelScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        MusicInfoLyricsPanelTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        ClearMusicInfoLyricsRevealClip();
        MusicInfoLyricsPanel.Opacity = 0;
        MusicInfoLyricsPanelScale.ScaleX = 1;
        MusicInfoLyricsPanelScale.ScaleY = 1;
        MusicInfoLyricsPanelTranslate.X = MusicInfoLyricsTuckedTranslateX;
        Panel.SetZIndex(MusicInfoLyricsPanel, 4);
        MusicInfoLyricsPanel.IsHitTestVisible = false;
        MusicInfoLyricsPanel.Visibility = Visibility.Collapsed;
        CompactPill.LyricsButton.ToolTip = Loc.Get("Lyrics");
        _musicInfoLyricsWindowLeftBeforeOpen = double.NaN;
        _musicInfoLyricsWindowLeftWhenOpen = double.NaN;
        _musicInfoLyricsRestingTranslateX = 0;
        ApplyMusicInfoLyricsDockingChrome();
        _wasMusicInfoLyricsWindowDragged = false;
        UpdateAllLyricOffsetOverlayVisibility();
    }

    private void CollapseExpandedImmediatelyForLyrics()
    {
        _isExpanded = false;
        CollapseExpandedButton.Visibility = Visibility.Collapsed;
        ExpandedPanel.BeginAnimation(OpacityProperty, null);
        ExpandedPanel.Opacity = 0;
        ExpandedPanel.Visibility = Visibility.Collapsed;
        ExpandedPanel.IsHitTestVisible = false;
        ResetExpandedMotion();
        SetExpandedInfoVisible(false, true);
    }

    private void AnimateLyricsDrawer(bool opening, Action? completed = null)
    {
        var slide = new DoubleAnimation
        {
            To = opening ? 0 : -LyricsPanel.Height,
            Duration = TimeSpan.FromMilliseconds(opening ? 330 : 245),
            EasingFunction = new CubicEase { EasingMode = opening ? EasingMode.EaseOut : EasingMode.EaseInOut }
        };
        if (completed is not null)
        {
            slide.Completed += (_, _) => completed();
        }

        // Let the glass emerge before revealing the words, so the last lines
        // don't sweep past the reader as the drawer opens.
        var fade = new DoubleAnimation
        {
            To = opening ? 1 : 0,
            BeginTime = TimeSpan.FromMilliseconds(opening ? 80 : 0),
            Duration = TimeSpan.FromMilliseconds(opening ? 180 : 105)
        };
        LyricsViewport.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        LyricsDrawerSlide.BeginAnimation(TranslateTransform.YProperty, slide, HandoffBehavior.SnapshotAndReplace);
    }

    private void HideLyricsDrawer()
    {
        LyricsPanel.Visibility = Visibility.Collapsed;
        LyricsPanel.IsHitTestVisible = false;
        LyricsViewport.BeginAnimation(OpacityProperty, null);
        LyricsDrawerSlide.BeginAnimation(TranslateTransform.YProperty, null);
        LyricsDrawerSlide.Y = 0;
    }

    private void SetExpandedInfoVisible(bool isVisible, bool immediate = false)
    {
        if (_isCollapsingExpanded) return;
        ExpandedInfoLayer.IsHitTestVisible = isVisible;

        if (immediate || !IsLoaded)
        {
            ExpandedInfoLayer.BeginAnimation(OpacityProperty, null);
            ExpandedInfoLayer.Opacity = isVisible ? 1 : 0;
            return;
        }

        AnimateElementOpacity(ExpandedInfoLayer, isVisible ? 1 : 0, isVisible ? 180 : 220);
    }

    private void SetCompactChromeVisible(bool isVisible)
    {
        if (!isVisible)
        {
            HideCompactContentImmediately();
            return;
        }

        MediaPanel.IsHitTestVisible = true;
        AnimateElementOpacity(MediaPanel, 1, 170);
        if (_isMusicInfoMode)
        {
            ShowPillForMusicInfo();
            return;
        }

        var keepOpen = ShouldKeepCompactHoverControlsOpen();
        SetCompactChromeButtonsVisible(keepOpen, animate: false);
        SetCompactPillVisible(keepOpen, animate: false);
    }

    private void ShowPillForMusicInfo()
    {
        _compactPillAnimationGeneration++;
        _isCompactPillVisible = true;
        ActionBar.ClipToBounds = false;
        ActionBar.Visibility = Visibility.Visible;
        ActionBar.BeginAnimation(OpacityProperty, null);
        ActionBar.Opacity = 1;
        ActionBar.IsHitTestVisible = true;
        CompactPillSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        CompactPillSlideTransform.Y = 0;
        CompactPill.BeginAnimation(OpacityProperty, null);
        CompactPill.Opacity = 1;
    }

    private void ApplyMusicInfoControlsOnlyPresentation()
    {
        if (_musicInfoControlsOnlyPresentation)
        {
            return;
        }

        CancelCompactHoverLeaveTimer();
        _compactChromeFadeGeneration++;
        _isSideRailActive = false;
        _musicInfoControlsOnlyPresentation = true;
        _musicInfoTitleBarChromeBackground = InfoTitleBarChrome.Background;
        _musicInfoTitleBarChromeBorderBrush = InfoTitleBarChrome.BorderBrush;
        _musicInfoTitleBarChromeBorderThickness = InfoTitleBarChrome.BorderThickness;
        _musicInfoPlayerCardVisibility = PlayerCardBorder.Visibility;
        _musicInfoMediaPanelVisibility = MediaPanel.Visibility;

        CompactLeftRailColumn.Width = new GridLength(0);
        CompactRightRailColumn.Width = new GridLength(0);
        CompactTitleRow.Height = new GridLength(25);
        CompactMediaRow.Height = new GridLength(MusicInfoTitleBarGapHeight);
        CompactControlsRow.Height = new GridLength(1, GridUnitType.Star);
        Grid.SetRow(TitleBar, 0);
        Grid.SetColumn(TitleBar, 1);
        Grid.SetColumnSpan(TitleBar, 1);
        TitleBar.Margin = new Thickness(12, 0, 12, 0);
        TitleBar.Background = Brushes.Transparent;
        SetChromeStackOrientation(useSideRails: false);
        SetChromeButtonStyle(useFloatingStyle: false);
        SetTopmostUi();
        InfoTitleBarChrome.Background = new VisualBrush(MusicInfoPanel.ShellMaterialVisual)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(329, 0, CompactWidth - 24, 25),
            ViewportUnits = BrushMappingMode.RelativeToBoundingBox,
            Viewport = new Rect(0, 0, 1, 1),
            Stretch = Stretch.Fill,
            TileMode = TileMode.None
        };
        InfoTitleBarChrome.BorderBrush = MusicInfoPanel.ShellBorderBrush;
        InfoTitleBarChrome.BorderThickness = new Thickness(1, 1, 1, 0);
        PlayerCardBorder.Visibility = Visibility.Collapsed;
        MediaPanel.Visibility = Visibility.Collapsed;
        KeepMusicInfoChromeVisible();
        ShowPillForMusicInfo();
        MoveCompactTimelineToMusicInfoFooter();
        MusicInfoTimelinePanel.Visibility = Snapshot.HasSession
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RestoreCompactPresentationAfterMusicInfo()
    {
        if (!_musicInfoControlsOnlyPresentation)
        {
            return;
        }

        InfoTitleBarChrome.Background = _musicInfoTitleBarChromeBackground;
        InfoTitleBarChrome.BorderBrush = _musicInfoTitleBarChromeBorderBrush;
        InfoTitleBarChrome.BorderThickness = _musicInfoTitleBarChromeBorderThickness;
        PlayerCardBorder.Visibility = _musicInfoPlayerCardVisibility;
        MediaPanel.Visibility = _musicInfoMediaPanelVisibility;
        CompactTitleRow.Height = new GridLength(CompactTitleRowHeight);
        CompactMediaRow.Height = new GridLength(CompactMediaRowHeight);
        CompactControlsRow.Height = new GridLength(1, GridUnitType.Star);
        MusicInfoTimelinePanel.Visibility = Visibility.Collapsed;
        MusicInfoTimelinePanel.BeginAnimation(OpacityProperty, null);
        MusicInfoTimelinePanel.Opacity = 1;
        RestoreCompactTimelineToMediaPanel();
        _musicInfoTitleBarChromeBackground = null;
        _musicInfoTitleBarChromeBorderBrush = null;
        _musicInfoControlsOnlyPresentation = false;
        ApplyCompactChromeLayout(isCompact: true, deferHover: true);
    }

    private void MoveCompactTimelineToMusicInfoFooter()
    {
        if (ReferenceEquals(CompactProgressRow.Parent, MusicInfoTimelineHost))
        {
            return;
        }

        _musicInfoProgressRowGridRow = Grid.GetRow(CompactProgressRow);
        _musicInfoProgressRowMargin = CompactProgressRow.Margin;
        _musicInfoProgressRowHorizontalAlignment = CompactProgressRow.HorizontalAlignment;
        _musicInfoProgressRowVerticalAlignment = CompactProgressRow.VerticalAlignment;
        CompactMetadataGrid.Children.Remove(CompactProgressRow);
        Grid.SetRow(CompactProgressRow, 0);
        CompactProgressRow.Margin = new Thickness(0);
        CompactProgressRow.HorizontalAlignment = HorizontalAlignment.Stretch;
        CompactProgressRow.VerticalAlignment = VerticalAlignment.Top;
        MusicInfoTimelineHost.Children.Add(CompactProgressRow);
    }

    private void RestoreCompactTimelineToMediaPanel()
    {
        if (!ReferenceEquals(CompactProgressRow.Parent, MusicInfoTimelineHost))
        {
            return;
        }

        MusicInfoTimelineHost.Children.Remove(CompactProgressRow);
        Grid.SetRow(CompactProgressRow, _musicInfoProgressRowGridRow);
        CompactProgressRow.Margin = _musicInfoProgressRowMargin;
        CompactProgressRow.HorizontalAlignment = _musicInfoProgressRowHorizontalAlignment;
        CompactProgressRow.VerticalAlignment = _musicInfoProgressRowVerticalAlignment;
        CompactMetadataGrid.Children.Add(CompactProgressRow);
    }

    private void ResizeWithPlayerFrame(Rect bounds)
    {
        UpdateLayout();
        var handle = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        // At fullscreen exit the backdrop has faded out. Only the landed
        // artwork remains. The same applies when leaving the sheet for a
        // large cover. Otherwise keep the live compact card and controls.
        FrameworkElement[] layers = _isFullscreen ? [FullscreenArtBorder]
            : _musicInfoControlsOnlyPresentation ? [MusicInfoPanel.HeroArtworkFrame]
            : [ActionBar, LyricsPanel, PlayerCardBorder, MediaPanel, ExpandedPanel, TitleBar];
        var frame = IsVisible ? PlayerWindowFrame.Capture(this, PointToScreen(new Point()), bounds, dpi, layers) : null;
        ResizeAroundPlayer(() =>
        {
            if (frame is null || !frame.TryPresent(handle, Opacity)) SetPlayerBounds(bounds);
        });
    }

    // Keep WPF layout pinned while Windows sends position and size notifications.
    private void ResizeAroundPlayer(Action resize)
    {
        UpdateLayout();
        var origin = PointToScreen(new Point());
        var offset = new TranslateTransform();
        void PinSurface(object? sender, EventArgs args)
        {
            var position = PointFromScreen(origin);
            offset.X = position.X;
            offset.Y = position.Y;
        }

        _isResizingPlayer = true;
        LocationChanged += PinSurface;
        SizeChanged += PinSurface;
        try
        {
            ClearRoundedWindowRegion();
            PlayerMotion.HoldLayout(WindowSurface, offset, resize);
        }
        finally
        {
            SizeChanged -= PinSurface;
            LocationChanged -= PinSurface;
            _isResizingPlayer = false;
        }
    }

    private void SetPlayerBounds(Rect bounds)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero && PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            var pixels = target.TransformToDevice.Transform(bounds.Location);
            var size = target.TransformToDevice.Transform((Vector)bounds.Size);
            const uint noZOrder = 0x0004, noActivate = 0x0010;
            if (SetWindowPos(handle, IntPtr.Zero, (int)Math.Round(pixels.X), (int)Math.Round(pixels.Y),
                (int)Math.Round(size.X), (int)Math.Round(size.Y), noZOrder | noActivate))
            {
                return;
            }
        }

        SetWindowSize(bounds.Width, bounds.Height);
        Left = bounds.Left;
        Top = bounds.Top;
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    private void SetWindowSize(double width, double height)
    {
        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
        Width = width;
        Height = height;
    }

    private static void AnimateElementOpacity(UIElement element, double opacity, int milliseconds)
    {
        element.BeginAnimation(OpacityProperty, new DoubleAnimation
        {
            To = opacity,
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    private void PlayOpenAnimation()
    {
        RootCard.Opacity = 0;
        WindowScale.ScaleX = 0.96;
        WindowScale.ScaleY = 0.96;

        var duration = TimeSpan.FromMilliseconds(190);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(1, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);
        WindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);
        WindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);
    }

    private void ApplyArtworkTint(BitmapSource? coverArt, bool immediate = false)
    {
        if (_hasAppliedArtworkTint && ReferenceEquals(_lastArtworkTintSource, coverArt))
        {
            return;
        }

        _hasAppliedArtworkTint = true;
        _lastArtworkTintSource = coverArt;
        var tint = ResolvePlayerTint(
            GetEffectivePlayerThemeColor(),
            ExtractDominantTint(coverArt),
            DefaultTint);
        var transparency = GetEffectiveGlassTransparency();

        AnimateColor(CardTopStop, WithAlpha(Blend(tint, Colors.White, 0.20), GlassTransparency.ScaleBackingAlpha(0x90, transparency)), immediate);
        AnimateColor(CardUpperStop, WithAlpha(Blend(tint, Colors.White, 0.04), GlassTransparency.ScaleBackingAlpha(0x82, transparency)), immediate);
        AnimateColor(CardLowerStop, WithAlpha(Blend(tint, Colors.Black, 0.35), GlassTransparency.ScaleBackingAlpha(0x76, transparency)), immediate);
        AnimateColor(CardBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.22), GlassTransparency.ScaleBackingAlpha(0x84, transparency)), immediate);
        AnimateColor(GlowPrimaryStop, WithAlpha(Blend(tint, Colors.White, 0.56), GlassTransparency.ScaleGlowAlpha(0x76, transparency)), immediate);
        AnimateColor(GlowSecondaryStop, WithAlpha(Blend(tint, Colors.White, 0.10), GlassTransparency.ScaleGlowAlpha(0x1C, transparency)), immediate);
        if (!_isMusicInfoMode)
        {
            ApplyPlaybackPillTint(tint, immediate);
        }
        AnimateColor(ExpandedTintTopStop, WithAlpha(Blend(tint, Colors.Black, 0.86), 0x18), immediate);
        AnimateColor(ExpandedTintMidStop, WithAlpha(Blend(tint, Colors.Black, 0.82), 0x2A), immediate);
        AnimateColor(ExpandedTintLowerStop, WithAlpha(Blend(tint, Colors.Black, 0.78), 0x76), immediate);
        AnimateColor(ExpandedTintBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.88), 0xE4), immediate);
        AnimateColor(ExpandedControlsTintMidStop, WithAlpha(Blend(tint, Colors.Black, 0.78), 0x78), immediate);
        AnimateColor(ExpandedControlsTintBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.88), 0xD8), immediate);
        AnimateBrushColor(MediaPanel.Background, WithAlpha(Blend(tint, Colors.Black, 0.45), GlassTransparency.ScaleOverlayScrimAlpha(0x30, transparency)), immediate);
        AnimateBrushColor(PlayerCardBorder.BorderBrush, WithAlpha(Blend(tint, Colors.White, 0.62), GlassTransparency.ScaleBorderAlpha(0xA5, transparency)), immediate);
        AnimateColor(LyricsTintTopStop, WithAlpha(Blend(tint, Colors.Black, 0.72), GlassTransparency.ScaleOverlayScrimAlpha(0xC6, transparency)), immediate);
        AnimateColor(LyricsTintMidStop, WithAlpha(Blend(tint, Colors.Black, 0.68), GlassTransparency.ScaleOverlayScrimAlpha(0xB8, transparency)), immediate);
        AnimateColor(LyricsTintBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.82), GlassTransparency.ScaleOverlayScrimAlpha(0xD3, transparency)), immediate);
        AnimateColor(FullscreenTintTopStop, WithAlpha(Blend(tint, Colors.Black, 0.70), 0xFF), immediate);
        AnimateColor(FullscreenTintMidStop, WithAlpha(Blend(tint, Colors.Black, 0.85), 0xFF), immediate);
        AnimateColor(FullscreenTintBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.95), 0xFF), immediate);
        AnimateColor(FullscreenGlowStop, WithAlpha(Blend(tint, Colors.White, 0.40), 0xFF), immediate);
    }

    private Color _lastMusicInfoTint = DefaultTint;

    private void MusicInfoPanel_TintChanged(Color tint)
    {
        _lastMusicInfoTint = tint;
        if (_isMusicInfoMode)
        {
            ApplyMusicInfoGlassTint(tint, immediate: false);
        }
    }

    private void ApplyMusicInfoGlassTint(Color tint, bool immediate)
    {
        var transparency = GetEffectiveGlassTransparency();
        if (_isMusicInfoMode)
        {
            ApplyPlaybackPillTint(ResolvePlayerTint(GetEffectivePlayerThemeColor(), tint, DefaultTint), immediate);
        }

        AnimateColor(MusicInfoLyricsTopStop, WithAlpha(Blend(tint, Colors.White, 0.18), GlassTransparency.ScaleBackingAlpha(0xA8, transparency)), immediate);
        AnimateColor(MusicInfoLyricsUpperStop, WithAlpha(Blend(tint, Colors.Black, 0.10), GlassTransparency.ScaleBackingAlpha(0x98, transparency)), immediate);
        AnimateColor(MusicInfoLyricsLowerStop, WithAlpha(Blend(tint, Colors.Black, 0.48), GlassTransparency.ScaleBackingAlpha(0xA8, transparency)), immediate);
        AnimateColor(MusicInfoLyricsBottomStop, WithAlpha(Blend(tint, Colors.Black, 0.68), GlassTransparency.ScaleBackingAlpha(0xB5, transparency)), immediate);
        AnimateColor(MusicInfoLyricsGlowStop, WithAlpha(Blend(tint, Colors.White, 0.58), GlassTransparency.ScaleGlowAlpha(0x70, transparency)), immediate);
        AnimateBrushColor(
            MusicInfoLyricsBorderBrush,
            WithAlpha(Blend(tint, Colors.White, 0.60), GlassTransparency.ScaleBorderAlpha(0x9B, transparency)),
            immediate);
    }

    private void ApplyPlaybackPillTint(Color tint, bool immediate = false)
    {
        // The idle glass has a blue-gray default, but no artwork hue to apply.
        var useOriginal = tint == DefaultTint && string.IsNullOrEmpty(GetEffectivePlayerThemeColor());
        var tintControls = _previewPlaybackTint ?? _settingsService.Settings.Appearance.TintPlaybackControls;
        _downloadTint = tintControls && !useOriginal ? tint : null;
        _playbackAccent.SetTint(_downloadTint, immediate || !IsLoaded);
        foreach (var popup in _transferPopups) popup.SetTint(_downloadTint);
        var transparency = GetEffectiveGlassTransparency();
        foreach (var pill in PlaybackPills)
        {
            AnimateColor(pill.TopStop, WithAlpha(Blend(tint, Colors.Black, 0.42), GlassTransparency.ScalePillBackingAlpha(0xA8, transparency)), immediate);
            AnimateColor(pill.UpperStop, WithAlpha(Blend(tint, Colors.Black, 0.56), GlassTransparency.ScalePillBackingAlpha(0x84, transparency)), immediate);
            AnimateColor(pill.CreaseStop, WithAlpha(Blend(tint, Colors.Black, 0.74), GlassTransparency.ScalePillBackingAlpha(0x7A, transparency)), immediate);
            AnimateColor(pill.BottomStop, WithAlpha(Blend(tint, Colors.Black, 0.50), GlassTransparency.ScalePillBackingAlpha(0x90, transparency)), immediate);
            AnimateBrushColor(
                pill.Rim,
                WithAlpha(Blend(tint, Colors.White, 0.38), GlassTransparency.ScaleBorderAlpha(0x74, transparency)),
                immediate);
        }
    }

    internal static Color ResolvePlayerTint(
        string? playerThemeColor,
        Color? artworkTint,
        Color defaultTint)
    {
        return AppearanceSettings.TryParsePlayerThemeColor(
            playerThemeColor,
            out var red,
            out var green,
            out var blue)
            ? Color.FromRgb(red, green, blue)
            : artworkTint ?? defaultTint;
    }

    internal static bool ShouldShowPlayerArtworkBackdrops(string? playerThemeColor)
    {
        return !AppearanceSettings.TryParsePlayerThemeColor(
            playerThemeColor,
            out _,
            out _,
            out _);
    }

    private string? _playerThemeColorPreview;
    private int? _glassTransparencyPreview;
    private bool? _previewPlaybackTint;

    internal void PreviewPlaybackTint(bool? enabled)
    {
        if (_previewPlaybackTint == enabled) return;
        _previewPlaybackTint = enabled;
        ApplyPlayerAppearance();
    }

    /// <summary>
    /// Settings-driven preview: overrides the saved theme color on the live
    /// player until called with null (picker closed without saving, settings
    /// window closed, or the color saved for real).
    /// </summary>
    internal void PreviewPlayerThemeColor(Color? color, bool automatic = false)
    {
        _playerThemeColorPreview = color is { } value
            ? AppearanceSettings.FormatPlayerThemeColor(value.R, value.G, value.B)
            : automatic ? string.Empty : null;
        ApplyPlayerAppearance();
        HandleLyricOffsetSettingsChanged();
    }

    /// <summary>
    /// Settings-driven preview: overrides the saved glass transparency on the
    /// live player, music information surfaces, and open glass tool windows until
    /// cleared with null on save or close.
    /// </summary>
    internal void PreviewGlassTransparency(int? transparency)
    {
        _glassTransparencyPreview = transparency is { } value
            ? AppearanceSettings.NormalizeGlassTransparency(value)
            : null;
        ApplyPlayerAppearance(immediate: true);
        foreach (var window in GetOpenGlassToolWindows())
        {
            window.PreviewGlassTransparency(_glassTransparencyPreview);
        }
    }

    private string GetEffectivePlayerThemeColor()
    {
        return _playerThemeColorPreview ?? _settingsService.Settings.Appearance.PlayerThemeColor;
    }

    private int GetEffectiveGlassTransparency()
    {
        return _glassTransparencyPreview ?? _settingsService.Settings.Appearance.EffectiveGlassTransparency;
    }

    private void ApplyGlassOverlayOpacities(int transparency)
    {
        BlurredArtImage.Opacity = GlassTransparency.ScaleBackdropOpacity(0.24, transparency);
        CompactGlassGlowOverlay.Opacity = GlassTransparency.ScaleGlowOpacity(0.20, transparency);
        CompactGlassGloss.Opacity = GlassTransparency.ScaleGlossOpacity(0.55, transparency);
        LyricsArtImage.Opacity = GlassTransparency.ScaleBackdropOpacity(0.34, transparency);
        LyricsGlassGlowOverlay.Opacity = GlassTransparency.ScaleGlowOpacity(0.24, transparency);
        LyricsGlassGloss.Opacity = GlassTransparency.ScaleGlossOpacity(0.16, transparency);
        MusicInfoLyricsBackdropImage.Opacity = GlassTransparency.ScaleBackdropOpacity(0.13, transparency);
        MusicInfoLyricsGlowOverlay.Opacity = GlassTransparency.ScaleGlowOpacity(0.40, transparency);
        MusicInfoLyricsGlossOverlay.Opacity = GlassTransparency.ScaleGlossOpacity(0.28, transparency);
    }

    private void ApplyPlayerAppearance(bool immediate = false)
    {
        var playerThemeColor = GetEffectivePlayerThemeColor();
        var transparency = GetEffectiveGlassTransparency();
        var backdropVisibility = ShouldShowPlayerArtworkBackdrops(playerThemeColor)
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateCompactBlurredArtVisibility();
        LyricsArtImage.Visibility = backdropVisibility;
        MusicInfoLyricsBackdropImage.Visibility = backdropVisibility;
        FullscreenBlurredArtImage.Visibility = backdropVisibility;

        ApplyGlassOverlayOpacities(transparency);
        MusicInfoPanel.SetGlassTransparency(transparency, immediate);

        var currentTintSource = _lastArtworkTintSource ?? Snapshot.CoverArt;
        _hasAppliedArtworkTint = false;
        _lastArtworkTintSource = null;
        ApplyArtworkTint(currentTintSource, immediate);
        ApplyMusicInfoGlassTint(_lastMusicInfoTint, immediate);
        SyncCompactLayoutForAppearanceSetting();
    }

    private void UpdateCompactBlurredArtVisibility()
    {
        BlurredArtImage.Visibility = !_musicInfoControlsOnlyPresentation && ShouldShowPlayerArtworkBackdrops(GetEffectivePlayerThemeColor())
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void AnimateColor(GradientStop stop, Color color, bool immediate = false)
    {
        if (immediate || !IsLoaded)
        {
            stop.BeginAnimation(GradientStop.ColorProperty, null);
            stop.Color = color;
            return;
        }

        stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation
        {
            To = color,
            Duration = TimeSpan.FromMilliseconds(520),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    private void AnimateBrushColor(Brush brush, Color color, bool immediate = false)
    {
        if (brush is not SolidColorBrush solidBrush)
        {
            return;
        }

        if (immediate || !IsLoaded)
        {
            solidBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            solidBrush.Color = color;
            return;
        }

        solidBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
        {
            To = color,
            Duration = TimeSpan.FromMilliseconds(520),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    private TimeSpan GetCurrentPosition()
    {
        if (!Snapshot.HasSession || Snapshot.Duration <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return _timelineStabilizer.GetPosition(DateTimeOffset.Now);
    }

    private static string CreateTimelineMediaKey(MediaSnapshot snapshot)
    {
        if (!snapshot.HasSession)
        {
            return string.Empty;
        }

        return string.Join(
            '\u001f',
            snapshot.SourceApp.Trim(),
            snapshot.Title.Trim(),
            snapshot.Artist.Trim(),
            snapshot.Album.Trim());
    }

    private async void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsControlDisabled(sender)) return;
        await _mediaService.TogglePlayPauseAsync();
    }

    private async void NextButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsControlDisabled(sender)) return;
        await _mediaService.NextAsync();
    }

    private async void PreviousButton_Click(object sender, RoutedEventArgs e)
    {
        if (IsControlDisabled(sender)) return;
        await _mediaService.PreviousAsync();
    }

    private async void TaskbarPlayPauseButton_Click(object? sender, EventArgs e)
    {
        if (!TaskbarPlayPauseButton.IsEnabled || !Snapshot.HasSession) return;
        await _mediaService.TogglePlayPauseAsync();
    }

    private async void TaskbarNextButton_Click(object? sender, EventArgs e)
    {
        if (!TaskbarNextButton.IsEnabled || !Snapshot.HasSession) return;
        await _mediaService.NextAsync();
    }

    private async void TaskbarPreviousButton_Click(object? sender, EventArgs e)
    {
        if (!TaskbarPreviousButton.IsEnabled || !Snapshot.HasSession) return;
        await _mediaService.PreviousAsync();
    }

    private void TopmostButton_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Settings.Behavior.AlwaysOnTop =
            !_settingsService.Settings.Behavior.AlwaysOnTop;
        _settingsService.Save(_settingsService.Settings);
    }

    private void SetTopmostUi()
    {
        SetStartup(
            _settingsService.Settings.Behavior.StartWithWindows,
            _settingsService.Settings.Behavior.StartWithWindowsInTray);

        var alwaysOnTop = _settingsService.Settings.Behavior.AlwaysOnTop;
        TopmostButton.Opacity = alwaysOnTop
            ? 1
            : UsesFloatingControls
                ? 0.55
                : 0.45;
        TopmostButton.ToolTip = alwaysOnTop ? Loc.Get("AlwaysOnTop") : Loc.Get("NormalWindow");
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isMinimizing)
        {
            return;
        }

        ResetCompactBurnDisc();
        CloseMusicInfoMode(animate: false, restorePreviousMode: false);
        _isMinimizing = true;
        SetExpandedMode(false);

        var duration = TimeSpan.FromMilliseconds(150);
        var easing = new CubicEase { EasingMode = EasingMode.EaseIn };
        WindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);
        WindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);
        var fade = new DoubleAnimation(0, duration) { EasingFunction = easing };
        fade.Completed += (_, _) =>
        {
            MinimizeNativeWindow();
            ResetAfterMinimizeAnimation();
        };
        RootCard.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void MinimizeNativeWindow()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            ShowWindow(handle, SwMinimize);
        }
        else
        {
            SystemCommands.MinimizeWindow(this);
        }
    }

    private void ResetAfterMinimizeAnimation()
    {
        RootCard.BeginAnimation(OpacityProperty, null);
        WindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        WindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        RootCard.Opacity = 1;
        WindowScale.ScaleX = 1;
        WindowScale.ScaleY = 1;
    }

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if ((_isResizingPlayer || _isFullscreen || _isLeavingFullscreen) && WindowState != WindowState.Minimized)
        {
            // The Information controls may already be transparent when we
            // maximize. Resetting the root here would flash them back on.
            if (!_isMusicInfoMode) ResetAfterMinimizeAnimation();
            _isMinimizing = false;
            return;
        }
        if (WindowState == WindowState.Minimized)
        {
            CloseMusicInfoMode(animate: false, restorePreviousMode: false);
            ResetCompactBurnDisc();
        }
        else
        {
            _isMinimizing = false;
            ResetAfterMinimizeAnimation();
            if (UsesFloatingControls)
            {
                SetCompactHoverControlsVisible(ShouldKeepCompactHoverControlsOpen(), animate: false);
            }
            PlayOpenAnimation();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        PlayCloseAnimation();
    }

    private void PlayCloseAnimation()
    {
        if (_isClosing
            || _isWaitingForSettingsWindowClose
            || _isWaitingForBurningWindowClose
            || _isWaitingForArtistPhotoPreviewWindowClose)
        {
            return;
        }

        if (_settingsWindow?.WarnIfGlobeApprovalPreventsClose() == true)
        {
            _isExitingFromTray = false;
            return;
        }

        if (!ShouldCloseToTray())
        {
            _isExitingFromTray = true;
        }

        if (!ShouldCloseToTray() && _settingsWindow is { } settingsWindow)
        {
            _isWaitingForSettingsWindowClose = true;
            settingsWindow.PrepareForCloseRequest();
            settingsWindow.Close();
            return;
        }

        if (!ShouldCloseToTray() && _burningWindow is { } burningWindow)
        {
            _isWaitingForBurningWindowClose = true;
            if (_isBurningWindowHiddenByDiscRemoval)
            {
                CancelBurnDiscReading();
                _isBurnPresentationDetached = false;
                _isBurningWindowHiddenByDiscRemoval = false;
                RefreshCompactBurnPresentation();
            }
            burningWindow.PrepareForCloseRequest();
            burningWindow.Close();
            return;
        }

        if (!ShouldCloseToTray() && _artistPhotoPreviewWindow is { IsClosed: false } photoPreviewWindow)
        {
            _isWaitingForArtistPhotoPreviewWindowClose = true;
            photoPreviewWindow.PrepareForCloseRequest();
            photoPreviewWindow.Close();
            return;
        }

        if (_isFullscreen || !IsVisible)
        {
            if (ShouldCloseToTray())
            {
                if (IsVisible)
                {
                    HideToTray();
                }

                return;
            }

            _allowClose = true;
            Close();
            return;
        }

        CloseMusicInfoMode(animate: false, restorePreviousMode: false);
        _isClosing = true;

        var duration = TimeSpan.FromMilliseconds(155);
        var easing = new CubicEase { EasingMode = EasingMode.EaseIn };
        WindowScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);
        WindowScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);

        var fade = new DoubleAnimation(0, duration) { EasingFunction = easing };
        fade.Completed += (_, _) =>
        {
            if (ShouldCloseToTray())
            {
                HideToTray();
                return;
            }

            _allowClose = true;
            Close();
        };
        RootCard.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMoveSafely();
        }
    }

    private void DragSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMoveSafely();
        }
    }

    private void DragMoveSafely()
    {
        if (_isMusicInfoTransitioning || _isMusicInfoLyricsTransitioning)
        {
            return;
        }

        var leftBeforeDrag = Left;
        var topBeforeDrag = Top;
        try
        {
            DragMove();
            if (_isLyricsMode && (Math.Abs(Left - leftBeforeDrag) > 0.5 || Math.Abs(Top - topBeforeDrag) > 0.5))
            {
                _lyricsReturnCardOrigin = null;
            }
            if (_isMusicInfoMode)
            {
                _musicInfoWorkArea = GetCurrentMonitorWorkArea();
                if (_isMusicInfoLyricsVisible)
                {
                    _wasMusicInfoLyricsWindowDragged |= Math.Abs(Left - leftBeforeDrag) > 0.5;
                    var placement = CalculateMusicInfoLyricsPlacement(preserveWindowLeft: true);
                    FinalizeMusicInfoWindowLeft(placement.WindowLeft);
                    _musicInfoLyricsWindowLeftWhenOpen = placement.WindowLeft;
                    _musicInfoLyricsRestingTranslateX = placement.PanelTranslateX;
                    ApplyMusicInfoLyricsDockingChrome();
                    FreezeMusicInfoLyricsRevealClip(
                        PrepareMusicInfoLyricsRevealClip(GetMusicInfoLyricsFullClipRect()),
                        GetMusicInfoLyricsFullClipRect());
                    SetMusicInfoLyricsRestingLayer();
                    MusicInfoLyricsPanelTranslate.BeginAnimation(TranslateTransform.XProperty, null);
                    MusicInfoLyricsPanelTranslate.X = _musicInfoLyricsRestingTranslateX;
                }
                var anchor = new Point(Left + MusicInfoPlayerOffsetX * _musicInfoScale,
                    Top + MusicInfoPlayerOffsetY * _musicInfoScale);
                var delta = anchor - _musicInfoCompactBounds.Location;
                _preFullscreenLeft += delta.X;
                _preFullscreenTop += delta.Y;
                var dpi = VisualTreeHelper.GetDpi(this);
                _fullscreenReturnArtScreen.Offset(delta.X * dpi.DpiScaleX, delta.Y * dpi.DpiScaleY);
                _musicInfoCompactBounds = new Rect(anchor, new Size(CompactWidth, CompactHeight));
                ApplyMusicInfoWindowRegion();
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void ProgressSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_progressSliderUpdating
            || !_seekSliderInteraction.IsPointerDown
            || sender is not Slider slider
            || !ReferenceEquals(_seekSliderInteraction.ActiveSlider, slider))
        {
            return;
        }

        _progressSliderUpdating = true;
        try
        {
            foreach (var progressSlider in ProgressSliders)
            {
                if (!ReferenceEquals(progressSlider, slider))
                {
                    SetSliderValueIfChanged(progressSlider, e.NewValue);
                }
            }
        }
        finally
        {
            _progressSliderUpdating = false;
        }

        ShowSliderToolTip(_seekSliderInteraction, slider, includeSeekPosition: true);
        UpdateTimelineUi();
    }

    private static void SetSliderValueFromPointer(Slider slider, MouseEventArgs e)
    {
        slider.ApplyTemplate();
        double value;
        if (slider.Template.FindName("PART_Track", slider)
            is System.Windows.Controls.Primitives.Track track)
        {
            value = track.ValueFromPoint(e.GetPosition(track));
        }
        else if (slider.ActualWidth > 1)
        {
            var ratio = Math.Clamp(e.GetPosition(slider).X / slider.ActualWidth, 0, 1);
            value = slider.Minimum + ((slider.Maximum - slider.Minimum) * ratio);
        }
        else
        {
            return;
        }

        if (!double.IsNaN(value) && !double.IsInfinity(value))
        {
            slider.Value = Math.Clamp(value, slider.Minimum, slider.Maximum);
        }
    }

    private static bool IsPointerOverSliderThumb(MouseButtonEventArgs e, Slider slider)
    {
        var current = e.OriginalSource as DependencyObject;
        while (current is Visual or Visual3D)
        {
            if (current is System.Windows.Controls.Primitives.Thumb)
            {
                return true;
            }

            if (ReferenceEquals(current, slider))
            {
                break;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private static bool IsVisualDescendantOf(DependencyObject descendant, DependencyObject ancestor)
    {
        var current = descendant;
        while (current is Visual or Visual3D)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private async Task CompleteSeekAsync(Slider slider)
    {
        var interaction = _seekSliderInteraction;
        if (!interaction.IsPointerDown || !ReferenceEquals(interaction.ActiveSlider, slider))
        {
            return;
        }

        var target = TimeSpan.FromSeconds(slider.Value);
        EndSliderPointerInteraction(interaction, slider, releaseNativeCapture: false);
        ShowSliderToolTip(interaction, slider, includeSeekPosition: true);
        BeginSliderToolTipLinger(interaction);
        await SeekToPositionAsync(target);
    }

    private async Task SeekToPositionAsync(TimeSpan target)
    {
        if (!Snapshot.HasSession || !Snapshot.CanSeek || Snapshot.Duration <= TimeSpan.Zero)
        {
            return;
        }

        target = TimeSpan.FromSeconds(Math.Clamp(
            target.TotalSeconds,
            0,
            Snapshot.Duration.TotalSeconds));
        var requestGeneration = ++_seekRequestGeneration;
        var seekStartedAt = DateTimeOffset.Now;
        _timelineStabilizer.BeginSeek(
            CreateTimelineMediaKey(Snapshot),
            target,
            Snapshot.Duration,
            Snapshot.IsPlaying,
            seekStartedAt,
            Snapshot.PlaybackRate);
        _discordRichPresenceService.UpdatePlayback(_latestRawSnapshot, target, seekStartedAt);
        PrepareLyricsForExplicitSeek(target);
        UpdateTimelineUi();

        var accepted = false;
        try
        {
            accepted = await _mediaService.SeekAsync(target);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Unable to seek the active media session: {ex}");
        }

        if (requestGeneration != _seekRequestGeneration || accepted)
        {
            return;
        }

        var rejectedAt = DateTimeOffset.Now;
        _timelineStabilizer.RejectPendingSeek(rejectedAt);
        _discordRichPresenceService.UpdatePlayback(
            _latestRawSnapshot,
            _timelineStabilizer.GetPosition(rejectedAt),
            rejectedAt);
        UpdateTimelineUi();
    }

    private void PrepareLyricsForExplicitSeek(TimeSpan target)
    {
        _lastLyricsPosition = GetEffectiveLyricPosition(target);
        _isUserBrowsingLyrics = false;
        _isUserBrowsingFullscreenLyrics = false;
        _isUserBrowsingMusicInfoLyrics = false;
        _fullscreenLyricsInactivityTimer.Stop();
        ClearPausedScrollLighting();
        StopLyricsScrollAnimation();
        StopMusicInfoLyricsScrollAnimation();
        if (Lyrics.Status == LyricsStatus.Synced)
        {
            _activeLyricIndex = -1;
            _activeFullscreenLyricIndex = -1;
            _activeMusicInfoLyricIndex = -1;
            _activeLyricWaitIndicatorIndex = -1;
            _activeFullscreenLyricWaitIndicatorIndex = -1;
            _activeMusicInfoLyricWaitIndicatorIndex = -1;
            ApplyLyricBlockVisualState(-1);
            ApplyLyricBlockVisualState(-1, isFullscreen: true);
            ApplyMusicInfoLyricBlockVisualState(-1);
        }
    }

    private void RenderSyncedLyrics(
        Panel panel,
        ICollection<TextBlock> blocks,
        ICollection<LyricVisual> visuals,
        ICollection<LyricWaitIndicator> waitIndicators,
        bool isFullscreen)
    {
        var duetInset = Lyrics.HasSecondaryVocals
            ? (isFullscreen ? FullscreenLyricsDuetInset : RegularLyricsDuetInset)
            : 0;
        for (var i = 0; i < Lyrics.SyncedLines.Count; i++)
        {
            var line = Lyrics.SyncedLines[i];
            var previousLineTime = i == 0 ? TimeSpan.Zero : Lyrics.SyncedLines[i - 1].Time;
            AddLyricWaitIndicatorIfNeeded(
                i,
                previousLineTime,
                line.Time,
                panel,
                waitIndicators,
                isFullscreen,
                isSecondaryVocal: line.IsSecondaryVocal);
            var block = AddHighlightedLyricBlock(
                panel,
                blocks,
                visuals,
                line.Text,
                isFullscreen ? 38 : 22,
                isFullscreen ? 0.35 : 0.30,
                isFullscreen ? new Thickness(0, 22, 0, 22) : new Thickness(0, 13, 0, 13),
                isFullscreen ? Color.FromRgb(150, 158, 158) : Color.FromRgb(124, 132, 132),
                line,
                duetInset);
            ConfigureSyncedLyricBlock(block, line.Time);
        }
    }

    private void ConfigureSyncedLyricBlock(TextBlock block, TimeSpan timestamp)
    {
        block.Tag = timestamp;
        block.Background = Brushes.Transparent;
        block.MouseLeftButtonDown += SyncedLyricLine_MouseLeftButtonDown;
        block.MouseLeftButtonUp += SyncedLyricLine_MouseLeftButtonUp;
        UpdateSyncedLyricBlockSeekability(block, Snapshot);
    }

    private void UpdateSyncedLyricLineSeekability(MediaSnapshot snapshot)
    {
        foreach (var block in _lyricBlocks
                     .Concat(_fullscreenLyricBlocks)
                     .Concat(_musicInfoLyricBlocks))
        {
            UpdateSyncedLyricBlockSeekability(block, snapshot);
        }
    }

    private void UpdateSyncedLyricBlockSeekability(TextBlock block, MediaSnapshot snapshot)
    {
        var canSeek = block.Tag is TimeSpan timestamp
            && CanSeekToSyncedLyric(snapshot, timestamp);
        block.Cursor = canSeek ? Cursors.Hand : Cursors.Arrow;
    }

    private bool CanSeekToSyncedLyric(MediaSnapshot snapshot, TimeSpan timestamp)
    {
        var seekTarget = GetLyricSeekTarget(timestamp);
        return snapshot.HasSession
            && snapshot.CanSeek
            && snapshot.Duration > TimeSpan.Zero
            && seekTarget >= TimeSpan.Zero
            && seekTarget <= snapshot.Duration;
    }

    private void SyncedLyricLine_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBlock { Tag: TimeSpan timestamp }
            && CanSeekToSyncedLyric(Snapshot, timestamp))
        {
            e.Handled = true;
        }
    }

    private async void SyncedLyricLine_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBlock { Tag: TimeSpan timestamp }
            || !CanSeekToSyncedLyric(Snapshot, timestamp))
        {
            return;
        }

        e.Handled = true;
        await SeekToPositionAsync(GetLyricSeekTarget(timestamp));
    }

    private void RenderPlainLyrics(Panel panel, ICollection<TextBlock> blocks, bool isFullscreen)
    {
        foreach (var line in Lyrics.PlainLines)
        {
            AddLyricBlock(
                panel,
                blocks,
                line,
                isFullscreen ? 32 : 19,
                isFullscreen ? 0.70 : 0.76,
                isFullscreen ? new Thickness(0, 22, 0, 22) : new Thickness(0, 13, 0, 13),
                isFullscreen ? Color.FromRgb(150, 158, 158) : Color.FromRgb(124, 132, 132));
        }

        if (!isFullscreen)
        {
            SetPlainLyricStyle(blocks);
        }

        ApplyPlainLyricPlaybackState(
            blocks,
            isFullscreen,
            isDimmed: IsLyricSurfaceDimmed(isFullscreen ? LyricSurface.Fullscreen : LyricSurface.Regular),
            animate: false);
    }

    private static string FormatTime(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
        {
            time = TimeSpan.Zero;
        }

        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    // ───── Volume Control ─────

    // The controls adjust the playing app's own level (its Windows volume mixer
    // entry), not the system output. With no audio session for that app they stay
    // visible but disabled until one appears.

    private bool _volumeUpdating;

    private void InitializeVolume()
    {
        SyncVolumeControls();
    }

    private void VolumeService_Changed(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _volumeService.RefreshIfStale();
            SyncVolumeControls();
        });
    }

    /// <summary>Reflects the app's current level, mute and availability in every volume control.</summary>
    private void SyncVolumeControls()
    {
        var available = Snapshot.HasSession && _volumeService.IsAvailable;
        foreach (var pill in PlaybackPills)
        {
            pill.VolumeButton.Visibility = Snapshot.HasSession ? Visibility.Visible : Visibility.Collapsed;
            pill.VolumeButton.IsEnabled = available;
            pill.VolumeSlider.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            if (!available)
            {
                pill.VolumeButton.ToolTip = Loc.Get("VolumeUnavailableForThisApp");
            }
        }

        if (!available) return;

        if (!_volumeSliderInteraction.IsPointerDown)
        {
            _volumeUpdating = true;
            var vol = GetDisplayedVolumeValue();
            foreach (var slider in VolumeSliders)
            {
                slider.Value = vol;
            }

            _volumeUpdating = false;
        }

        UpdateVolumeIcon();
        RefreshAllVolumeToolTips();
    }

    private void VolumeButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_volumeService.IsAvailable) return;
        _volumeService.ToggleMute();
        _volumeUpdating = true;
        var vol = GetDisplayedVolumeValue();
        foreach (var slider in VolumeSliders)
        {
            slider.Value = vol;
        }

        _volumeUpdating = false;
        UpdateVolumeIcon();
        RefreshAllVolumeToolTips();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_volumeUpdating || !_volumeService.IsAvailable) return;
        _volumeUpdating = true;
        var val = e.NewValue;
        _volumeService.Volume = (float)(val / 100.0);
        if (val <= 0)
        {
            _volumeService.IsMuted = true;
        }
        else if (_volumeService.IsMuted)
        {
            _volumeService.IsMuted = false;
        }
        
        foreach (var slider in VolumeSliders)
        {
            if (!ReferenceEquals(sender, slider))
            {
                slider.Value = val;
            }
        }
            
        _volumeUpdating = false;
        UpdateVolumeIcon();
        RefreshAllVolumeToolTips();
        if (_volumeSliderInteraction.IsPointerDown
            && sender is Slider activeSlider
            && ReferenceEquals(_volumeSliderInteraction.ActiveSlider, activeSlider))
        {
            ShowSliderToolTip(_volumeSliderInteraction, activeSlider, includeSeekPosition: false);
        }
    }

    private void RefreshAllVolumeToolTips()
    {
        foreach (var slider in VolumeSliders)
        {
            UpdateVolumeToolTip(slider);
        }
    }

    private double GetDisplayedVolumeValue()
    {
        return _volumeService.IsMuted ? 0 : _volumeService.Volume * 100;
    }

    private void UpdateVolumeIcon()
    {
        foreach (var pill in PlaybackPills)
        {
            pill.SetVolumeIcon(CompactPill.VolumeSlider.Value, _volumeService.IsMuted);
        }
    }

    // ───── Last.fm Info ─────

    private void RefreshLastFmForSnapshot(MediaSnapshot snapshot, bool force = false)
    {
        var query = LastFmMetadataCleaner.CreateQuery(snapshot);
        var isLikelySong = LastFmMetadataCleaner.IsLikelySong(snapshot, query, out _);
        var key = snapshot.HasSession && _lastFmService.IsConfigured && isLikelySong
            ? CreateLastFmLookupKey(query)
            : string.Empty;
        if (!force && key == _lastFmTrackKey) return;
        _lastFmTrackKey = key;
        _lastFmLookupCompletedKey = string.Empty;

        _lastFmCts?.Cancel();
        CurrentLastFmInfo = null;

        if (!_lastFmService.IsConfigured
            || !snapshot.HasSession
            || !isLikelySong)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _lastFmCts = cts;

        // Keep the full playback key even if Last.fm is queried under one credit.
        if (IsLastFmScrobblingOn && _settingsService.Settings.Scrobbling.FirstArtistOnly)
        {
            query = query with { ArtistName = ScrobblingPolicy.FirstArtist(query.ArtistName) };
        }

        _ = Task.Run(async () =>
        {
            var info = await _lastFmService.GetTrackInfoAsync(query, cts.Token);
            if (cts.Token.IsCancellationRequested) return;
            Dispatcher.Invoke(() =>
            {
                if (cts.Token.IsCancellationRequested) return;
                _lastFmLookupCompletedKey = key;
                if (info is not null)
                {
                    CurrentLastFmInfo = info;
                }
                UpdateScrobblingForSnapshot(Snapshot, force: true);
            });
        }, cts.Token);
    }

    private static string CreateLastFmLookupKey(LastFmTrackQuery query)
    {
        return $"{query.ArtistName.Trim().ToLowerInvariant()}|{query.TrackName.Trim().ToLowerInvariant()}";
    }

    // A play goes to every target that is on: globe's listening history
    // (linked, and "Send what I play to globe" on), a ListenBrainz-compatible
    // server (connected in Settings → Scrobbling, and "Send what I play" on)
    // and Last.fm (its own scrobbling, a working key, and only songs Last.fm
    // knows). The song's names are Last.fm's corrected ones when it has them,
    // the player's own otherwise, so the others never wait on Last.fm.
    private bool IsLastFmScrobblingOn =>
        _settingsService.Settings.LastFm.ScrobblingEnabled
        && _lastFmService.IsScrobblingEnabled
        && !_lastFmService.IsKeyRefused;

    private bool IsGlobeListeningOn =>
        _settingsService.Settings.Social.SendPlaysToGlobe
        && _globeConnectionService.State.IsLinked;

    private bool IsListenBrainzOn =>
        _listenBrainzService.HasSendingConnection;

    private void UpdateScrobblingForSnapshot(MediaSnapshot snapshot, bool force = false)
    {
        MaybeFlushGlobeListens();
        MaybeFlushListenBrainzListens();
        var lastFmOn = IsLastFmScrobblingOn;
        var globeOn = IsGlobeListeningOn;
        var listenBrainzOn = IsListenBrainzOn;
        if (!lastFmOn && !globeOn && !listenBrainzOn)
        {
            ResetScrobblingState();
            SetScrobblingStatus(_lastFmService.IsKeyRefused
                ? Loc.Get("ScrobblingMessage", LastFmService.KeyRefusedMessage)
                : Loc.Get("ScrobblingOff"));
            return;
        }

        var query = LastFmMetadataCleaner.CreateQuery(snapshot);
        if (!LastFmMetadataCleaner.IsLikelySong(snapshot, query, out var skipReason))
        {
            ResetScrobblingState();
            SetScrobblingStatus(Loc.Get("ScrobblingSkipped", skipReason));
            return;
        }

        var lookupKey = CreateLastFmLookupKey(query);
        if (_scrobbleState is not null && _scrobbleState.LookupKey != lookupKey)
        {
            ResetScrobblingState();
        }

        if (!snapshot.IsPlaying)
        {
            PauseScrobblingState();
            SetScrobblingStatus(_scrobbleState is null ? Loc.Get("ScrobblingWaiting") : Loc.Get("ScrobblingPaused"));
            return;
        }

        var settings = _settingsService.Settings.Scrobbling;
        var now = DateTimeOffset.Now;
        _scrobbleState ??= new ScrobblePlaybackState(lookupKey, CreatePlayerTrack(query, snapshot),
            EstimateTrackStartedAt(snapshot, now));
        if (settings.UseAppleMusicDuration && !_scrobbleState.DurationRequested)
        {
            _scrobbleState.DurationRequested = true;
            _ = ResolveScrobbleDurationAsync(_scrobbleState,
                LastFmMetadataCleaner.CreateQuery(AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot)),
                snapshot.Duration);
        }

        // Count actual playback while both sources resolve, including on a slow connection.
        AccumulateScrobblePlayTime(_scrobbleState, snapshot, now);
        if (_scrobbleState.DurationLookup is not null
            && _scrobbleState.ObservedPlayTime >= TimeSpan.FromSeconds(settings.MaximumWaitSeconds)
            && (snapshot.Duration > TimeSpan.Zero || CurrentLastFmInfo?.Duration > TimeSpan.Zero))
        {
            // A short user-selected wait can expire before the optional lookup.
            _scrobbleState.DurationLookup.Cancel();
            _scrobbleState.DurationLookup = null;
        }
        var lastFmLookupPending = _lastFmService.IsConfigured
            && !_lastFmService.IsKeyRefused
            && _lastFmLookupCompletedKey != lookupKey;
        if ((CurrentLastFmInfo is null && lastFmLookupPending) || _scrobbleState.DurationLookup is not null)
        {
            SetScrobblingStatus(Loc.Get("ScrobblingCheckingTrack"));
            return;
        }

        var lastFmKnowsTrack = CurrentLastFmInfo is not null;
        if (!_scrobbleState.TrackResolved)
        {
            _scrobbleState.Track = ScrobblingPolicy.PrepareTrack(
                CurrentLastFmInfo ?? CreatePlayerTrack(query, snapshot), settings,
                snapshot.Duration, _scrobbleState.AppleDuration);
            _scrobbleState.TrackResolved = _scrobbleState.Duration > TimeSpan.Zero;
        }
        if (_scrobbleState.Duration < TimeSpan.FromSeconds(30))
        {
            SetScrobblingStatus(Loc.Get("ScrobblingSkippedTooShort"));
            return;
        }
        _trayNowPlayingTrackName = _scrobbleState.Track.TrackName;

        var sendToLastFm = lastFmOn && lastFmKnowsTrack;
        if (sendToLastFm && !_scrobbleState.LastFmNowPlayingSent)
        {
            _scrobbleState.LastFmNowPlayingSent = true;
            SendNowPlayingAsync(_scrobbleState);
        }

        if (globeOn && !_scrobbleState.GlobeNowPlayingSent)
        {
            _scrobbleState.GlobeNowPlayingSent = true;
            SendGlobeNowPlaying(_scrobbleState);
        }

        if (listenBrainzOn)
        {
            SendListenBrainzNowPlayingToPending(_scrobbleState);
        }

        var threshold = ScrobblingPolicy.Threshold(_scrobbleState.Duration, settings);
        if (_scrobbleState.ObservedPlayTime < threshold)
        {
            var remaining = threshold - _scrobbleState.ObservedPlayTime;
            SetScrobblingStatus(Loc.Get("ScrobblingRemaining", FormatTime(remaining)));
            return;
        }

        if (globeOn && !_scrobbleState.GlobeQueued)
        {
            _scrobbleState.GlobeQueued = true;
            QueueGlobeListen(_scrobbleState);
            RecordLocalHistory(_scrobbleState);
        }

        if (listenBrainzOn && QueueListenBrainzListenToPending(_scrobbleState))
        {
            RecordLocalHistory(_scrobbleState);
        }

        if (sendToLastFm && !_scrobbleState.ScrobbleSubmitStarted)
        {
            SubmitScrobbleAsync(_scrobbleState);
            return;
        }

        SetScrobblingStatus(Loc.Get("ScrobbledTrack", _scrobbleState.Track.TrackName));
    }

    /// <summary>The song as the player names it, for when Last.fm does not know it or is not used.</summary>
    private static LastFmTrackInfo CreatePlayerTrack(LastFmTrackQuery query, MediaSnapshot snapshot)
    {
        return new LastFmTrackInfo(
            TrackName: query.TrackName.Trim(),
            ArtistName: query.ArtistName.Trim(),
            Url: string.Empty,
            AlbumName: query.AlbumName.Trim(),
            Duration: snapshot.Duration);
    }

    private void SendNowPlayingAsync(ScrobblePlaybackState state)
    {
        var cts = ResetLastFmScrobbleCancellation();
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _lastFmService.UpdateNowPlayingAsync(state.Track, cts.Token);
                if (cts.Token.IsCancellationRequested) return;

                Dispatcher.Invoke(() =>
                {
                    if (ReferenceEquals(_scrobbleState, state) && !result.IsSuccess)
                    {
                        SetScrobblingStatus(result.Message);
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
        }, cts.Token);
    }

    private void SubmitScrobbleAsync(ScrobblePlaybackState state)
    {
        if (state.ScrobbleSubmitStarted)
        {
            return;
        }

        state.ScrobbleSubmitStarted = true;
        SetScrobblingStatus(Loc.Get("ScrobblingSubmitting"));
        var cts = ResetLastFmScrobbleCancellation();

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _lastFmService.ScrobbleAsync(state.Track, state.StartedAt, cts.Token);
                if (cts.Token.IsCancellationRequested) return;

                Dispatcher.Invoke(() =>
                {
                    if (!ReferenceEquals(_scrobbleState, state))
                    {
                        return;
                    }

                    state.ScrobbleSubmitted = result.IsSuccess;
                    if (result.IsSuccess)
                    {
                        RecordLocalHistory(state);
                    }

                    SetScrobblingStatus(result.IsSuccess
                        ? Loc.Get("ScrobbledTrack", state.Track.TrackName)
                        : result.Message);
                });
            }
            catch (OperationCanceledException)
            {
            }
        }, cts.Token);
    }

    /// <summary>The play in Mystral's own history, once, whichever target took it first.</summary>
    private static void RecordLocalHistory(ScrobblePlaybackState state)
    {
        if (state.HistoryRecorded)
        {
            return;
        }

        state.HistoryRecorded = true;
        LocalScrobbleCacheService.Instance.AddRecord(new ScrobbleRecord
        {
            Title = state.Track.TrackName,
            Artist = state.Track.ArtistName,
            Album = state.Track.AlbumName,
            Timestamp = state.StartedAt.ToUnixTimeSeconds(),
            Duration = (int)state.Duration.TotalSeconds
        });
    }

    // ───── globe's listening history ─────

    private static readonly TimeSpan GlobeListenFlushInterval = TimeSpan.FromMinutes(5);
    private DateTimeOffset _lastGlobeListenFlushAt = DateTimeOffset.MinValue;

    private void QueueGlobeListen(ScrobblePlaybackState state)
    {
        _globeListenQueue.Enqueue(new GlobeListen(
            state.Track.ArtistName,
            state.Track.TrackName,
            state.Track.AlbumName ?? string.Empty,
            state.StartedAt.ToUnixTimeSeconds(),
            (int)Math.Round(state.Duration.TotalSeconds)));
        FlushGlobeListens();
    }

    /// <summary>Plays still waiting (globe was unreachable) go again every few minutes.</summary>
    private void MaybeFlushGlobeListens()
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastGlobeListenFlushAt < GlobeListenFlushInterval || !_globeConnectionService.State.IsLinked)
        {
            return;
        }

        FlushGlobeListens();
    }

    private void FlushGlobeListens()
    {
        _lastGlobeListenFlushAt = DateTimeOffset.UtcNow;
        _ = Task.Run(async () =>
        {
            try
            {
                await _globeListenQueue.FlushAsync(
                    async (batch, ct) => await _globeConnectionService.SubmitListensAsync(batch, ct));
            }
            catch (Exception)
            {
                // The queue keeps whatever was not sent for the next try.
            }
        });
    }

    /// <summary>Shows the song on globe while it plays; null clears it.</summary>
    private void SendGlobeNowPlaying(ScrobblePlaybackState? state)
    {
        var track = state is null
            ? null
            : new GlobeNowPlaying(
                state.Track.ArtistName,
                state.Track.TrackName,
                state.Track.AlbumName ?? string.Empty,
                (int)Math.Round(state.Duration.TotalSeconds));
        _ = Task.Run(async () =>
        {
            try
            {
                await _globeConnectionService.SetNowPlayingAsync(track);
            }
            catch (Exception)
            {
                // Now playing is a nicety: it lapses on its own on globe.
            }
        });
    }

    // ───── ListenBrainz-compatible servers (Settings → Scrobbling) ─────

    private static readonly TimeSpan ListenBrainzFlushInterval = TimeSpan.FromMinutes(5);
    private DateTimeOffset _lastListenBrainzFlushAt = DateTimeOffset.MinValue;

    private bool QueueListenBrainzListenToPending(ScrobblePlaybackState state)
    {
        var listen = new ListenBrainzListen(
            state.Track.ArtistName,
            state.Track.TrackName,
            state.Track.AlbumName ?? string.Empty,
            state.StartedAt.ToUnixTimeSeconds(),
            (int)Math.Round(state.Duration.TotalSeconds));
        var enqueuedAny = false;
        foreach (var connection in _listenBrainzService.Connections)
        {
            if (!connection.IsConnected || !connection.SendPlays)
            {
                continue;
            }

            if (!state.ListenBrainzQueuedIds.Add(connection.ConnectionId))
            {
                continue;
            }

            if (_listenBrainzService.EnqueueFor(connection.ConnectionId, listen))
            {
                enqueuedAny = true;
            }
        }

        if (enqueuedAny && _listenBrainzService.HasAnySendableConnection)
        {
            FlushListenBrainzListens();
        }

        return enqueuedAny;
    }

    /// <summary>Plays still waiting (any server was unreachable) go again every few minutes.</summary>
    private void MaybeFlushListenBrainzListens()
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastListenBrainzFlushAt < ListenBrainzFlushInterval || !_listenBrainzService.HasAnySendableConnection)
        {
            return;
        }

        FlushListenBrainzListens();
    }

    private void FlushListenBrainzListens()
    {
        _lastListenBrainzFlushAt = DateTimeOffset.UtcNow;
        _ = Task.Run(async () =>
        {
            try
            {
                await _listenBrainzService.FlushAsync();
            }
            catch (Exception)
            {
                // Each queue keeps whatever was not sent for the next try.
            }
        });
    }

    /// <summary>Shows the song on every enabled server that has not received it yet.</summary>
    private void SendListenBrainzNowPlayingToPending(ScrobblePlaybackState state)
    {
        var pendingIds = new List<string>();
        foreach (var connection in _listenBrainzService.Connections)
        {
            if (connection.CanSend
                && connection.SendPlays
                && state.ListenBrainzNowPlayingSentIds.Add(connection.ConnectionId))
            {
                pendingIds.Add(connection.ConnectionId);
            }
        }

        if (pendingIds.Count == 0)
        {
            return;
        }

        var track = new ListenBrainzNowPlaying(
            state.Track.ArtistName,
            state.Track.TrackName,
            state.Track.AlbumName ?? string.Empty,
            (int)Math.Round(state.Duration.TotalSeconds));
        _ = Task.Run(async () =>
        {
            foreach (var connectionId in pendingIds)
            {
                await _listenBrainzService.SetPlayingNowForAsync(connectionId, track);
            }
        });
    }

    private CancellationTokenSource ResetLastFmScrobbleCancellation()
    {
        _lastFmScrobbleCts?.Cancel();
        _lastFmScrobbleCts?.Dispose();
        _lastFmScrobbleCts = new CancellationTokenSource();
        return _lastFmScrobbleCts;
    }

    private void ResetScrobblingState()
    {
        // A song left before it counted no longer shows as playing on globe.
        if (_scrobbleState is { GlobeNowPlayingSent: true, GlobeQueued: false })
        {
            SendGlobeNowPlaying(null);
        }

        _scrobbleState?.DurationLookup?.Cancel();
        _scrobbleState = null;
        _trayNowPlayingTrackName = string.Empty;
        _lastFmScrobbleCts?.Cancel();
    }

    private void PauseScrobblingState()
    {
        if (_scrobbleState is not null)
        {
            _scrobbleState.LastObservedAt = null;
            if (_scrobbleState.GlobeNowPlayingSent)
            {
                // Shown again when playback resumes.
                _scrobbleState.GlobeNowPlayingSent = false;
                SendGlobeNowPlaying(null);
            }
        }
    }

    private void SetScrobblingStatus(string status)
    {
        _scrobblingStatusText = status;
    }

    private static void AccumulateScrobblePlayTime(ScrobblePlaybackState state, MediaSnapshot snapshot, DateTimeOffset now)
    {
        var position = snapshot.Position < TimeSpan.Zero ? TimeSpan.Zero : snapshot.Position;
        if (state.LastObservedAt is not null)
        {
            var wallDelta = now - state.LastObservedAt.Value;
            var positionDelta = position - state.LastPosition;
            if (wallDelta > TimeSpan.Zero
                && wallDelta < TimeSpan.FromSeconds(12)
                && positionDelta >= TimeSpan.Zero
                && positionDelta < TimeSpan.FromSeconds(12))
            {
                var increment = positionDelta > TimeSpan.Zero && positionDelta < wallDelta
                    ? positionDelta
                    : wallDelta;
                state.ObservedPlayTime += increment;
            }
        }

        state.LastObservedAt = now;
        state.LastPosition = position;
    }

    private static DateTimeOffset EstimateTrackStartedAt(MediaSnapshot snapshot, DateTimeOffset now)
    {
        var position = snapshot.Position;
        if (position < TimeSpan.Zero || position > snapshot.Duration)
        {
            position = TimeSpan.Zero;
        }

        return now - position;
    }

    private async Task ResolveScrobbleDurationAsync(ScrobblePlaybackState state, LastFmTrackQuery query, TimeSpan playerDuration)
    {
        using var lookup = new CancellationTokenSource();
        state.DurationLookup = lookup;
        var duration = await Task.Run(() =>
            _itunesCoverArtService.FetchTrackDurationAsync(query, playerDuration, lookup.Token));
        if (lookup.IsCancellationRequested || !ReferenceEquals(state, _scrobbleState)) return;

        state.AppleDuration = duration;
        state.DurationLookup = null;
        UpdateScrobblingForSnapshot(Snapshot, force: true);
    }

    private sealed class ScrobblePlaybackState(string lookupKey, LastFmTrackInfo track, DateTimeOffset startedAt)
    {
        public string LookupKey { get; } = lookupKey;
        public LastFmTrackInfo Track { get; set; } = track;
        public bool TrackResolved { get; set; }
        public bool DurationRequested { get; set; }
        public CancellationTokenSource? DurationLookup { get; set; }
        public TimeSpan? AppleDuration { get; set; }
        public DateTimeOffset StartedAt { get; } = startedAt;
        public TimeSpan Duration => Track.Duration;
        public TimeSpan ObservedPlayTime { get; set; }
        public TimeSpan LastPosition { get; set; }
        public DateTimeOffset? LastObservedAt { get; set; }
        public bool LastFmNowPlayingSent { get; set; }
        public bool GlobeNowPlayingSent { get; set; }
        public bool GlobeQueued { get; set; }
        public HashSet<string> ListenBrainzNowPlayingSentIds { get; } = new(StringComparer.Ordinal);
        public HashSet<string> ListenBrainzQueuedIds { get; } = new(StringComparer.Ordinal);
        public bool HistoryRecorded { get; set; }
        public bool ScrobbleSubmitStarted { get; set; }
        public bool ScrobbleSubmitted { get; set; }
    }

    private void InfoButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var hasTrack = Snapshot.HasSession && !string.IsNullOrWhiteSpace(Snapshot.Title);
        var trackInfoItem = new MenuItem
        {
            Header = Loc.Get("TrackInformation"),
            Icon = CreateMenuIcon("Resources/Images/info.ico"),
            IsEnabled = hasTrack
        };
        trackInfoItem.Click += (_, _) => ShowMusicInfoMode(MusicInfoPage.Track);
        menu.Items.Add(trackInfoItem);

        var artistInfoItem = new MenuItem
        {
            Header = Loc.Get("ArtistInformation"),
            Icon = CreateMenuIcon("Resources/user.ico"),
            IsEnabled = hasTrack
        };
        artistInfoItem.Click += (_, _) => ShowMusicInfoMode(MusicInfoPage.Artist);
        menu.Items.Add(artistInfoItem);

        var albumInfoItem = new MenuItem
        {
            Header = Loc.Get("AlbumInformation"),
            Icon = CreateMenuIcon("Resources/artwork.ico"),
            IsEnabled = hasTrack
        };
        albumInfoItem.Click += (_, _) => ShowMusicInfoMode(MusicInfoPage.Album);
        menu.Items.Add(albumInfoItem);

        var lastFmInfo = CurrentLastFmInfo;
        if (lastFmInfo is not null)
        {
            var lastFmItem = new MenuItem
            {
                Header = Loc.Get("ViewLastFmTrack", lastFmInfo.TrackName),
                Icon = new Image
                {
                    Source = GetSiteImageSource("Resources/Images/lastfm.png"),
                    Width = 16,
                    Height = 16
                }
            };
            lastFmItem.Click += (_, _) =>
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = lastFmInfo.Url,
                    UseShellExecute = true
                });
            };
            menu.Items.Add(lastFmItem);
        }

        var globeState = _globeConnectionService.State;
        if (hasTrack && globeState.IsLinked)
        {
            var postToGlobeItem = new MenuItem
            {
                Header = Loc.Get("PostToGlobeMenu"),
                Icon = CreateMenuIcon("Resources/globe.ico"),
                IsEnabled = globeState.CanShare
            };
            if (!globeState.CanShare)
            {
                postToGlobeItem.ToolTip = Loc.Get("GlobeIsUnavailableRightNow");
            }

            postToGlobeItem.Click += (_, _) => ShowPostToGlobeDialog();
            menu.Items.Add(postToGlobeItem);
        }

        menu.Items.Add(new Separator());

        var settingsItem = new MenuItem
        {
            Header = Loc.Get("Settings"),
            Icon = CreateMenuIcon("Resources/settings.ico")
        };
        settingsItem.Click += (_, _) => ShowSettingsWindow();
        menu.Items.Add(settingsItem);

        var burnItem = new MenuItem
        {
            Header = Loc.Get("Burn"),
            Icon = CreateMenuIcon("Resources/burn.ico")
        };
        burnItem.Click += (_, _) => _ = OpenBurningWindowAsync(allowDuringPlayback: true);
        menu.Items.Add(burnItem);
        var folderItem = new MenuItem { Header = Loc.Get("BurnFolder"), Icon = CreateMenuIcon("Resources/burn-folder.ico") };
        folderItem.Click += (_, _) => _ = OpenBurningWindowAsync(allowDuringPlayback: true, folder: true);
        menu.Items.Add(folderItem);
        menu.Items.Add(new Separator());

        var aboutItem = new MenuItem
        {
            Header = Loc.Get("About"),
            Icon = CreateMenuIcon("Resources/Images/info.ico")
        };
        aboutItem.Click += (_, _) => ShowAboutWindow();
        menu.Items.Add(aboutItem);

        if (sender is Button btn)
        {
            btn.ContextMenu = menu;
            menu.PlacementTarget = btn;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            if (ReferenceEquals(btn, CompactPill.InfoButton))
            {
                _isCompactContextMenuOpen = true;
                menu.Closed += (_, _) =>
                {
                    _isCompactContextMenuOpen = false;
                    if (UsesFloatingControls && !ShouldKeepCompactHoverControlsOpen())
                    {
                        ScheduleCompactHoverLeave();
                    }
                };
            }
        }
        menu.IsOpen = true;
    }

    private static Image CreateMenuIcon(string relativePath)
    {
        return new Image
        {
            Source = IconImageSource.LoadBestFitFrame(relativePath, 16),
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform,
            SnapsToDevicePixels = true
        };
    }

    private bool _savedTopmostState;
    private int _openDialogCount;

    private void PushDisableTopmost()
    {
        if (_openDialogCount == 0)
        {
            _savedTopmostState = Topmost;
            Topmost = false;
        }
        _openDialogCount++;
    }

    private void PopRestoreTopmost()
    {
        _openDialogCount--;
        if (_openDialogCount == 0)
        {
            Topmost = _savedTopmostState;
        }
    }

    private void ShowAboutWindow()
    {
        AppDialogWindow.ShowAbout(this, CheckManuallyAsync, _readyUpdate != null);
    }

    private void ShowPostToGlobeDialog()
    {
        var snapshot = Snapshot;
        var globeState = _globeConnectionService.State;
        if (!snapshot.HasSession
            || string.IsNullOrWhiteSpace(snapshot.Title)
            || !globeState.IsLinked
            || !globeState.CanShare)
        {
            return;
        }

        GlobeSongPostResult? postResult;
        PushDisableTopmost();
        try
        {
            var dialog = new GlobePostWindow(
                this,
                snapshot,
                _globeConnectionService,
                _musicBrainzService);
            postResult = dialog.ShowDialog() == true ? dialog.Result : null;
        }
        finally
        {
            PopRestoreTopmost();
        }

        if (postResult is null)
        {
            return;
        }

        var username = _globeConnectionService.State.Profile?.UsernameWithoutAt;
        if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(postResult.PostId))
        {
            var postUri = new Uri(
                AppMetadata.GlobeBaseUri,
                $"users/{Uri.EscapeDataString(username)}?post={Uri.EscapeDataString(postResult.PostId)}");
            AppDialogWindow.ShowConfirmationWithLink(
                this,
                Loc.Get("PostedToGlobe"),
                Loc.Get("YourPostIsLiveOnYourGlobe"),
                Loc.Get("ViewYourPostOnGlobe"),
                postUri,
                iconPath: "Resources/mail.ico");
            return;
        }

        AppDialogWindow.ShowConfirmationWithIcon(
            this,
            Loc.Get("PostedToGlobe"),
            Loc.Get("YourPostIsLiveOnYourGlobe"),
            "Resources/mail.ico");
    }

    // ───── Lifecycle ─────

    private void ShowMusicInfoMode(MusicInfoPage page)
    {
        if (!Snapshot.HasSession || string.IsNullOrWhiteSpace(Snapshot.Title))
        {
            return;
        }

        if (_pendingMusicInfoPageAfterFullscreen is not null)
        {
            _pendingMusicInfoPageAfterFullscreen = page;
            return;
        }

        if (_isMusicInfoTransitioning || _isMinimizing)
        {
            return;
        }

        if (_isMusicInfoMode)
        {
            MusicInfoPanel.ShowTrack(Snapshot, page);
            return;
        }

        if (_isLeavingFullscreen) return;
        _musicInfoTransitionGeneration++;
        _isMusicInfoTransitioning = true;
        if (_isFullscreen)
        {
            _pendingMusicInfoPageAfterFullscreen = page;
            _restoreFullscreenLyricsAfterMusicInfo = _isFullscreenLyrics;
            SetFullscreenMode(false);
            return;
        }

        if (_isBurnDiscOverflowActive) DisableCompactBurnDiscOverflow();
        var screenArt = CapturePlayerReturnBounds();
        var playerGlass = ScreenBounds(PlayerCardBorder);
        var fadeCompact = !_isExpanded && !_isLyricsMode;
        // Measure before changing the rails or reparenting the timeline. Save the
        // thumbnail frame relative to the glass, independent of the HWND size.
        _musicInfoCompactArtworkBounds = _isExpanded
            ? new Rect(1, 1, ExpandedSize - 2, ExpandedSize - 2)
            : GetBoundsRelativeTo(AlbumArtFrame, PlayerCardBorder);
        if (!_isExpanded) _musicInfoCompactArtworkBounds.Offset(0, CompactTitleRowHeight);
        _restoreFullscreenAfterMusicInfo = false;
        _restoreExpandedAfterMusicInfo = _isExpanded;
        _restoreLyricsAfterMusicInfo = _isLyricsMode;
        _restoreExpandedBehindLyricsAfterMusicInfo = _restoreExpandedAfterLyrics;

        var bounds = PlanMusicInfoWindow();
        ResizeWithPlayerFrame(bounds);
        OpenMusicInfoSheet(page, screenArt, playerGlass, fadeCompact);
    }

    private Rect PlanMusicInfoWindow()
    {
        var compactLeft = _preFullscreenLeft + (_preFullscreenWidth - CompactWidth) / 2;
        var compactTop = _preFullscreenTop - (_preFullscreenSideRail ? CompactTitleRowHeight : 0);
        _musicInfoCompactBounds = new Rect(compactLeft, compactTop, CompactWidth, CompactHeight);
        var workArea = GetCurrentMonitorWorkArea();
        _musicInfoWorkArea = workArea;
        var scaleForWidth = Math.Max(0.01, workArea.Width - 8) / MusicInfoWidth;
        var scaleForHeight = Math.Max(0.01, workArea.Height - 8) / MusicInfoHeight;
        _musicInfoScale = Math.Clamp(Math.Min(1, Math.Min(scaleForWidth, scaleForHeight)), 0.36, 1);
        var surfaceWidth = MusicInfoSurfaceWidth * _musicInfoScale;
        var visibleSurfaceWidth = MusicInfoWidth * _musicInfoScale;
        var surfaceHeight = MusicInfoHeight * _musicInfoScale;
        var maxLeft = Math.Max(workArea.Left, workArea.Right - visibleSurfaceWidth);
        var maxTop = Math.Max(workArea.Top, workArea.Bottom - surfaceHeight);

        return new Rect(
            Math.Clamp(compactLeft - MusicInfoPlayerOffsetX * _musicInfoScale, workArea.Left, maxLeft),
            Math.Clamp(compactTop - MusicInfoPlayerOffsetY * _musicInfoScale, workArea.Top, maxTop),
            surfaceWidth, surfaceHeight);
    }

    private void OpenMusicInfoSheet(MusicInfoPage page, Rect screenArt, Rect? playerGlass, bool fadeCompact)
    {
        // The pill still shares the drawer transform during a pending close.
        if (LyricsPanel.Visibility == Visibility.Visible)
        {
            CollapseLyricsImmediatelyForMusicInfo();
        }
        else if (_isExpanded)
        {
            CollapseExpandedImmediatelyForLyrics();
        }

        ResetCompactBurnDisc();
        ResetMusicInfoLyricsSidecar();
        _isMusicInfoMode = true;
        MusicInfoSurfaceScale.ScaleX = _musicInfoScale;
        MusicInfoSurfaceScale.ScaleY = _musicInfoScale;
        MusicInfoPanel.Visibility = Visibility.Visible;
        CancelCompactHoverLeaveTimer();
        ClearRoundedWindowRegion();

        // The card and Information share the same controls. Let the live card
        // fade behind the moving cover before moving the controls to the sheet.
        RootCard.BeginAnimation(OpacityProperty, null);
        RootCard.Opacity = 1;
        RootCard.HorizontalAlignment = HorizontalAlignment.Left;
        RootCard.VerticalAlignment = VerticalAlignment.Top;
        UpdateLayout();
        var artworkOrigin = LocalBounds(screenArt, MusicInfoPanel);
        Rect? glassOrigin = playerGlass is { } glass ? LocalBounds(glass, MusicInfoPanel) : null;
        if (fadeCompact)
        {
            PlaceCompactBehindInfo(artworkOrigin);
            var generation = _musicInfoTransitionGeneration;
            const int cardFade = 100;
            PlayerMotion.Fade(RootCard, 0, cardFade, completed: () =>
            {
                if (_isMusicInfoMode && generation == _musicInfoTransitionGeneration)
                    ShowMusicInfoControls(elapsed: cardFade);
            });
        }
        else
        {
            ShowMusicInfoControls(elapsed: 0);
        }

        MusicInfoPanel.Activate(Snapshot, page, artworkOrigin, glassOrigin, ApplyMusicInfoWindowRegion);
        _isMusicInfoTransitioning = false;
    }

    private void PlaceCompactBehindInfo(Rect artwork)
    {
        RootCard.IsHitTestVisible = false;
        Panel.SetZIndex(RootCard, 3);
        AlbumArtFrame.Opacity = 0;
        RootCard.Width = CurrentCompactWidth;
        RootCard.Height = CurrentCompactHeight;
        RootCard.ClearValue(MarginProperty);
        UpdateLayout();
        var thumbnail = GetBoundsRelativeTo(AlbumArtFrame, GlassSurface);
        GlassSurface.RenderTransform = PlayerMotion.AlignFrame(thumbnail, artwork);
    }

    private void ShowMusicInfoControls(int elapsed)
    {
        Panel.SetZIndex(RootCard, 10);
        AlbumArtFrame.Opacity = 1;
        GlassSurface.ClearValue(HeightProperty);
        GlassSurface.ClearValue(VerticalAlignmentProperty);
        RootCard.Width = CompactWidth;
        RootCard.Height = MusicInfoControlsHeight;
        RootCard.Margin = new Thickness(MusicInfoPlayerOffsetX, MusicInfoControlsOffsetY, 0, 0);
        RootCard.IsHitTestVisible = true;
        CollapseExpandedButton.Visibility = Visibility.Visible;
        CollapseExpandedButton.ToolTip = Loc.Get("CloseInformation");
        AlbumArtSurface.ToolTip = null;
        AlbumArtSurface.Cursor = Cursors.Arrow;
        AlbumArtSurface.IsHitTestVisible = false;
        AlbumExpandHint.BeginAnimation(OpacityProperty, null);
        AlbumExpandHint.Opacity = 0;
        CompactBurnSlot.IsHitTestVisible = false;
        AnimateElementOpacity(CompactBurnSlot, 0, 100);
        ApplyMusicInfoControlsOnlyPresentation();
        UpdateCompactBurnSlotPlacement();
        GlassSurface.RenderTransform = Transform.Identity;
        // Keep both at their resting sizes. The glass reaches the header
        // first and the timeline at the bottom of the sheet last.
        var headerDelay = _restoreFullscreenAfterMusicInfo ? 45 : 135;
        var footerDelay = _restoreFullscreenAfterMusicInfo ? 90 : 265;
        PlayerMotion.Fade(RootCard, 1, 150, delay: headerDelay - elapsed, from: 0);
        PlayerMotion.Fade(MusicInfoTimelinePanel, 1, 110, delay: footerDelay - elapsed, from: 0);
    }

    private void CloseMusicInfoMode(bool animate = true, bool restorePreviousMode = true)
    {
        if (!animate
            && (_isMusicInfoMode
                || _isMusicInfoTransitioning
                || _musicInfoExitRenderingHandler is not null
                || _musicInfoExitRenderingFallbackTimer is not null))
        {
            CancelMusicInfoExitRenderingWait();
            RootCard.BeginAnimation(OpacityProperty, null);
            RootCard.Opacity = 1;
            RootCard.IsHitTestVisible = true;
            if (!_isMusicInfoMode && _isMusicInfoTransitioning)
            {
                _musicInfoTransitionGeneration++;
                _isMusicInfoTransitioning = false;
            }
        }

        if (!_isMusicInfoMode)
        {
            if (_pendingMusicInfoPageAfterFullscreen is not null)
            {
                _pendingMusicInfoPageAfterFullscreen = null;
                _isMusicInfoTransitioning = false;
                _musicInfoTransitionGeneration++;
            }
            return;
        }

        if (_isMusicInfoTransitioning && animate)
        {
            return;
        }

        var generation = ++_musicInfoTransitionGeneration;
        _isMusicInfoTransitioning = true;
        RootCard.IsHitTestVisible = false;
        MusicInfoPanel.IsHitTestVisible = false;
        HideMusicInfoLyricsForInformationExit(animate && IsLoaded);

        if (!animate || !IsLoaded)
        {
            CompleteMusicInfoExit(generation, restorePreviousMode, animate: false);
            return;
        }

        UpdateLayout();
        // For fullscreen, let the shell disappear around the hero. The
        // fullscreen cover takes over at that exact position after maximize.
        Rect? artworkTarget = restorePreviousMode && _restoreFullscreenAfterMusicInfo
            ? null : GetMusicInfoExitArtworkTarget();
        Rect? glassTarget = null;
        if (artworkTarget is { } target)
        {
            // Use the same anchor as the cover, including any repositioning
            // of the sheet since it opened or scaling on a small monitor.
            var glass = _restoreExpandedAfterMusicInfo
                ? new Rect(0, 0, ExpandedSize, ExpandedSize)
                : new Rect(0, CompactTitleRowHeight, CompactWidth, CompactMediaRowHeight);
            glassTarget = PlayerMotion.AlignFrame(_musicInfoCompactArtworkBounds, target).TransformBounds(glass);
        }
        var landingOnCard = artworkTarget.HasValue && !_restoreExpandedAfterMusicInfo && !_restoreLyricsAfterMusicInfo;
        var cardReady = false;
        void RevealCard()
        {
            if (!landingOnCard || cardReady || generation != _musicInfoTransitionGeneration) return;
            cardReady = true;
            RestoreCompactPresentationAfterMusicInfo();
            PlaceCompactBehindInfo(artworkTarget!.Value);
            UpdateCompactBlurredArtVisibility();
            PlayerMotion.Fade(RootCard, 1, 110);
        }

        void Finish() => CompleteMusicInfoExit(generation, restorePreviousMode, animate: true);
        void CoverLanded()
        {
            if (generation != _musicInfoTransitionGeneration) return;
            if (landingOnCard)
            {
                // Both clocks can finish on the same slow frame. Install the
                // receiving card first so there is always one opaque cover.
                RevealCard();
                AlbumArtFrame.Opacity = 1;
                PlayerMotion.Fade(MusicInfoPanel.HeroArtworkFrame, 0, 60, completed: Finish);
            }
            else
            {
                ContinueMusicInfoExitAfterRenderingPass(generation, Finish);
            }
        }

        if (_musicInfoControlsOnlyPresentation)
        {
            PlayerMotion.Fade(RootCard, 0, 130, completed: RevealCard);
            PlayerMotion.Fade(MusicInfoTimelinePanel, 0, 65);
        }
        else
        {
            // Escape before the controls moved can reuse the departing card.
            RevealCard();
        }
        ClearRoundedWindowRegion();
        MusicInfoPanel.PlayExitAnimation(artworkTarget, glassTarget, Snapshot.CoverArt, CoverLanded);
    }

    private Rect GetMusicInfoExitArtworkTarget()
    {
        var compactLeft = !_musicInfoCompactBounds.IsEmpty
            ? _musicInfoCompactBounds.Left
            : Left + MusicInfoPlayerOffsetX * _musicInfoScale;
        var compactTop = !_musicInfoCompactBounds.IsEmpty
            ? _musicInfoCompactBounds.Top
            : Top + MusicInfoPlayerOffsetY * _musicInfoScale;
        var minimumLeft = Left + 8 - _musicInfoCompactArtworkBounds.Left;
        var maximumLeft = Left + ActualWidth - 8 - _musicInfoCompactArtworkBounds.Right;
        var minimumTop = Top + 8 - _musicInfoCompactArtworkBounds.Top;
        var maximumTop = Top + ActualHeight - 8 - _musicInfoCompactArtworkBounds.Bottom;
        if (minimumLeft <= maximumLeft)
        {
            compactLeft = Math.Clamp(compactLeft, minimumLeft, maximumLeft);
        }
        if (minimumTop <= maximumTop)
        {
            compactTop = Math.Clamp(compactTop, minimumTop, maximumTop);
        }

        var constrained = ConstrainToVirtualScreen(compactLeft, compactTop, CompactWidth,
            _restoreExpandedAfterMusicInfo ? ExpandedSize : CompactHeight);
        _musicInfoCompactBounds = new Rect(
            constrained.X,
            constrained.Y,
            CompactWidth,
            CompactHeight);
        var scale = Math.Max(0.01, _musicInfoScale);
        return new Rect(
            (constrained.X + _musicInfoCompactArtworkBounds.Left - Left) / scale,
            (constrained.Y + _musicInfoCompactArtworkBounds.Top - Top) / scale,
            _musicInfoCompactArtworkBounds.Width / scale,
            _musicInfoCompactArtworkBounds.Height / scale);
    }

    private void CompleteMusicInfoExit(
        int generation,
        bool restorePreviousMode,
        bool animate)
    {
        if (generation != _musicInfoTransitionGeneration || !_isMusicInfoMode)
        {
            return;
        }

        var compactLeft = !_musicInfoCompactBounds.IsEmpty
            ? _musicInfoCompactBounds.Left
            : Left + MusicInfoPlayerOffsetX * _musicInfoScale;
        var compactTop = !_musicInfoCompactBounds.IsEmpty
            ? _musicInfoCompactBounds.Top
            : Top + MusicInfoPlayerOffsetY * _musicInfoScale;
        var restoreFullscreen = restorePreviousMode && _restoreFullscreenAfterMusicInfo && Snapshot.CoverArt is not null;
        var restoreLyrics = restorePreviousMode && !restoreFullscreen && _restoreLyricsAfterMusicInfo;
        var restoreExpanded = restorePreviousMode && !restoreFullscreen && _restoreExpandedAfterMusicInfo && Snapshot.CoverArt is not null;
        var restoreExpandedBehindLyrics = _restoreExpandedBehindLyricsAfterMusicInfo;
        var screenArt = restoreFullscreen ? ScreenBounds(MusicInfoPanel.HeroArtworkFrame) : Rect.Empty;

        // A native size/position change can present a frame immediately. Keep
        // the landed hero pinned until the real player is ready to replace it.
        var withRails = UseCompactSideActionButtons && !restoreLyrics;
        var width = withRails ? CompactSideWidth : CompactWidth;
        var height = restoreExpanded ? ExpandedSize : withRails ? CompactSideHeight : CompactHeight;
        var position = ConstrainToVirtualScreen(
            compactLeft - (withRails ? CompactSideRailWidth : 0),
            compactTop + (withRails && !restoreExpanded ? CompactTitleRowHeight : 0), width, height);
        if (restoreFullscreen) SizeForFullscreen();
        else ResizeWithPlayerFrame(new Rect(position, new Size(width, height)));

        ResetMusicInfoLyricsSidecar();
        GlassSurface.RenderTransform = Transform.Identity;
        MusicInfoPanel.Deactivate();
        MusicInfoPanel.Visibility = Visibility.Collapsed;
        MusicInfoPanel.IsHitTestVisible = true;
        MusicInfoSurfaceScale.ScaleX = 1;
        MusicInfoSurfaceScale.ScaleY = 1;
        _musicInfoScale = 1;
        RestoreCompactPresentationAfterMusicInfo();
        RootCard.ClearValue(WidthProperty);
        RootCard.ClearValue(HeightProperty);
        RootCard.ClearValue(HorizontalAlignmentProperty);
        RootCard.ClearValue(VerticalAlignmentProperty);
        RootCard.ClearValue(MarginProperty);
        if (restoreLyrics)
        {
            // PrepareLyricsLayout applies the rail offsets from the standard card anchor.
            _isSideRailActive = false;
            CompactLeftRailColumn.Width = new GridLength(0);
            CompactRightRailColumn.Width = new GridLength(0);
            CompactTitleRow.Height = new GridLength(CompactTitleRowHeight);
            CompactMediaRow.Height = new GridLength(CompactMediaRowHeight);
            UpdateCompactBurnSlotPlacement();
        }

        RootCard.BeginAnimation(OpacityProperty, null);
        RootCard.Opacity = 1;
        RootCard.IsHitTestVisible = true;
        Panel.SetZIndex(RootCard, 10);
        AlbumArtFrame.Opacity = 1;
        ApplyPlaybackPillTint(ResolvePlayerTint(
            GetEffectivePlayerThemeColor(),
            ExtractDominantTint(Snapshot.CoverArt),
            DefaultTint));
        _restoreExpandedAfterMusicInfo = false;
        _restoreLyricsAfterMusicInfo = false;
        _restoreExpandedBehindLyricsAfterMusicInfo = false;
        _restoreFullscreenAfterMusicInfo = false;
        _musicInfoCompactBounds = Rect.Empty;
        _musicInfoCompactArtworkBounds = Rect.Empty;
        _musicInfoWorkArea = Rect.Empty;
        CollapseExpandedButton.Visibility = Visibility.Collapsed;
        CollapseExpandedButton.ToolTip = Loc.Get("Collapse");
        AlbumArtSurface.BeginAnimation(OpacityProperty, null);
        AlbumArtSurface.Opacity = 1;
        AlbumArtSurface.IsHitTestVisible = true;
        AlbumArtSurface.ToolTip = Snapshot.CoverArt is not null ? Loc.Get("Expand") : null;
        AlbumArtSurface.Cursor = Snapshot.CoverArt is not null ? Cursors.Hand : Cursors.Arrow;
        CompactBurnSlot.IsHitTestVisible = true;
        CompactBurnSlot.BeginAnimation(OpacityProperty, null);
        CompactBurnSlot.Opacity = 1;
        MediaPanel.BeginAnimation(OpacityProperty, null);
        MediaPanel.Opacity = 1;
        MediaPanel.IsHitTestVisible = true;
        _isMusicInfoMode = false;
        if (restoreFullscreen)
        {
            _isMusicInfoTransitioning = false;
            _restoreExpandedAfterLyrics = restoreExpandedBehindLyrics;
            ShowFullscreenPlayer(screenArt, _restoreFullscreenLyricsAfterMusicInfo);
            _restoreFullscreenLyricsAfterMusicInfo = false;
            return;
        }
        UpdateLayout();
        SetTopmostUi();
        UpdateCompactBlurredArtVisibility();
        ApplyRoundedWindowRegion();
        RefreshCompactBurnPresentation();
        _isMusicInfoTransitioning = false;
        if (restoreLyrics)
        {
            SetLyricsMode(true, resuming: true);
            _restoreExpandedAfterLyrics = restoreExpandedBehindLyrics;
        }
        else if (restoreExpanded)
        {
            SetExpandedMode(true, animate: false);
        }
        else
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (UsesFloatingControls && !_isLyricsMode && ShouldKeepCompactHoverControlsOpen())
                    SetCompactHoverControlsVisible(true, animate: animate);
            }, DispatcherPriority.Background);
        }

        _restoreFullscreenLyricsAfterMusicInfo = false;
    }

    private void ContinueMusicInfoExitAfterRenderingPass(int generation, Action completed)
    {
        CancelMusicInfoExitRenderingWait();
        if (!IsVisible)
        {
            completed();
            return;
        }

        var renderingPasses = 0;
        var continued = false;
        void Continue()
        {
            if (continued)
            {
                return;
            }

            continued = true;
            CancelMusicInfoExitRenderingWait();
            if (generation != _musicInfoTransitionGeneration)
            {
                return;
            }

            completed();
        }

        _musicInfoExitRenderingHandler = (_, _) =>
        {
            renderingPasses++;
            // Animation completion can precede Rendering in the same pulse.
            // The second event guarantees one presented zero-opacity frame.
            if (renderingPasses >= 2)
            {
                Continue();
            }
        };
        CompositionTarget.Rendering += _musicInfoExitRenderingHandler;
        _musicInfoExitRenderingFallbackTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(80),
            DispatcherPriority.Background,
            (_, _) => Continue(),
            Dispatcher);
        _musicInfoExitRenderingFallbackTimer.Start();
    }

    private void CancelMusicInfoExitRenderingWait()
    {
        if (_musicInfoExitRenderingHandler is not null)
        {
            CompositionTarget.Rendering -= _musicInfoExitRenderingHandler;
            _musicInfoExitRenderingHandler = null;
        }

        _musicInfoExitRenderingFallbackTimer?.Stop();
        _musicInfoExitRenderingFallbackTimer = null;
    }

    private void CollapseLyricsImmediatelyForMusicInfo()
    {
        _isLyricsMode = false;
        SetLyricsHeaderAction(false);
        ClearPausedScrollLighting(LyricSurface.Regular);
        HideLyricsDrawer();
        UpdateCompactBlurredArtVisibility();
    }

    private Rect GetCurrentMonitorWorkArea()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var compositionTarget = PresentationSource.FromVisual(this)?.CompositionTarget;
        if (handle == IntPtr.Zero || compositionTarget is null)
        {
            return SystemParameters.WorkArea;
        }

        var bounds = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var fromDevice = compositionTarget.TransformFromDevice;
        return new Rect(
            fromDevice.Transform(new Point(bounds.Left, bounds.Top)),
            fromDevice.Transform(new Point(bounds.Right, bounds.Bottom)));
    }

    private static Rect GetBoundsRelativeTo(FrameworkElement element, UIElement relativeTo)
    {
        var topLeft = element.TranslatePoint(new Point(), relativeTo);
        return new Rect(topLeft, new Size(element.ActualWidth, element.ActualHeight));
    }

    private void ShowSettingsWindow()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        var settingsWindow = new SettingsWindow(
            _settingsService,
            _lastFmService,
            _globeConnectionService,
            _listenBrainzService,
            _discordRichPresenceService,
            _mediaService,
            _assetCacheService)
        {
            WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        settingsWindow.Library.Metadata = _downloadMetadata;
        _settingsWindow = settingsWindow;
        if (IsVisible)
        {
            settingsWindow.Owner = this;
        }

        settingsWindow.Closed += SettingsWindow_Closed;
        settingsWindow.CloseRequestCanceled += SettingsWindow_CloseRequestCanceled;
        settingsWindow.Show();
    }

    internal void ActivateFromExternalRequest(
        bool openSocialSettings,
        bool startSocialLinking = false)
    {
        RestoreFromTray();

        if (!openSocialSettings)
        {
            return;
        }

        ShowSettingsWindow();
        _settingsWindow?.ShowSocialSection(startSocialLinking);
    }

    private void ShowSocialSettingsWindow()
    {
        RestoreFromTray();
        ShowSettingsWindow();
        _settingsWindow?.ShowSocialSection();
    }

    private void ShowScrobblingSettingsWindow()
    {
        RestoreFromTray();
        ShowSettingsWindow();
        _settingsWindow?.ShowScrobblingSection();
    }

    private void SettingsWindow_Closed(object? sender, EventArgs e)
    {
        if (sender is SettingsWindow settingsWindow)
        {
            settingsWindow.Closed -= SettingsWindow_Closed;
            settingsWindow.CloseRequestCanceled -= SettingsWindow_CloseRequestCanceled;
        }

        if (ReferenceEquals(_settingsWindow, sender))
        {
            _settingsWindow = null;
        }

        if (_isWaitingForSettingsWindowClose)
        {
            _isWaitingForSettingsWindowClose = false;
            Dispatcher.BeginInvoke(PlayCloseAnimation, DispatcherPriority.Normal);
        }
    }

    private void SettingsWindow_CloseRequestCanceled(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(_settingsWindow, sender) || !_isWaitingForSettingsWindowClose)
        {
            return;
        }

        _isWaitingForSettingsWindowClose = false;
        _isExitingFromTray = false;
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(
                () => OnSettingsChanged(sender, e),
                DispatcherPriority.Normal);
            return;
        }

        UpdateDownloadSettings();
        ConfigureUpdates();
        // Re-evaluate the same play without losing listening time or resending a scrobble.
        if (_scrobbleState is { } play)
        {
            play.TrackResolved = false;
            if (!_settingsService.Settings.Scrobbling.UseAppleMusicDuration)
            {
                play.DurationLookup?.Cancel();
                play.DurationLookup = null;
                play.DurationRequested = false;
                play.AppleDuration = null;
            }
            if (!IsGlobeListeningOn && play.GlobeNowPlayingSent)
            {
                SendGlobeNowPlaying(null);
                play.GlobeNowPlayingSent = false;
            }
            if (!IsLastFmScrobblingOn)
            {
                _lastFmScrobbleCts?.Cancel();
                play.LastFmNowPlayingSent = false;
            }
        }
        RefreshLastFmForSnapshot(Snapshot, force: true);
        UpdateScrobblingForSnapshot(Snapshot, force: true);
        _discordRichPresenceService.UpdateSettings(_settingsService.Settings.DiscordRichPresence);
        if (_latestRawSnapshot.HasSession)
        {
            var now = DateTimeOffset.Now;
            _discordRichPresenceService.UpdatePlayback(
                _latestRawSnapshot,
                _timelineStabilizer.GetPosition(now),
                now);
        }
        ApplyPlayerAppearance();
        HandleLyricOffsetSettingsChanged();
        var nextLyricsProvider = _settingsService.Settings.Behavior.PlayerLyricsProvider;
        if (_lyricsService.Provider != nextLyricsProvider)
        {
            _lyricsService.Provider = nextLyricsProvider;
            RefreshLyricsForSnapshot(Snapshot, force: true);
        }
        var refreshMedia = false;
        var preferOnlineCoverArt = _settingsService.Settings.Behavior.PreferOnlineCoverArt;
        if (_mediaService.PreferOnlineCoverArt != preferOnlineCoverArt)
        {
            _mediaService.PreferOnlineCoverArt = preferOnlineCoverArt;
            refreshMedia = true;
        }

        if (_mediaService.SetSourceFilter(_settingsService.Settings.MediaSource))
        {
            refreshMedia = true;
        }

        if (refreshMedia)
        {
            _ = _mediaService.RefreshAsync();
        }

        SetStartup(
            _settingsService.Settings.Behavior.StartWithWindows,
            _settingsService.Settings.Behavior.StartWithWindowsInTray);

        var alwaysOnTop = _settingsService.Settings.Behavior.AlwaysOnTop;
        if (_openDialogCount > 0)
        {
            _savedTopmostState = alwaysOnTop;
            Topmost = false;
        }
        else
        {
            Topmost = alwaysOnTop;
        }
        SetTopmostUi();
    }

    private void GlobeConnectionService_LinkRevoked(object? sender, GlobeLinkRevokedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(
                () => GlobeConnectionService_LinkRevoked(sender, e),
                DispatcherPriority.Normal);
            return;
        }

        if (_globeRevocationWarningPending)
        {
            return;
        }

        _globeRevocationWarningPending = true;
        _ = Dispatcher.BeginInvoke(() =>
        {
            _globeRevocationWarningPending = false;
            var owner = Application.Current.Windows
                .OfType<Window>()
                .FirstOrDefault(window => window.IsVisible && window.IsActive)
                ?? this;
            AppDialogWindow.ShowWarning(
                owner,
                Loc.Get("GlobeAccountUnlinked"),
                Loc.Get("YourGlobeAccountIsNoLongerLinked"));
        }, DispatcherPriority.Normal);
    }

    private void GlobeConnectionService_ServerUnavailable(
        object? sender,
        GlobeServerUnavailableEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(
                () => GlobeConnectionService_ServerUnavailable(sender, e),
                DispatcherPriority.Normal);
            return;
        }

        if (_globeServerWarningPending)
        {
            return;
        }

        _globeServerWarningPending = true;
        _ = Dispatcher.BeginInvoke(() =>
        {
            _globeServerWarningPending = false;
            if (_isClosing)
            {
                return;
            }

            var owner = Application.Current.Windows
                .OfType<Window>()
                .FirstOrDefault(window => window.IsVisible && window.IsActive)
                ?? this;
            AppDialogWindow.ShowWarning(owner, Loc.Get("GlobeConnectionUnavailable"), e.Message);
        }, DispatcherPriority.Normal);
    }

    private void ServiceBackOnline(object? sender, EventArgs e) =>
        NotifyBackOnline(sender == _lastFmService ? "Last.fm" : sender == _globeConnectionService ? "globe" : "Discord");

    private void NotifyBackOnline(string service)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => NotifyBackOnline(service));
            return;
        }

        var settings = _settingsService.Settings.Behavior;
        if (!_isClosing && !_downloadsClosed && settings.EnableNotifications && settings.NotifyServiceRecovery)
            ShowNotification(service, Loc.Get("BackOnline"), IconImageSource.LoadBestFrame(UpdateIcon), NotificationKind.Service);
    }

    private void ListenBrainzService_StateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(
                () => ListenBrainzService_StateChanged(sender, e),
                DispatcherPriority.Normal);
            return;
        }

        var connections = _listenBrainzService.Connections;
        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        var anyRecovered = false;
        foreach (var connection in connections)
        {
            activeIds.Add(connection.ConnectionId);
            if (_lastListenBrainzStatuses.TryGetValue(connection.ConnectionId, out var previous)
                && previous != ListenBrainzConnectionStatus.Connected
                && connection.Status == ListenBrainzConnectionStatus.Connected
                && connection.WaitingCount > 0)
            {
                anyRecovered = true;
            }

            _lastListenBrainzStatuses[connection.ConnectionId] = connection.Status;
        }

        foreach (var staleId in _lastListenBrainzStatuses.Keys.Where(id => !activeIds.Contains(id)).ToList())
        {
            _lastListenBrainzStatuses.Remove(staleId);
        }

        if (anyRecovered && !_isClosing)
        {
            FlushListenBrainzListens();
        }

        if (!_isClosing)
        {
            UpdateScrobblingForSnapshot(Snapshot, force: true);
        }
    }

    private void ListenBrainzService_TokenRevoked(
        object? sender,
        ListenBrainzTokenRevokedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(
                () => ListenBrainzService_TokenRevoked(sender, e),
                DispatcherPriority.Normal);
            return;
        }

        if (_listenBrainzRevocationWarningPending)
        {
            return;
        }

        _listenBrainzRevocationWarningPending = true;
        _ = Dispatcher.BeginInvoke(() =>
        {
            _listenBrainzRevocationWarningPending = false;
            if (_isClosing)
            {
                return;
            }

            var owner = Application.Current.Windows
                .OfType<Window>()
                .FirstOrDefault(window => window.IsVisible && window.IsActive)
                ?? this;
            var message = string.IsNullOrWhiteSpace(e.Host)
                ? Loc.Get("TheScrobblingServerRefusedYourTokenConnect")
                : Loc.Get("RefusedYourTokenConnectAgainInSettings", e.Host);
            AppDialogWindow.ShowWarning(owner, Loc.Get("ScrobblingServerDisconnected"), message);
        }, DispatcherPriority.Normal);
    }

    private void ListenBrainzService_ServerUnavailable(
        object? sender,
        ListenBrainzServerUnavailableEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(
                () => ListenBrainzService_ServerUnavailable(sender, e),
                DispatcherPriority.Normal);
            return;
        }

        if (_listenBrainzServerWarningPending)
        {
            return;
        }

        _listenBrainzServerWarningPending = true;
        _ = Dispatcher.BeginInvoke(() =>
        {
            _listenBrainzServerWarningPending = false;
            if (_isClosing)
            {
                return;
            }

            var owner = Application.Current.Windows
                .OfType<Window>()
                .FirstOrDefault(window => window.IsVisible && window.IsActive)
                ?? this;
            AppDialogWindow.ShowWarning(owner, Loc.Get("ScrobblingServerUnavailable"), e.Message);
        }, DispatcherPriority.Normal);
    }

    private void DiscordRichPresenceService_PresenceUnavailable(
        object? sender,
        DiscordPresenceUnavailableEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(
                () => DiscordRichPresenceService_PresenceUnavailable(sender, e),
                DispatcherPriority.Normal);
            return;
        }

        if (_discordUnavailableWarningPending)
        {
            return;
        }

        _discordUnavailableWarningPending = true;
        _ = Dispatcher.BeginInvoke(() =>
        {
            _discordUnavailableWarningPending = false;
            if (_isClosing)
            {
                return;
            }

            var owner = Application.Current.Windows
                .OfType<Window>()
                .FirstOrDefault(window => window.IsVisible && window.IsActive)
                ?? this;
            AppDialogWindow.ShowWarning(owner, e.Title, e.Message);
        }, DispatcherPriority.Normal);
    }

    private void InitializeTrayIcon()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Resources", "ico.ico");
        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = AppMetadata.Name,
            Icon = File.Exists(iconPath) ? new System.Drawing.Icon(iconPath) : System.Drawing.SystemIcons.Application,
            Visible = true
        };
        _notifyIcon.MouseUp += NotifyIcon_MouseUp;
    }

    private void ShowTrayContextMenu()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetForegroundWindow(hwnd);
        }

        _trayContextMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);

        var menu = new ContextMenu();
        menu.Items.Add(CreateTrayHeaderItem());
        menu.Items.Add(new Separator());

        var settingsItem = new MenuItem
        {
            Header = Loc.Get("Settings"),
            Icon = CreateMenuIcon("Resources/settings.ico")
        };
        settingsItem.Click += (_, _) =>
        {
            RestoreFromTray();
            ShowSettingsWindow();
        };

        var burnItem = new MenuItem
        {
            Header = Loc.Get("Burn"),
            Icon = CreateMenuIcon("Resources/burn.ico")
        };
        burnItem.Click += (_, _) =>
        {
            _ = OpenBurningWindowAsync(allowDuringPlayback: true);
        };

        var exitItem = new MenuItem
        {
            Header = Loc.Get("Exit"),
            Icon = CreateMenuIcon("Resources/exit.ico")
        };
        exitItem.Click += (_, _) => ExitApplication();

        menu.Items.Add(settingsItem);
        menu.Items.Add(burnItem);
        var folderItem = new MenuItem { Header = Loc.Get("BurnFolder"), Icon = CreateMenuIcon("Resources/burn-folder.ico") };
        folderItem.Click += (_, _) => _ = OpenBurningWindowAsync(allowDuringPlayback: true, folder: true);
        menu.Items.Add(folderItem);
        menu.Items.Add(new Separator());

        var lastFmEnabled = _settingsService.Settings.LastFm.Enabled;
        var globeState = _globeConnectionService.State;
        var globeLinked = globeState.IsLinked;
        var listenBrainzConnections = _listenBrainzService.Connections;
        var hasScrobblers = lastFmEnabled || globeLinked || listenBrainzConnections.Count > 0;

        if (hasScrobblers)
        {
            if (!string.IsNullOrWhiteSpace(_trayNowPlayingTrackName))
            {
                menu.Items.Add(CreateNowPlayingTrackItem(_trayNowPlayingTrackName));
            }

            if (lastFmEnabled)
            {
                menu.Items.Add(CreateTrayScrobblingItem(useServiceName: globeLinked || listenBrainzConnections.Count > 0));
            }

            if (globeLinked)
            {
                menu.Items.Add(CreateTrayGlobeScrobblingItem());
            }

            var duplicateLbHosts = listenBrainzConnections
                .GroupBy(static c => c.Host, StringComparer.OrdinalIgnoreCase)
                .Where(static g => g.Count() > 1)
                .Select(static g => g.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var connection in listenBrainzConnections)
            {
                menu.Items.Add(CreateTrayListenBrainzScrobblingItem(
                    connection,
                    includeUserName: duplicateLbHosts.Contains(connection.Host)));
            }

            if (lastFmEnabled && _lastFmService.IsKeyRefused)
            {
                menu.Items.Add(CreateLastFmKeyRefusedItem());
            }

            if (globeLinked && globeState.IsOffline)
            {
                menu.Items.Add(CreateTrayGlobeOfflineItem());
            }

            foreach (var connection in listenBrainzConnections)
            {
                if (connection.IsOffline)
                {
                    menu.Items.Add(CreateTrayListenBrainzOfflineItem(
                        connection,
                        includeUserName: duplicateLbHosts.Contains(connection.Host)));
                }
            }

            if (lastFmEnabled)
            {
                menu.Items.Add(CreateLastFmProfileItem());
            }

            if (globeLinked
                && globeState.Profile is { } globeProfile
                && !string.IsNullOrWhiteSpace(globeProfile.UsernameWithoutAt))
            {
                menu.Items.Add(CreateGlobeProfileItem(globeProfile));
            }

            var lbProfileConnections = listenBrainzConnections
                .Where(static c => c.ProfileUri is not null)
                .ToList();
            var multipleLbProfiles = lbProfileConnections.Count > 1;
            foreach (var connection in lbProfileConnections)
            {
                menu.Items.Add(CreateListenBrainzProfileItem(connection, includeUserName: multipleLbProfiles));
            }

            menu.Items.Add(new Separator());
        }

        menu.Items.Add(exitItem);
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.AbsolutePoint;
        var cursor = System.Windows.Forms.Cursor.Position;
        var transformFromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var menuPoint = transformFromDevice.Transform(new Point(cursor.X, cursor.Y));
        menu.HorizontalOffset = menuPoint.X;
        menu.VerticalOffset = menuPoint.Y;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_trayContextMenu, menu))
            {
                _trayContextMenu = null;
            }
        };

        _trayContextMenu = menu;
        menu.IsOpen = true;
    }

    private MenuItem CreateTrayHeaderItem()
    {
        var item = new MenuItem
        {
            Header = $"{AppMetadata.Name} {AppMetadata.Version}",
            Icon = CreateMenuIcon("Resources/ico.ico"),
            FontWeight = FontWeights.Bold,
            Focusable = false,
            IsTabStop = false,
            Cursor = Cursors.Hand
        };
        item.Click += (_, _) =>
        {
            RestoreFromTray();
            ShowAboutWindow();
        };
        return item;
    }

    private static string EscapeMenuHeader(string text) => text.Replace("_", "__", StringComparison.Ordinal);

    private MenuItem CreateTrayScrobblingItem(bool useServiceName)
    {
        var item = new MenuItem
        {
            Header = useServiceName ? Loc.Get("ScrobbleToLastFm") : Loc.Get("EnableScrobbling"),
            IsCheckable = true,
            IsChecked = _settingsService.Settings.LastFm.ScrobblingEnabled
        };
        item.Click += (_, _) => ToggleScrobblingFromTray();
        return item;
    }

    private MenuItem CreateTrayGlobeScrobblingItem()
    {
        var item = new MenuItem
        {
            Header = Loc.Get("SendPlaysToGlobe"),
            IsCheckable = true,
            IsChecked = _settingsService.Settings.Social.SendPlaysToGlobe
        };
        item.Click += (_, _) => ToggleGlobeScrobblingFromTray();
        return item;
    }

    private MenuItem CreateTrayListenBrainzScrobblingItem(
        ListenBrainzConnectionState connection,
        bool includeUserName)
    {
        var label = FormatListenBrainzTrayLabel(connection, includeUserName);
        var connectionId = connection.ConnectionId;
        var nextEnabled = !connection.SendPlays;
        var item = new MenuItem
        {
            Header = EscapeMenuHeader(Loc.Get("SendPlaysToServer", label)),
            IsCheckable = true,
            IsChecked = connection.SendPlays
        };
        item.Click += (_, _) => _listenBrainzService.SetSendPlays(connectionId, nextEnabled);
        return item;
    }

    private static string FormatListenBrainzTrayLabel(
        ListenBrainzConnectionState connection,
        bool includeUserName)
    {
        var host = string.IsNullOrWhiteSpace(connection.Host) ? "ListenBrainz" : connection.Host;
        return includeUserName && !string.IsNullOrWhiteSpace(connection.UserName)
            ? $"{host} ({connection.UserName})"
            : host;
    }

    private static MenuItem CreateNowPlayingTrackItem(string trackName)
    {
        return new MenuItem
        {
            Header = EscapeMenuHeader(Loc.Get("NowPlaying", trackName)),
            Focusable = false,
            IsTabStop = false,
            StaysOpenOnClick = true,
            Cursor = Cursors.Arrow
        };
    }

    private MenuItem CreateLastFmKeyRefusedItem()
    {
        var item = new MenuItem
        {
            Header = Loc.Get("CheckItInSettings", LastFmService.KeyRefusedMessage),
            Icon = new Image
            {
                Source = GetSiteImageSource("Resources/Images/WarningIcon.png"),
                Width = 16,
                Height = 16
            }
        };
        item.Click += (_, _) =>
        {
            RestoreFromTray();
            ShowSettingsWindow();
        };
        return item;
    }

    private MenuItem CreateTrayGlobeOfflineItem()
    {
        var waiting = _globeListenQueue.Count;
        var suffix = waiting > 0
            ? " (" + Loc.Get("WaitingCount", waiting) + ")"
            : string.Empty;
        var item = new MenuItem
        {
            Header = Loc.Get("GlobeIsOffline", suffix),
            Icon = new Image
            {
                Source = GetSiteImageSource("Resources/Images/WarningIcon.png"),
                Width = 16,
                Height = 16
            }
        };
        item.Click += (_, _) => ShowSocialSettingsWindow();
        return item;
    }

    private MenuItem CreateTrayListenBrainzOfflineItem(
        ListenBrainzConnectionState connection,
        bool includeUserName)
    {
        var label = FormatListenBrainzTrayLabel(connection, includeUserName);
        var waiting = connection.WaitingCount;
        var suffix = waiting > 0
            ? " (" + Loc.Get("WaitingCount", waiting) + ")"
            : string.Empty;
        var item = new MenuItem
        {
            Header = EscapeMenuHeader(Loc.Get("ServiceOffline", label, suffix)),
            Icon = new Image
            {
                Source = GetSiteImageSource("Resources/Images/WarningIcon.png"),
                Width = 16,
                Height = 16
            }
        };
        item.Click += (_, _) => ShowScrobblingSettingsWindow();
        return item;
    }

    private MenuItem CreateLastFmProfileItem()
    {
        var username = _settingsService.Settings.LastFm.Username.Trim();
        var item = new MenuItem
        {
            Header = Loc.Get("ViewYourLastFmProfile"),
            IsEnabled = !string.IsNullOrWhiteSpace(username)
        };
        item.Click += (_, _) =>
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = $"https://www.last.fm/user/{Uri.EscapeDataString(username)}",
                UseShellExecute = true
            });
        };
        return item;
    }

    private MenuItem CreateGlobeProfileItem(GlobeProfile profile)
    {
        var profileUri = new Uri(
            _globeConnectionService.BaseUri,
            $"users/{Uri.EscapeDataString(profile.UsernameWithoutAt)}");
        var item = new MenuItem
        {
            Header = Loc.Get("ViewYourGlobeProfile")
        };
        item.Click += (_, _) =>
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = profileUri.AbsoluteUri,
                UseShellExecute = true
            });
        };
        return item;
    }

    private static MenuItem CreateListenBrainzProfileItem(
        ListenBrainzConnectionState connection,
        bool includeUserName)
    {
        var profileUri = connection.ProfileUri!;
        var header = includeUserName && !string.IsNullOrWhiteSpace(connection.UserName)
            ? Loc.Get("ViewListenBrainzUser", connection.UserName)
            : Loc.Get("ViewYourListenBrainzProfile");
        var item = new MenuItem
        {
            Header = EscapeMenuHeader(header)
        };
        item.Click += (_, _) =>
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = profileUri.AbsoluteUri,
                UseShellExecute = true
            });
        };
        return item;
    }

    private void ToggleGlobeScrobblingFromTray()
    {
        var current = _settingsService.Settings;
        _settingsService.Save(current with
        {
            Social = current.Social with
            {
                SendPlaysToGlobe = !current.Social.SendPlaysToGlobe
            }
        });
    }

    private bool _isTrayScrobbleValidationRunning;

    private async void ToggleScrobblingFromTray()
    {
        if (_isTrayScrobbleValidationRunning)
        {
            return;
        }

        var current = _settingsService.Settings;
        if (current.LastFm.ScrobblingEnabled)
        {
            _settingsService.Save(current with
            {
                LastFm = current.LastFm with { ScrobblingEnabled = false }
            });
            return;
        }

        if (!current.LastFm.HasScrobblingCredentials)
        {
            // Never let the tray flip scrobbling on without the credentials it
            // needs — send the user to the Last.fm settings instead.
            RestoreFromTray();
            ShowSettingsWindow();
            AppDialogWindow.ShowWarning(
                _settingsWindow is { IsVisible: true } settingsWindow ? settingsWindow : this,
                Loc.Get("ScrobblingNeedsMoreDetails"),
                Loc.Get("ScrobblingRequiresYourLastFmAPISecret"));
            return;
        }

        // Fields being filled in is not enough: prove them against Last.fm the
        // same way Settings does before the toggle may claim scrobbling is on.
        _isTrayScrobbleValidationRunning = true;
        try
        {
            var validation = await _lastFmService.ValidateCredentialsAsync(
                current.LastFm with { ScrobblingEnabled = true });
            if (!validation.IsSuccess)
            {
                AppDialogWindow.ShowWarning(
                    this,
                    Loc.Get("ScrobblingEnableFailed"),
                    validation.Message);
                return;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            _isTrayScrobbleValidationRunning = false;
        }

        var latest = _settingsService.Settings;
        _settingsService.Save(latest with
        {
            LastFm = latest.LastFm with { ScrobblingEnabled = true }
        });
    }

    private void NotifyIcon_MouseUp(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (e.Button == System.Windows.Forms.MouseButtons.Right)
        {
            Dispatcher.Invoke(ShowTrayContextMenu);
            return;
        }

        if (e.Button == System.Windows.Forms.MouseButtons.Left)
        {
            RestoreFromTray();
        }
    }

    private void HideToTray()
    {
        ResetCompactBurnDisc();
        SaveWindowPlacement();
        ResetAfterMinimizeAnimation();
        _isClosing = false;
        _allowClose = false;
        ShowInTaskbar = false;
        Hide();
    }

    private void RestoreFromTray()
    {
        if (IsVisible)
        {
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            ShowInTaskbar = true;
            Activate();
            return;
        }

        var alreadyShownOnce = _hasShownWindow;
        _isClosing = false;
        _allowClose = false;
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        Show();
        Activate();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => UpdateTaskbarPlaybackButtons(Snapshot));
        if (alreadyShownOnce)
        {
            ResetAfterMinimizeAnimation();
            PlayOpenAnimation();
        }
    }

    private void ExitApplication()
    {
        _isExitingFromTray = true;
        _allowClose = false;
        _trayContextMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        _trayContextMenu = null;
        PlayCloseAnimation();
    }

    private bool ShouldCloseToTray()
    {
        return !_isExitingFromTray && _settingsService.Settings.Behavior.CloseToTray;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        EnableShellMinimizeStyles();
        AttachWindowShellHook();
        InitializeVolume();
    }

    private void AttachWindowShellHook()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        _windowHwndSource?.RemoveHook(WindowShellHook);
        _windowHwndSource = HwndSource.FromHwnd(handle);
        _windowHwndSource?.AddHook(WindowShellHook);
    }

    private IntPtr WindowShellHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is WmThemeChanged or WmSysColorChange
            || (msg == WmSettingChange && IsTaskbarThemeSettingChange(lParam)))
        {
            UpdateTaskbarPlaybackButtons(Snapshot);
        }

        return IntPtr.Zero;
    }

    private static bool IsTaskbarThemeSettingChange(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero)
        {
            return true;
        }

        var area = Marshal.PtrToStringUni(lParam);
        return string.Equals(area, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase)
            || string.Equals(area, "WindowsThemeElement", StringComparison.OrdinalIgnoreCase);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SaveWindowPlacement();

        if (!_allowClose)
        {
            e.Cancel = true;
            PlayCloseAnimation();
            return;
        }

        base.OnClosing(e);
    }

    private void RestoreWindowPlacement()
    {
        try
        {
            if (!File.Exists(WindowPlacementPath))
            {
                return;
            }

            var json = File.ReadAllText(WindowPlacementPath);
            var placement = JsonSerializer.Deserialize<WindowPlacement>(json);
            if (placement is null || !IsFinite(placement.Left) || !IsFinite(placement.Top))
            {
                return;
            }

            var constrained = ConstrainToVirtualScreen(
                placement.Left,
                placement.Top,
                CurrentCompactWidth,
                CurrentCompactHeight);
            Left = constrained.X;
            Top = constrained.Y;
        }
        catch
        {
        }
    }

    private void SaveWindowPlacement()
    {
        if (!_hasShownWindow)
        {
            return;
        }

        var placementLeft = _isFullscreen ? _preFullscreenLeft : _isMusicInfoMode && !_musicInfoCompactBounds.IsEmpty
            ? UseCompactSideActionButtons
                ? _musicInfoCompactBounds.Left - CompactSideRailWidth
                : _musicInfoCompactBounds.Left
            : Left;
        var placementTop = _isFullscreen ? _preFullscreenTop : _isMusicInfoMode && !_musicInfoCompactBounds.IsEmpty
            ? UseCompactSideActionButtons
                ? _musicInfoCompactBounds.Top + CompactTitleRowHeight
                : _musicInfoCompactBounds.Top
            : Top;
        if (!IsFinite(placementLeft) || !IsFinite(placementTop) || WindowState == WindowState.Minimized)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(WindowPlacementPath)!);
            var placement = new WindowPlacement(placementLeft, placementTop);
            var json = JsonSerializer.Serialize(placement);
            File.WriteAllText(WindowPlacementPath, json);
        }
        catch
        {
        }
    }

    private static Point ConstrainToVirtualScreen(double left, double top, double width, double height)
    {
        var visibleWidth = Math.Min(width, 96);
        var visibleHeight = Math.Min(height, 72);
        var minLeft = SystemParameters.VirtualScreenLeft - width + visibleWidth;
        var maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - visibleWidth;
        var minTop = SystemParameters.VirtualScreenTop;
        var maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - visibleHeight;

        return new Point(
            Math.Clamp(left, minLeft, maxLeft),
            Math.Clamp(top, minTop, maxTop));
    }

    private static bool IsFinite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    protected override void OnClosed(EventArgs e)
    {
        StopUpdates();
        CloseDownloads();
        _windowHwndSource?.RemoveHook(WindowShellHook);
        _windowHwndSource = null;
        CompositionTarget.Rendering -= TimelineCompositionTarget_Rendering;
        CancelMusicInfoExitRenderingWait();
        _burnDiscArtworkCts.Cancel();
        _burnDiscArtworkCts.Dispose();
        CancelBurnDiscReading();
        var burnPresentationArtworkCts = Interlocked.Exchange(ref _burnPresentationArtworkCts, null);
        burnPresentationArtworkCts?.Cancel();
        burnPresentationArtworkCts?.Dispose();
        _mediaPollTimer.Stop();
        _fullscreenLyricsInactivityTimer.Stop();
        _pausedLyricsScrollTimer.Stop();
        _compactHoverLeaveTimer.Stop();
        StopLyricsScrollAnimation();
        StopMusicInfoLyricsScrollAnimation();
        _loadingIconTimer.Stop();
        StopCoverLoadingTimers();
        _seekToolTipHideTimer.Stop();
        _volumeToolTipHideTimer.Stop();
        _lyricsRefreshCts?.Cancel();
        _lyricsRefreshCts?.Dispose();
        _lastFmCts?.Cancel();
        _lastFmCts?.Dispose();
        _scrobbleState?.DurationLookup?.Cancel();
        _lastFmScrobbleCts?.Cancel();
        _lastFmScrobbleCts?.Dispose();
        _animatedArtworkCts?.Cancel();
        _animatedArtworkCts?.Dispose();
        StopAnimatedArtwork();
        MusicInfoPanel.TintChanged -= MusicInfoPanel_TintChanged;
        MusicInfoPanel.ArtistPhotoPreviewRequested -= MusicInfoPanel_ArtistPhotoPreviewRequested;
        MusicInfoPanel.Dispose();
        foreach (var window in GetOpenGlassToolWindows().ToArray())
        {
            window.CloseImmediately();
        }
        _settingsWindow?.Close();
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _globeConnectionService.LinkRevoked -= GlobeConnectionService_LinkRevoked;
        _globeConnectionService.BackOnline -= ServiceBackOnline;
        _listenBrainzService.BackOnline -= NotifyBackOnline;
        _discordRichPresenceService.BackOnline -= ServiceBackOnline;
        _lastFmService.BackOnline -= ServiceBackOnline;
        _globeConnectionService.ServerUnavailable -= GlobeConnectionService_ServerUnavailable;
        _listenBrainzService.StateChanged -= ListenBrainzService_StateChanged;
        _listenBrainzService.TokenRevoked -= ListenBrainzService_TokenRevoked;
        _listenBrainzService.ServerUnavailable -= ListenBrainzService_ServerUnavailable;
        _discordRichPresenceService.PresenceUnavailable -= DiscordRichPresenceService_PresenceUnavailable;
        if (_notifyIcon is not null)
        {
            _notifyIcon.MouseUp -= NotifyIcon_MouseUp;
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
        _trayContextMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        _trayContextMenu = null;
        _volumeService.Changed -= VolumeService_Changed;
        _volumeService.Dispose();
        _discordRichPresenceService.Dispose();
        _lastFmService.Dispose();
        _musicBrainzService.Dispose();
        _itunesCoverArtService.Dispose();
        _artistArtworkService.Dispose();
        _wikimediaSummaryService.Dispose();
        _globeConnectionService.Dispose();
        _listenBrainzService.Dispose();
        _lyricsService.Dispose();
        _animatedArtworkService.Dispose();
        _mediaService.Dispose();
        _assetCacheService.CacheCleared -= AssetCacheService_CacheCleared;
        _assetCacheService.PrepareForClearAsync = null;
        _assetCacheService.Dispose();
        base.OnClosed(e);
        Application.Current?.Shutdown();
    }

    private Task PrepareForAssetCacheClearAsync(IReadOnlySet<AssetCacheCategory> categories)
    {
        if (!categories.Contains(AssetCacheCategory.AnimatedCovers))
        {
            return Task.CompletedTask;
        }

        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return Task.CompletedTask;
        }

        return Dispatcher.InvokeAsync(() =>
        {
            _animatedArtworkCts?.Cancel();
            _animatedArtworkCts?.Dispose();
            _animatedArtworkCts = null;
            _animatedArtworkGeneration++;
            StopAnimatedArtwork();
            _animatedArtworkKey = string.Empty;
            _animatedArtworkFile = null;
        }).Task;
    }

    private void AssetCacheService_CacheCleared(object? sender, AssetCacheClearedEventArgs e)
    {
        if (e.Contains(AssetCacheCategory.AlbumCovers) || e.Contains(AssetCacheCategory.MusicInfo))
        {
            _discordRichPresenceService.ClearMemoryCache();
        }

        if (e.Contains(AssetCacheCategory.MusicInfo))
        {
            _classicalComposerResolver.ClearMemoryCache();
        }

        if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
        {
            _ = Dispatcher.BeginInvoke(() => MusicInfoPanel.ClearMemoryCaches(e.Categories));
        }
    }

    private async Task<OnlineCoverArtLookupResult?> ResolveOnlineCoverArtAsync(
        MediaSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var musicBrainzCover = await _musicBrainzService.FetchTrackCoverArtworkWithUrlAsync(
            snapshot.Title,
            snapshot.Artist,
            snapshot.Album,
            snapshot.Duration,
            cancellationToken);
        if (musicBrainzCover is { HasImageBytes: true })
        {
            return musicBrainzCover;
        }

        return await _itunesCoverArtService.FetchTrackCoverArtworkWithUrlAsync(
            snapshot.Title,
            snapshot.Artist,
            snapshot.Album,
            snapshot.Duration,
            cancellationToken);
    }

    private async Task<string?> ResolveOnlineCoverArtUrlAsync(
        MediaSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var cachedUrl = _mediaService.TryGetCachedOnlineCoverArtUrl(snapshot);
        if (!string.IsNullOrWhiteSpace(cachedUrl))
        {
            return cachedUrl;
        }

        var musicBrainzUrl = await _musicBrainzService.FetchTrackCoverArtworkUrlAsync(
            snapshot.Title,
            snapshot.Artist,
            snapshot.Album,
            snapshot.Duration,
            cancellationToken);
        if (!string.IsNullOrWhiteSpace(musicBrainzUrl))
        {
            return musicBrainzUrl;
        }

        return await _itunesCoverArtService.FetchTrackCoverArtworkUrlAsync(
            snapshot.Title,
            snapshot.Artist,
            snapshot.Album,
            snapshot.Duration,
            cancellationToken);
    }

    private void EnableShellMinimizeStyles()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLong(handle, GwlStyle);
        SetWindowLong(handle, GwlStyle, style | WsSysMenu | WsMinimizeBox);
    }

    private void ApplyRoundedWindowRegion()
    {
        if (_isResizingPlayer || _isFullscreen || _isMusicInfoMode || _isBurnDiscOverflowActive)
        {
            return;
        }
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var source = PresentationSource.FromVisual(this);
        var transform = source?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        var pixelWidth = Math.Max(1, (int)Math.Round(ActualWidth * transform.M11));
        var pixelHeight = Math.Max(1, (int)Math.Round(ActualHeight * transform.M22));
        var radius = Math.Max(1, (int)Math.Round(18 * Math.Max(transform.M11, transform.M22)));
        var region = CreateRoundRectRgn(0, 0, pixelWidth + 1, pixelHeight + 1, radius, radius);

        if (region != IntPtr.Zero && SetWindowRgn(handle, region, true) == 0)
        {
            DeleteObject(region);
        }
    }

    private void ApplyMusicInfoWindowRegion()
    {
        if (!_isMusicInfoMode)
        {
            return;
        }

        // A resting region would clip the moving tab, shadow or artwork.
        // The transparent HWND already spans the entire sweep.
        if (_isMusicInfoLyricsTransitioning || _isMusicInfoTransitioning)
        {
            ClearRoundedWindowRegion();
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        var source = PresentationSource.FromVisual(this);
        if (handle == IntPtr.Zero || source?.CompositionTarget is not { } compositionTarget)
        {
            return;
        }

        var transform = compositionTarget.TransformToDevice;
        var scaleX = _musicInfoScale * transform.M11;
        var scaleY = _musicInfoScale * transform.M22;
        var combinedRegion = CreateRectRgn(0, 0, 0, 0);
        if (combinedRegion == IntPtr.Zero)
        {
            return;
        }

        var succeeded = false;
        try
        {
            UnionRoundedRegion(combinedRegion, new Rect(28, 106, 692, 414), 19, scaleX, scaleY);
            var heroRegion = new Rect(10, 20, 176, 176);
            UnionRoundedRegion(combinedRegion, heroRegion, 17, scaleX, scaleY);
            UnionRoundedRegion(combinedRegion, new Rect(346, 88, 372, 104), 19, scaleX, scaleY);
            if (MusicInfoLyricsPanel.Visibility == Visibility.Visible)
            {
                UnionRoundedRegion(
                    combinedRegion,
                    new Rect(
                        MusicInfoLyricsPanelLeft - MusicInfoLyricsShadowPadding,
                        MusicInfoLyricsPanelTop - MusicInfoLyricsShadowPadding,
                        MusicInfoLyricsPanelWidth + (MusicInfoLyricsShadowPadding * 2),
                        MusicInfoLyricsPanelHeight + (MusicInfoLyricsShadowPadding * 2)),
                    17,
                    scaleX,
                    scaleY);
            }
            succeeded = SetWindowRgn(handle, combinedRegion, true) != 0;
        }
        finally
        {
            if (!succeeded)
            {
                DeleteObject(combinedRegion);
            }
        }
    }

    private static void UnionRoundedRegion(
        IntPtr destination,
        Rect bounds,
        double radius,
        double scaleX,
        double scaleY)
    {
        var left = (int)Math.Floor(bounds.Left * scaleX);
        var top = (int)Math.Floor(bounds.Top * scaleY);
        var right = (int)Math.Ceiling(bounds.Right * scaleX) + 1;
        var bottom = (int)Math.Ceiling(bounds.Bottom * scaleY) + 1;
        var ellipseWidth = Math.Max(1, (int)Math.Round(radius * 2 * scaleX));
        var ellipseHeight = Math.Max(1, (int)Math.Round(radius * 2 * scaleY));
        var source = CreateRoundRectRgn(left, top, right, bottom, ellipseWidth, ellipseHeight);
        if (source == IntPtr.Zero)
        {
            return;
        }

        CombineRgn(destination, destination, source, RgnOr);
        DeleteObject(source);
    }

    private void ClearRoundedWindowRegion()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
        {
            SetWindowRgn(handle, IntPtr.Zero, true);
        }
    }

    private const int GwlStyle = -16;
    private const int WsSysMenu = 0x00080000;
    private const int WsMinimizeBox = 0x00020000;
    private const int SwMinimize = 6;
    private const int RgnOr = 2;
    private const int WmSysColorChange = 0x0015;
    private const int WmSettingChange = 0x001A;
    private const int WmThemeChanged = 0x031A;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern int CombineRgn(IntPtr destination, IntPtr source1, IntPtr source2, int combineMode);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isMusicInfoMode)
        {
            if (_isMusicInfoLyricsVisible || _isMusicInfoLyricsTransitioning)
            {
                SetMusicInfoLyricsVisible(false);
                e.Handled = true;
                return;
            }

            CloseMusicInfoMode();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && _isFullscreen)
        {
            SetFullscreenMode(false);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _isLyricsMode)
        {
            SetLyricsMode(false);
            e.Handled = true;
        }
    }

    private void FullscreenButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingMusicInfoPageAfterFullscreen is not null || _isMusicInfoTransitioning)
        {
            return;
        }

        SetFullscreenMode(!_isFullscreen);
    }

    private void SetFullscreenMode(bool isFullscreen)
    {
        if (isFullscreen && _pendingMusicInfoPageAfterFullscreen is not null)
        {
            return;
        }

        if (isFullscreen && _isMusicInfoMode)
        {
            _restoreFullscreenAfterMusicInfo = true;
            CloseMusicInfoMode();
            return;
        }

        if (_isLeavingFullscreen || _isFullscreen == isFullscreen)
        {
            return;
        }

        if (!isFullscreen)
        {
            LeaveFullscreen();
            return;
        }

        var screenArt = CapturePlayerReturnBounds();
        SizeForFullscreen();
        ShowFullscreenPlayer(screenArt, _preFullscreenLyrics);
    }

    // Information can lead straight into fullscreen. Save the player once,
    // before either view replaces it, including any interrupted cover motion.
    private Rect CapturePlayerReturnBounds()
    {
        if (_isCollapsingExpanded) FinishExpandedCollapse();
        UpdateLayout();
        var source = _isExpanded ? ExpandedPanel : AlbumArtFrame;
        var screenArt = ScreenBounds(source);
        // An interrupted expansion starts fullscreen at the moving cover, but
        // must return to the settled square even if the user exits immediately.
        var returnArt = screenArt;
        if (_isExpanded)
        {
            var slot = new Rect((Point)VisualTreeHelper.GetOffset(ExpandedPanel), ExpandedPanel.RenderSize);
            returnArt = new Rect(GlassSurface.PointToScreen(slot.TopLeft), GlassSurface.PointToScreen(slot.BottomRight));
        }

        _preFullscreenLeft = Left;
        _preFullscreenTop = Top;
        _preFullscreenWidth = Width;
        _preFullscreenHeight = Height;
        _preFullscreenExpanded = _isExpanded;
        _preFullscreenLyrics = _isLyricsMode;
        _preFullscreenSideRail = _isSideRailActive;
        _fullscreenReturnArtScreen = returnArt;
        return screenArt;
    }

    private void SizeForFullscreen()
    {
        MinWidth = 0;
        MinHeight = 0;
        MaxWidth = double.PositiveInfinity;
        MaxHeight = double.PositiveInfinity;
        // A maximize would first move the old layered bitmap to the
        // monitor origin. Use the same borderless resize as Information.
        var monitor = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).Bounds;
        var dpi = VisualTreeHelper.GetDpi(this);
        ResizeWithPlayerFrame(new Rect(monitor.X / dpi.DpiScaleX, monitor.Y / dpi.DpiScaleY,
            monitor.Width / dpi.DpiScaleX, monitor.Height / dpi.DpiScaleY));
    }

    private void ShowFullscreenPlayer(Rect screenArt, bool restoreLyrics)
    {
        ResetExpandedMotion();
        _isFullscreen = true;
        ClearPausedScrollLighting();
        UpdateAllLyricOffsetOverlayVisibility();

        // Recycle ChromeButtons: fullscreen keeps only its exit control visible.
        CloseButton.Visibility = Visibility.Collapsed;
        CollapseExpandedButton.Visibility = Visibility.Collapsed;
        TopmostButton.Visibility = Visibility.Collapsed;
        MinimizeButton.Visibility = Visibility.Collapsed;

        // Update fullscreen toggle path data & tooltip to exit fullscreen arrows
        FullscreenButtonPath.Data = Geometry.Parse("M 1,5 L 5,5 L 5,1 M 5,5 L 1,1 M 11,7 L 7,7 L 7,11 M 7,7 L 11,11");
        FullscreenButton.ToolTip = Loc.Get("ExitFullscreen");

        // Remove immersion borders
        CancelCompactHoverLeaveTimer();
        ApplyCompactChromeLayout(isCompact: false);
        PlayerCardBorder.Visibility = Visibility.Collapsed;
        PlayerCardBorder.CornerRadius = new CornerRadius(0);
        InnerGlassBorder.BorderThickness = new Thickness(0);

        HideCompactContentImmediately();
        ExpandedPanel.Visibility = Visibility.Collapsed;
        HideLyricsDrawer();

        FullscreenPanel.Visibility = Visibility.Visible;
        FullscreenPanel.IsHitTestVisible = true;

        SyncFullscreenPlaybackState();
        var hasLyrics = Lyrics.Status is LyricsStatus.Synced or LyricsStatus.Plain;
        SetFullscreenLyricsVisible(restoreLyrics && hasLyrics, entering: true);
        PlayerMotion.Move(FullscreenArtBorder, FullscreenSurface, 390, from: LocalBounds(screenArt, FullscreenSurface));
        PlayerMotion.Fade(FullscreenBackdrop, 1, 305, from: 0);
        PlayerMotion.Fade(FullscreenDetails, 1, 210, delay: 145, from: 0);
    }

    private static Rect ScreenBounds(FrameworkElement element) => new(
        element.PointToScreen(new Point()), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));

    private static Rect LocalBounds(Rect screen, FrameworkElement host) => new(
        host.PointFromScreen(screen.TopLeft), host.PointFromScreen(screen.BottomRight));

    private void RevealCompactDetails()
    {
        // The moving cover has already landed. Fade the glass and text around
        // it without making the thumbnail disappear at the native size change.
        MediaPanel.BeginAnimation(OpacityProperty, null);
        MediaPanel.Opacity = 1;
        if (MediaPanel.Background is { IsFrozen: false } background)
        {
            var fade = PlayerMotion.Tween(0, 1, 150);
            fade.FillBehavior = FillBehavior.Stop;
            background.BeginAnimation(Brush.OpacityProperty, fade);
        }
        PlayerMotion.Fade(CompactMetadataGrid, 1, 150, from: 0);
        PlayerMotion.Fade(PlayerCardBorder, 1, 150, from: 0);
    }

    private void LeaveFullscreen()
    {
        _isLeavingFullscreen = true;
        FullscreenPanel.IsHitTestVisible = false;
        PlayerMotion.Fade(FullscreenDetails, 0, 145);
        PlayerMotion.Fade(FullscreenLyricsPanel, 0, 145);
        PlayerMotion.Fade(FullscreenBackdrop, 0, 245, delay: 65);
        var destination = _fullscreenReturnArtScreen;
        var sheet = Rect.Empty;
        if (_pendingMusicInfoPageAfterFullscreen is not null)
        {
            sheet = PlanMusicInfoWindow();
            var hero = MusicInfoPanel.HeroArtworkFrame;
            var bounds = new Rect(Canvas.GetLeft(hero), Canvas.GetTop(hero), hero.Width, hero.Height);
            bounds.Scale(_musicInfoScale, _musicInfoScale);
            bounds.Offset(sheet.Left, sheet.Top);
            var pixels = VisualTreeHelper.GetDpi(this);
            bounds.Scale(pixels.DpiScaleX, pixels.DpiScaleY);
            destination = bounds;
        }
        PlayerMotion.Move(FullscreenArtBorder, FullscreenSurface, 325, to: LocalBounds(destination, FullscreenSurface),
            completed: () => RestoreWindowAfterFullscreen(sheet));
    }

    private Rect GetPlayerBoundsAfterFullscreen()
    {
        if (_preFullscreenExpanded)
            return new Rect(_preFullscreenLeft, _preFullscreenTop, _preFullscreenWidth, _preFullscreenHeight);

        var left = _preFullscreenLeft;
        var top = _preFullscreenTop;
        if (UseCompactSideActionButtons != _preFullscreenSideRail)
        {
            left += UseCompactSideActionButtons ? -CompactSideRailWidth : CompactSideRailWidth;
            top += UseCompactSideActionButtons ? CompactTitleRowHeight : -CompactTitleRowHeight;
        }
        var height = _preFullscreenLyrics ? CurrentCompactHeight + LyricsHeight - CompactHeight : CurrentCompactHeight;
        var position = ConstrainToVirtualScreen(left, top, CurrentCompactWidth, height);
        if (!_preFullscreenLyrics && Math.Abs(_preFullscreenHeight - ExpandedSize) <= 0.5) height = ExpandedSize;
        return new Rect(position, new Size(CurrentCompactWidth, height));
    }

    private void RestoreWindowAfterFullscreen(Rect sheet)
    {
        var page = _pendingMusicInfoPageAfterFullscreen;
        _pendingMusicInfoPageAfterFullscreen = null;
        var openingInfo = page.HasValue && !sheet.IsEmpty && !_isClosing && IsVisible
            && Snapshot.HasSession && !string.IsNullOrWhiteSpace(Snapshot.Title);
        var landedArt = ScreenBounds(FullscreenArtBorder);
        _preFullscreenExpanded &= Snapshot.CoverArt is not null;
        var bounds = openingInfo ? sheet : GetPlayerBoundsAfterFullscreen();
        ResizeWithPlayerFrame(bounds);
        _isFullscreen = false;
        _isFullscreenLyrics = false;
        _fullscreenLyricsInactivityTimer.Stop();
        ClearPausedScrollLighting();
        UpdateAllLyricOffsetOverlayVisibility();
        FullscreenArtBorder.RenderTransform = Transform.Identity;
        FullscreenDetails.RenderTransform = Transform.Identity;
        FullscreenLyricsPanel.Visibility = Visibility.Collapsed;
        FullscreenPanel.Visibility = Visibility.Collapsed;

        // Restore other chrome buttons visibility and exit state icon
        CloseButton.Visibility = Visibility.Visible;
        MinimizeButton.Visibility = Visibility.Visible;
        TopmostButton.Visibility = Visibility.Visible;
        FullscreenButtonPath.Data = Geometry.Parse("M 1,6 L 1,1 L 6,1 M 1,1 L 7,7 M 14,9 L 14,14 L 9,14 M 14,14 L 8,8");
        FullscreenButton.ToolTip = Loc.Get("Fullscreen");

        // Restore immersion borders
        PlayerCardBorder.Visibility = Visibility.Visible;
        PlayerCardBorder.CornerRadius = new CornerRadius(9);
        InnerGlassBorder.BorderThickness = new Thickness(1);
        _isExpanded = false;
        var returningToCompact = !_preFullscreenExpanded;
        ApplyCompactChromeLayout(isCompact: returningToCompact);

        MinWidth = 218;
        MinHeight = 144;
        MaxWidth = MusicInfoSurfaceWidth;
        MaxHeight = 660;

        _isLeavingFullscreen = false;
        if (openingInfo)
        {
            _restoreFullscreenAfterMusicInfo = true;
            _restoreExpandedBehindLyricsAfterMusicInfo = _restoreExpandedAfterLyrics;
            if (_isLyricsMode) CollapseLyricsImmediatelyForMusicInfo();
            OpenMusicInfoSheet(page!.Value, landedArt, playerGlass: null, fadeCompact: false);
            return;
        }
        _isMusicInfoTransitioning = false;
        if (returningToCompact && !_preFullscreenLyrics && bounds.Height == ExpandedSize)
            SizeCompactSurface();

        ApplyRoundedWindowRegion();
        if (returningToCompact) RevealCompactDetails();

        if (_preFullscreenLyrics)
        {
            var restoreExpanded = _restoreExpandedAfterLyrics;
            _isLyricsMode = false;
            SetLyricsMode(true, resuming: true);
            _restoreExpandedAfterLyrics = restoreExpanded;
        }
        else if (_preFullscreenExpanded)
        {
            SetExpandedMode(true, animate: false);
        }
        else
        {
            SetCompactChromeVisible(true);
        }
    }

    private void SetFullscreenLyricsVisible(bool visible, bool entering = false)
    {
        if (_isLeavingFullscreen || (!entering && visible == _isFullscreenLyrics)) return;

        // Leave the lyrics column in place during both directions. Only the
        // player's span changes, so the outgoing text keeps its line breaks.
        var art = PlayerMotion.Bounds(FullscreenArtBorder, FullscreenSurface);
        var details = PlayerMotion.Bounds(FullscreenDetails, FullscreenSurface);
        _isFullscreenLyrics = visible;
        FullscreenPill.LyricsButton.ToolTip = visible ? Loc.Get("HideLyrics") : Loc.Get("Lyrics");
        Grid.SetColumnSpan(FullscreenInfoPanel, visible ? 1 : 3);
        SetFullscreenArtSize();
        FullscreenLyricsPanel.IsHitTestVisible = visible;

        if (visible)
        {
            FullscreenLyricsPanel.Visibility = Visibility.Visible;
            RenderFullscreenLyricsState();
        }
        else
        {
            _fullscreenLyricsInactivityTimer.Stop();
            ClearPausedScrollLighting(LyricSurface.Fullscreen);
        }
        UpdateLayout();
        if (!entering)
        {
            PlayerMotion.Move(FullscreenArtBorder, FullscreenSurface, 340, from: art);
            PlayerMotion.Move(FullscreenDetails, FullscreenSurface, 340, from: details);
        }

        if (visible)
        {
            UpdateSyncedLyricsUi(GetCurrentPosition(), isFullscreen: true);
            SlideFullscreenLyrics(opening: true);
            PlayerMotion.Fade(FullscreenLyricsPanel, 1, 240, delay: 65);
        }
        else if (!entering)
        {
            SlideFullscreenLyrics(opening: false);
            PlayerMotion.Fade(FullscreenLyricsPanel, 0, 215, completed: () =>
            {
                if (!_isFullscreenLyrics) FullscreenLyricsPanel.Visibility = Visibility.Collapsed;
            });
        }
        UpdateAllLyricOffsetOverlayVisibility();
    }

    private void SlideFullscreenLyrics(bool opening)
    {
        const double travel = 52;
        var start = opening && FullscreenLyricsPanel.Opacity <= 0
            ? travel : FullscreenLyricsPanel.RenderTransform.Value.OffsetX;
        var shift = new TranslateTransform(start, 0);
        FullscreenLyricsPanel.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty,
            PlayerMotion.Tween(start, opening ? 0 : travel, opening ? 315 : 215));
    }

    private void SetFullscreenArtSize()
    {
        var desired = _isFullscreenLyrics ? 460.0 : 560.0;
        var height = FullscreenSurface.ActualHeight > 0 ? FullscreenSurface.ActualHeight : SystemParameters.WorkArea.Height;
        var margin = FullscreenContentGrid.Margin;
        // Reserve the fixed title/progress/control stack under the art.
        var size = Math.Min(desired, Math.Max(300.0, height - margin.Top - margin.Bottom - 205.0));
        FullscreenArtBorder.Width = size;
        FullscreenArtBorder.Height = size;
    }

    private void SyncFullscreenPlaybackState()
    {
        FullscreenTitleText.Text = Snapshot.Title;
        FullscreenArtistText.Text = Snapshot.Description;
        SetImageSourceIfChanged(FullscreenArtImage, Snapshot.CoverArt);
        SetImageSourceIfChanged(FullscreenBlurredArtImage, GetArtworkBackdropSource(Snapshot.CoverArt));
        FullscreenArtPlaceholder.Visibility = Snapshot.CoverArt is null ? Visibility.Visible : Visibility.Collapsed;
        
        ApplyArtworkTint(Snapshot.CoverArt);
        
        var canSeek = Snapshot.CanSeek && Snapshot.Duration > TimeSpan.Zero;
        foreach (var slider in ProgressSliders)
        {
            SetControlDisabledState(slider, canSeek);
            slider.Maximum = Math.Max(1, Snapshot.Duration.TotalSeconds);
        }
        
        SyncVolumeControls();
    }

    private void RenderFullscreenLyricsState()
    {
        var visible = _isFullscreen && _isFullscreenLyrics && !_isLeavingFullscreen;
        if (ReferenceEquals(_renderedFullscreenLyrics, Lyrics))
        {
            if (visible)
            {
                _isUserBrowsingFullscreenLyrics = false;
                // Force the first update even before the first timed line.
                _activeFullscreenLyricIndex = -2;
            }
            return;
        }
        if (!visible && _renderedFullscreenLyrics is null) return;

        _renderedFullscreenLyrics = visible ? Lyrics : null;
        FullscreenLyricsStackPanel.Children.Clear();
        _fullscreenLyricBlocks.Clear();
        _fullscreenLyricVisuals.Clear();
        _fullscreenLyricWaitIndicators.Clear();
        _activeFullscreenLyricIndex = -1;
        _activeFullscreenLyricWaitIndicatorIndex = -1;
        _isUserBrowsingFullscreenLyrics = false;
        _fullscreenLyricsInactivityTimer.Stop();
        ClearPausedScrollLighting(LyricSurface.Fullscreen);
        _fullscreenLyricsFooterPanel = null;
        _fullscreenLyricsTopSpacer = null;
        _fullscreenLyricsBottomSpacer = null;
        if (!visible) return;

        var status = Lyrics.Status;
        if (status is LyricsStatus.Synced or LyricsStatus.Plain)
        {
            FullscreenLyricsMessagePanel.Visibility = Visibility.Collapsed;
            _fullscreenLyricsTopSpacer = AddFullscreenLyricsSpacer();

            if (status == LyricsStatus.Synced)
            {
                RenderSyncedLyrics(
                    FullscreenLyricsStackPanel,
                    _fullscreenLyricBlocks,
                    _fullscreenLyricVisuals,
                    _fullscreenLyricWaitIndicators,
                    isFullscreen: true);
            }
            else
            {
                RenderPlainLyrics(FullscreenLyricsStackPanel, _fullscreenLyricBlocks, isFullscreen: true);
            }
            
            AddFullscreenLyricsInfoFooter();
            _fullscreenLyricsBottomSpacer = AddFullscreenLyricsSpacer();
            return;
        }

        FullscreenLyricsMessagePanel.Visibility = Visibility.Visible;
        FullscreenLyricsMessageText.Text = Lyrics.Message;
    }

    private Border AddFullscreenLyricsSpacer()
    {
        var spacer = new Border { Height = GetCurrentArtCenterY(), Opacity = 0, IsHitTestVisible = false };
        FullscreenLyricsStackPanel.Children.Add(spacer);
        return spacer;
    }

    private void UpdateFullscreenLyricWaitIndicators(TimeSpan position)
    {
        UpdateLyricWaitIndicators(
            _fullscreenLyricWaitIndicators,
            position,
            ref _activeFullscreenLyricWaitIndicatorIndex,
            _activeFullscreenLyricIndex,
            _isUserBrowsingFullscreenLyrics,
            isFullscreen: true);
    }

    private void FullscreenLyricsViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        BrowseLyrics(e, isFullscreen: true);
    }

    private void FullscreenLayout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isFullscreen && ReferenceEquals(sender, FullscreenSurface))
        {
            SetFullscreenArtSize();
        }

        if (_isFullscreen && _isFullscreenLyrics)
        {
            GetCurrentArtCenterY();

            if (!_isUserBrowsingFullscreenLyrics)
            {
                if (_activeFullscreenLyricIndex >= 0 && _fullscreenLyricBlocks.Count > _activeFullscreenLyricIndex)
                {
                    CenterActiveLyric(_activeFullscreenLyricIndex, isFullscreen: true);
                }
            }
        }
    }

    private static void SetStartup(bool enable, bool startInTray)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key is null)
            {
                return;
            }

            if (!enable)
            {
                key.DeleteValue("Mystral", throwOnMissingValue: false);
                return;
            }

            var command = DesktopActivationService.BuildStartupCommand(
                Environment.ProcessPath,
                System.Reflection.Assembly.GetEntryAssembly()?.Location,
                startInTray);
            if (!string.IsNullOrWhiteSpace(command))
            {
                key.SetValue("Mystral", command);
            }
        }
        catch
        {
            // Suppress registry errors
        }
    }

}
