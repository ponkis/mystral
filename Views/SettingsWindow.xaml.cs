using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Mystral.Configuration;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class SettingsWindow : Window
{
    private static readonly Color DefaultPlayerThemeColorValue = Color.FromRgb(0x4A, 0x52, 0x58);
    private const int MaximumSocialAvatarDownloadBytes = 5 * 1024 * 1024;
    private const int MaximumSocialAvatarSourceDimension = 8192;
    private const long MaximumSocialAvatarSourcePixels = 32L * 1024 * 1024;
    private const int MaximumSocialAvatarAspectRatio = 20;
    private const int SocialAvatarDecodeDimension = 256;
    private readonly AppSettingsService _settingsService;
    private readonly LastFmService _lastFmService;
    private readonly GlobeConnectionService _globeConnectionService;
    private readonly ListenBrainzConnectionService _listenBrainzService;
    private readonly DiscordRichPresenceService _discordRichPresenceService;
    private readonly MediaSessionService _mediaSessionService;
    private readonly AssetCacheService _assetCacheService;
    private readonly MediaAppDiscoveryService _mediaAppDiscoveryService = new();
    private readonly Dictionary<string, MediaAppRule> _selectedSourceRules = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MediaAppRule> _knownSourceRules = new(StringComparer.Ordinal);
    private readonly List<CacheCategoryDisplayItem> _cacheCategoryItems = [];
    private AssetCacheStats? _latestCacheStats;
    private int _cacheStatsRefreshGeneration;
    private bool _isClearingCache;
    private string _cacheActionFeedback = string.Empty;
    private bool _cacheActionFeedbackIsWarning;
    private bool _isLoadingSettings;
    private bool _isUpdatingThemeControls;
    private bool _isUpdatingDefaultLyricOffset;
    private TimeSpan _defaultLyricOffset = TimeSpan.Zero;
    private bool _hasUnsavedChanges;
    private bool _isClosingConfirmed;
    private bool _isSaving;
    private bool _isCloseRequestPending;
    private bool _isSocialAccountLinked;
    private bool _isSocialSharingAvailable;
    private bool _isSocialSigningIn;
    private bool _isGlobeApprovalPending;
    private bool _isGlobeApprovalCloseWarningOpen;
    private bool _startSocialLinkRequested;
    private long _socialProfileTransitionId;
    private long _socialSignInTransitionId;
    private CancellationTokenSource? _socialSignInCancellation;
    private GlobeProfile? _socialProfile;
    private ImageSource? _socialProfileImage;
    private SocialProfilePresence _socialFramePresence;
    private int _socialAvatarGeneration;
    private int _mediaSourcesRefreshGeneration;
    private bool _isWindowClosed;
    private Color _selectedPlayerThemeColor = DefaultPlayerThemeColorValue;

    internal event EventHandler? CloseRequestCanceled;

    public SettingsWindow(
        AppSettingsService settingsService,
        LastFmService lastFmService,
        GlobeConnectionService globeConnectionService,
        ListenBrainzConnectionService listenBrainzService,
        DiscordRichPresenceService discordRichPresenceService,
        MediaSessionService mediaSessionService,
        AssetCacheService assetCacheService)
    {
        _settingsService = settingsService;
        _lastFmService = lastFmService;
        _globeConnectionService = globeConnectionService;
        _listenBrainzService = listenBrainzService;
        _discordRichPresenceService = discordRichPresenceService;
        _mediaSessionService = mediaSessionService;
        _assetCacheService = assetCacheService;

        InitializeComponent();
#if DEBUG
        Debug.Assert(IsNewerRelease("v1.1.5", "1.1.4"));
        Debug.Assert(IsNewerRelease("v1.1.4", "1.1.4-dev"));
        Debug.Assert(!IsNewerRelease("v1.1.4", "1.1.4"));
#endif
        SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/settings.ico", 16);
        StatusIcon.Source = IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
        SourcesStatusIcon.Source = IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
        DiscordStatusIcon.Source = IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
        CacheStatusIcon.Source = IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
        InitializeCacheCategoryRows();
        _globeConnectionService.StateChanged += GlobeConnectionService_StateChanged;
        _listenBrainzService.StateChanged += ListenBrainzService_StateChanged;
        _discordRichPresenceService.StateChanged += DiscordRichPresenceService_StateChanged;
        _settingsService.SettingsChanged += SettingsService_SettingsChanged;
        LoadSettings();
        CategoriesListBox.SelectedItem = LastFmCategoryItem;

        LocalScrobbleCacheService.Instance.ScrobbleAdded += LocalScrobbleCache_ScrobbleAdded;
        Closed += (s, e) =>
        {
            _isWindowClosed = true;
            (Application.Current.MainWindow as MainWindow)?.PreviewPlaybackTint(null);
            _mediaSourcesRefreshGeneration++;
            _cacheStatsRefreshGeneration++;
            _scrobblingAvatarGeneration++;
            CancelSocialSignIn(restoreProfile: false);
            ApplyPlayerThemePreview(null);
            ApplyGlassTransparencyPreview(null);
            _globeConnectionService.StateChanged -= GlobeConnectionService_StateChanged;
            _listenBrainzService.StateChanged -= ListenBrainzService_StateChanged;
            _discordRichPresenceService.StateChanged -= DiscordRichPresenceService_StateChanged;
            StopScrobblingConnectingAnimation();
            _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
            LocalScrobbleCacheService.Instance.ScrobbleAdded -= LocalScrobbleCache_ScrobbleAdded;
        };
    }

    // The tray menu can flip scrobbling while this window is open; mirror the
    // stored value immediately instead of waiting for a reopen.
    private void SettingsService_SettingsChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => SettingsService_SettingsChanged(sender, e));
            return;
        }

        if (_isLoadingSettings || _isSaving)
        {
            return;
        }

        var storedScrobbling = _settingsService.Settings.LastFm.ScrobblingEnabled;
        if (ScrobbleCheckBox.IsChecked != storedScrobbling)
        {
            ScrobbleCheckBox.IsChecked = storedScrobbling;
            UpdateLastFmFieldStates();
        }

        var storedGlobePlays = _settingsService.Settings.Social.SendPlaysToGlobe;
        if (SendPlaysToGlobeCheckBox.IsChecked != storedGlobePlays)
        {
            SendPlaysToGlobeCheckBox.IsChecked = storedGlobePlays;
            UpdateSocialProfileFrame(animate: true);
        }

        RefreshDirtyState();
    }

    internal void ShowScrobblingSection()
    {
        CategoriesListBox.SelectedItem = ScrobblingCategoryItem;
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        _ = Dispatcher.BeginInvoke(() => _ = RefreshScrobblingProfileAsync());
    }

    internal void ShowSocialSection(bool startLinking = false)
    {
        CategoriesListBox.SelectedItem = SocialCategoryItem;
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        _ = Dispatcher.BeginInvoke(() => _ = RefreshSocialProfileAsync());
        if (startLinking)
        {
            _startSocialLinkRequested = true;
            _ = Dispatcher.BeginInvoke(TryStartRequestedSocialLink);
        }
    }

    private void LoadSettings()
    {
        _isLoadingSettings = true;
        var settings = _settingsService.Settings;
        EnableLastFmCheckBox.IsChecked = settings.LastFm.Enabled;
        ApiKeyBox.Text = settings.LastFm.ApiKey;
        ApiSecretBox.Text = settings.LastFm.ApiSecret;
        UsernameBox.Text = settings.LastFm.Username;
        PasswordBox.Password = settings.LastFm.Password;
        ScrobbleCheckBox.IsChecked = settings.LastFm.ScrobblingEnabled;
        LanguageComboBox.ItemsSource = Loc.Languages;
        LanguageComboBox.SelectedValue = Loc.Resolve(settings.Language);
        CloseToTrayCheckBox.IsChecked = settings.Behavior.CloseToTray;
        EnableNotificationsCheckBox.IsChecked = settings.Behavior.EnableNotifications;
        StartWithWindowsCheckBox.IsChecked = settings.Behavior.StartWithWindows;
        StartWithWindowsInTrayCheckBox.IsChecked = settings.Behavior.StartWithWindowsInTray;
        CheckForUpdatesOnStartupCheckBox.IsChecked = settings.Behavior.CheckForUpdatesOnStartup;
        PreferOnlineCoverArtCheckBox.IsChecked = settings.Behavior.PreferOnlineCoverArt;
        ShowLyricOffsetOverlayCheckBox.IsChecked = settings.Behavior.ShowLyricOffsetOverlay;
        PlayerLyricsProviderComboBox.SelectedIndex = settings.Behavior.PlayerLyricsProvider switch
        {
            PlayerLyricsProvider.LyricsPlus => 1,
            PlayerLyricsProvider.Lrclib => 2,
            _ => 0
        };
        SetDefaultLyricOffsetControl(TimeSpan.FromSeconds(settings.Behavior.DefaultLyricOffsetSeconds));
        BurnLyricsProviderComboBox.SelectedIndex = settings.Behavior.BurnLyricsProvider switch
        {
            BurnLyricsProvider.MusicBrainzLyricsPlus => 1,
            BurnLyricsProvider.MusicBrainzLrclib => 2,
            BurnLyricsProvider.LyricsPlus => 3,
            BurnLyricsProvider.Lrclib => 4,
            _ => 0
        };
        if (AppearanceSettings.TryParsePlayerThemeColor(
                settings.Appearance.PlayerThemeColor,
                out var themeRed,
                out var themeGreen,
                out var themeBlue))
        {
            _selectedPlayerThemeColor = Color.FromRgb(themeRed, themeGreen, themeBlue);
            PlayerThemeComboBox.SelectedIndex = 1;
        }
        else
        {
            _selectedPlayerThemeColor = DefaultPlayerThemeColorValue;
            PlayerThemeComboBox.SelectedIndex = 0;
        }
        UpdatePlayerThemeControls();
        var glassTransparency = AppearanceSettings.NormalizeGlassTransparency(
            settings.Appearance.GlassTransparency);
        GlassTransparencySlider.Value = glassTransparency;
        UpdateGlassTransparencyControls(glassTransparency);
        SideActionButtonsCheckBox.IsChecked = settings.Appearance.CompactSideActionButtons;
        TintPlaybackControlsCheckBox.IsChecked = settings.Appearance.TintPlaybackControls;
        var globeState = _globeConnectionService.State;
        _isSocialAccountLinked = globeState.IsLinked;
        _isSocialSharingAvailable = globeState.CanShare;
        _socialProfile = globeState.Profile;
        _socialProfileImage = TryLoadCachedSocialAvatar(_socialProfile);
        AutomaticallyShareBurnsCheckBox.IsChecked = settings.Social.AutomaticallyShareBurns;
        SendPlaysToGlobeCheckBox.IsChecked = settings.Social.SendPlaysToGlobe;
        UpdateSocialPanel(animate: false);
        ScrobblingServerBox.Text = _listenBrainzService.LastServerText;
        TryLoadCachedScrobblingAvatars();
        UpdateScrobblingPanel(animate: false);
        EnableDiscordRichPresenceCheckBox.IsChecked = settings.DiscordRichPresence.Enabled;
        DiscordApplicationIdBox.Text = settings.DiscordRichPresence.ApplicationId;
        DiscordStatusDisplayComboBox.SelectedIndex = settings.DiscordRichPresence.StatusDisplayMode switch
        {
            DiscordStatusDisplayMode.TrackTitle => 1,
            DiscordStatusDisplayMode.AppName => 2,
            _ => 0
        };
        DiscordTreatComposerAsArtistCheckBox.IsChecked = settings.DiscordRichPresence.TreatComposerAsArtist;
        ListenToAllAppsRadio.IsChecked = !settings.MediaSource.LockToSelectedApps;
        LockToSelectedAppsRadio.IsChecked = settings.MediaSource.LockToSelectedApps;
        _selectedSourceRules.Clear();
        _knownSourceRules.Clear();
        foreach (var rule in MediaSourceSettings.NormalizeAllowedApps(settings.MediaSource.AllowedApps))
        {
            _selectedSourceRules[rule.CanonicalKey] = rule;
            _knownSourceRules[rule.CanonicalKey] = rule;
        }
        UpdateSelectedSourcesCount();
        EnableCacheCheckBox.IsChecked = settings.Cache.Enabled;
        EnableLookup.IsChecked = settings.Downloads.LookupEnabled;
        AcceptDownloads.IsChecked = settings.Downloads.TermsAccepted;
        DownloaderBox.Text = settings.Downloads.YtDlpPath;
        DenoBox.Text = settings.Downloads.DenoPath;
        FFmpegBox.Text = settings.Downloads.FFmpegPath;
        DownloadFolderBox.Text = string.IsNullOrWhiteSpace(settings.Downloads.Folder)
            ? AudioDownloadService.DefaultFolder : settings.Downloads.Folder;
        LibraryMode.IsChecked = settings.Downloads.IsLibrary;
        DirectMode.IsChecked = !settings.Downloads.IsLibrary;
        DownloadFormat.SelectedIndex = settings.Downloads.SaveAsWav ? 1 : 0;
        TurboMode.IsChecked = settings.Downloads.TurboMode;
        SanitizeResults.IsChecked = settings.Downloads.SanitizeResults;
        FetchDownloadData.IsChecked = settings.Downloads.FetchMetadata;
        PopulateCacheLimitComboBox(settings.Cache.MaxSizeMegabytes);
        UpdateCacheStatusMessage();
        _ = RefreshScrobblingAvatarsAsync(animate: false);
        if (_socialProfile is not null)
        {
            _ = RefreshSocialAvatarAsync(_socialProfile, animate: false);
        }
        _isLoadingSettings = false;

        _hasUnsavedChanges = false;
        UpdateLastFmFieldStates();
        UpdateLastFmStatus();
        UpdateDiscordStatus();
        UpdateMediaSourcesStatus();
        UpdateDirtyStatus();
    }

    private void UpdateLastFmFieldStates()
    {
        var integrationEnabled = EnableLastFmCheckBox.IsChecked == true;
        var scrobbling = integrationEnabled && ScrobbleCheckBox.IsChecked == true;
        ApiSecretLabel.IsEnabled = scrobbling;
        ApiSecretBox.IsEnabled = scrobbling;
        PasswordLabel.IsEnabled = scrobbling;
        PasswordBox.IsEnabled = scrobbling;
    }

    private void CategoriesListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var selectedItem = CategoriesListBox.SelectedItem;
        
        LastFmPanel.Visibility = selectedItem == LastFmCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        ScrobblingPanel.Visibility = selectedItem == ScrobblingCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        DiscordPanel.Visibility = selectedItem == DiscordCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        SourcesPanel.Visibility = selectedItem == SourcesCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        BehaviorPanel.Visibility = selectedItem == BehaviorCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        AppearancePanel.Visibility = selectedItem == AppearanceCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        SocialPanel.Visibility = selectedItem == SocialCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        CachePanel.Visibility = selectedItem == CacheCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        DownloadsPanel.Visibility = selectedItem == DownloadsCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        HistoryPanel.Visibility = selectedItem == HistoryCategoryItem ? Visibility.Visible : Visibility.Collapsed;
        // Each section starts at its top, whatever the last one was scrolled to.
        SectionScrollViewer.ScrollToTop();

        if (selectedItem == LastFmCategoryItem)
        {
            SettingsTitleText.Text = "Last.fm";
            SettingsHeaderIcon.Source = IconImageSource.LoadSiteImage("Resources/Images/lastfm.png");
        }
        else if (selectedItem == ScrobblingCategoryItem)
        {
            SettingsTitleText.Text = Loc.Get("Scrobbling");
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/instrumental.ico", 16);
            if (IsLoaded)
            {
                _ = RefreshScrobblingProfileAsync();
            }
        }
        else if (selectedItem == DiscordCategoryItem)
        {
            SettingsTitleText.Text = "Discord";
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/user.ico", 16);
            UpdateDiscordStatus();
            if (IsLoaded)
            {
                _discordRichPresenceService.RequestRecheck();
            }
        }
        else if (selectedItem == SourcesCategoryItem)
        {
            SettingsTitleText.Text = Loc.Get("Sources");
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/ico.ico", 16);
            _ = RefreshMediaSourcesListAsync();
        }
        else if (selectedItem == BehaviorCategoryItem)
        {
            SettingsTitleText.Text = Loc.Get("Behavior");
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/settings.ico", 16);
        }
        else if (selectedItem == AppearanceCategoryItem)
        {
            SettingsTitleText.Text = Loc.Get("Appearance");
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/appearance.ico", 16);
        }
        else if (selectedItem == SocialCategoryItem)
        {
            SettingsTitleText.Text = Loc.Get("Social");
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/globe.ico", 16);
            if (IsLoaded)
            {
                _ = RefreshSocialProfileAsync();
            }
        }
        else if (selectedItem == CacheCategoryItem)
        {
            SettingsTitleText.Text = Loc.Get("Cache");
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/save.ico", 16);
            _ = RefreshCacheStatsAsync();
        }
        else if (selectedItem == DownloadsCategoryItem)
        {
            SettingsTitleText.Text = Loc.Get("Downloads");
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/save.ico", 16);
        }
        else if (selectedItem == HistoryCategoryItem)
        {
            SettingsTitleText.Text = Loc.Get("PlaybackHistory");
            SettingsHeaderIcon.Source = IconImageSource.LoadBestFitFrame("Resources/settings.ico", 16);
            LoadHistory();
        }
    }

    private void SettingsControl_Changed(object sender, RoutedEventArgs e)
    {
        UpdateLastFmFieldStates();
        RefreshDirtyState();
    }

    private void SetDefaultLyricOffsetControl(TimeSpan offset)
    {
        _defaultLyricOffset = LyricOffsetStore.NormalizeOffset(offset);
        _isUpdatingDefaultLyricOffset = true;
        try
        {
            DefaultLyricOffsetBox.Text = LyricOffsetStore.FormatOffsetText(_defaultLyricOffset);
        }
        finally
        {
            _isUpdatingDefaultLyricOffset = false;
        }

        DefaultLyricOffsetResetButton.IsEnabled = _defaultLyricOffset != TimeSpan.Zero;
    }

    private TimeSpan GetSelectedDefaultLyricOffset()
    {
        if (DefaultLyricOffsetBox is not null
            && LyricOffsetStore.TryParseOffsetText(DefaultLyricOffsetBox.Text, out var parsed))
        {
            return parsed;
        }

        return _defaultLyricOffset;
    }

    private void DefaultLyricOffsetDecreaseButton_Click(object sender, RoutedEventArgs e)
    {
        SetDefaultLyricOffsetControl(LyricOffsetStore.StepOffset(GetSelectedDefaultLyricOffset(), -1));
        RefreshDirtyState();
    }

    private void DefaultLyricOffsetIncreaseButton_Click(object sender, RoutedEventArgs e)
    {
        SetDefaultLyricOffsetControl(LyricOffsetStore.StepOffset(GetSelectedDefaultLyricOffset(), 1));
        RefreshDirtyState();
    }

    private void DefaultLyricOffsetResetButton_Click(object sender, RoutedEventArgs e)
    {
        SetDefaultLyricOffsetControl(TimeSpan.Zero);
        RefreshDirtyState();
    }

    private void DefaultLyricOffsetBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isLoadingSettings || _isUpdatingDefaultLyricOffset)
        {
            return;
        }

        if (LyricOffsetStore.TryParseOffsetText(DefaultLyricOffsetBox.Text, out var parsed))
        {
            _defaultLyricOffset = parsed;
            DefaultLyricOffsetResetButton.IsEnabled = _defaultLyricOffset != TimeSpan.Zero;
            RefreshDirtyState();
        }
    }

    private void DefaultLyricOffsetBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isLoadingSettings || _isUpdatingDefaultLyricOffset)
        {
            return;
        }

        SetDefaultLyricOffsetControl(GetSelectedDefaultLyricOffset());
        RefreshDirtyState();
    }

    private void SendPlaysToGlobeCheckBox_Click(object sender, RoutedEventArgs e)
    {
        UpdateSocialProfileFrame(animate: true);
        RefreshDirtyState();
    }

    private void PlayerThemeComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (_isLoadingSettings || _isUpdatingThemeControls)
        {
            return;
        }

        if (PlayerThemeComboBox.SelectedIndex == 1)
        {
            if (!TryChoosePlayerThemeColor(wasAutomatic: true))
            {
                _selectedPlayerThemeColor = DefaultPlayerThemeColorValue;
                SetPlayerThemeMode(0);
            }
        }
        else
        {
            _selectedPlayerThemeColor = DefaultPlayerThemeColorValue;
            ApplyPlayerThemePreview(null, automatic: true);
        }

        UpdatePlayerThemeControls();
        RefreshDirtyState();
    }

    private void ChoosePlayerThemeColorButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryChoosePlayerThemeColor(wasAutomatic: PlayerThemeComboBox.SelectedIndex == 0))
        {
            return;
        }

        SetPlayerThemeMode(1);
        UpdatePlayerThemeControls();
        RefreshDirtyState();
    }

    private bool TryChoosePlayerThemeColor(bool wasAutomatic)
    {
        var picker = new ThemeColorPickerWindow(_selectedPlayerThemeColor)
        {
            Owner = this
        };

        // Mirror every change on the swatch, hex text, and the live player;
        // canceling restores the last accepted (or saved) appearance.
        picker.SelectedColorChanged += (_, color) =>
        {
            PlayerThemeColorSwatch.Background = new SolidColorBrush(color);
            PlayerThemeColorText.Text = AppearanceSettings.FormatPlayerThemeColor(
                color.R,
                color.G,
                color.B);
            ApplyPlayerThemePreview(color);
        };

        if (picker.ShowDialog() != true)
        {
            UpdatePlayerThemeControls();
            ApplyPlayerThemePreview(wasAutomatic ? null : _selectedPlayerThemeColor, automatic: wasAutomatic);
            return false;
        }

        _selectedPlayerThemeColor = Color.FromRgb(
            picker.SelectedColor.R,
            picker.SelectedColor.G,
            picker.SelectedColor.B);
        ApplyPlayerThemePreview(_selectedPlayerThemeColor);
        return true;
    }

    private void SetPlayerThemeMode(int selectedIndex)
    {
        _isUpdatingThemeControls = true;
        try
        {
            PlayerThemeComboBox.SelectedIndex = selectedIndex;
        }
        finally
        {
            _isUpdatingThemeControls = false;
        }
    }

    private void UpdatePlayerThemeControls()
    {
        PlayerThemeColorSwatch.Background = new SolidColorBrush(_selectedPlayerThemeColor);
        PlayerThemeColorText.Text = AppearanceSettings.FormatPlayerThemeColor(
            _selectedPlayerThemeColor.R,
            _selectedPlayerThemeColor.G,
            _selectedPlayerThemeColor.B);
    }

    // The live player carries the preview: an accepted color stays applied until
    // it is saved for real or this window closes without saving.
    private void ApplyPlayerThemePreview(Color? color, bool automatic = false)
    {
        (Application.Current.MainWindow as MainWindow)?.PreviewPlayerThemeColor(color, automatic);
    }

    private void TintPlaybackControlsCheckBox_Click(object sender, RoutedEventArgs e)
    {
        (Application.Current.MainWindow as MainWindow)?.PreviewPlaybackTint(TintPlaybackControlsCheckBox.IsChecked == true);
        RefreshDirtyState();
    }

    private void GlassTransparencySlider_ValueChanged(
        object sender,
        RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsInitialized || _isLoadingSettings)
        {
            return;
        }

        var transparency = GetSelectedGlassTransparency();
        UpdateGlassTransparencyControls(transparency);
        ApplyGlassTransparencyPreview(transparency);
        RefreshDirtyState();
    }

    private void ResetGlassTransparencyLink_Click(object sender, RoutedEventArgs e)
    {
        GlassTransparencySlider.Value = AppearanceSettings.DefaultGlassTransparency;
    }

    private int GetSelectedGlassTransparency()
    {
        return AppearanceSettings.NormalizeGlassTransparency(
            (int)Math.Round(GlassTransparencySlider.Value));
    }

    private void UpdateGlassTransparencyControls(int transparency)
    {
        GlassTransparencyValueText.Text = $"{transparency}%";
        ResetGlassTransparencyLink.IsEnabled =
            transparency != AppearanceSettings.DefaultGlassTransparency;
    }

    private void ApplyGlassTransparencyPreview(int? transparency)
    {
        (Application.Current.MainWindow as MainWindow)?.PreviewGlassTransparency(transparency);
    }

    private void RefreshDirtyState()
    {
        if (_isLoadingSettings)
        {
            return;
        }

        var current = CreateSettingsFromFields();
        _hasUnsavedChanges = current != _settingsService.Settings;
        UpdateLastFmStatus();
        UpdateDiscordStatus();
        UpdateMediaSourcesStatus();
        UpdateDirtyStatus();
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        await SaveSettingsAsync();
    }

    private async Task<bool> SaveSettingsAsync(bool showSuccess = true)
    {
        var settings = CreateSettingsFromFields();
        var lastFmChanged = settings.LastFm != _settingsService.Settings.LastFm;
        if (!CanSave(settings))
        {
            UpdateLastFmStatus();
            UpdateDiscordStatus();
            UpdateMediaSourcesStatus();
            UpdateDirtyStatus();
            if (!settings.DiscordRichPresence.IsValid)
            {
                CategoriesListBox.SelectedItem = DiscordCategoryItem;
            }
            else if (!settings.MediaSource.IsValid)
            {
                CategoriesListBox.SelectedItem = SourcesCategoryItem;
            }
            return false;
        }

        _isSaving = true;
        UpdateDirtyStatus();
        try
        {
            if (lastFmChanged && settings.LastFm.IsConfigured)
            {
                SetLastFmStatus(
                    settings.LastFm.ScrobblingEnabled
                        ? Loc.Get("CheckingLastFmAccountAndScrobblingAccess")
                        : Loc.Get("CheckingLastFmAPIKeyAndUsername"),
                    isWarning: false);
                var validation = await _lastFmService.ValidateCredentialsAsync(settings.LastFm);
                if (!validation.IsSuccess)
                {
                    SetLastFmStatus(validation.Message, isWarning: true);
                    AppDialogWindow.ShowWarning(
                        this,
                        Loc.Get("LastFmCheckFailed"),
                        validation.Message);
                    return false;
                }
            }

            _settingsService.Save(settings);
            // The saved settings now carry the chosen appearance; drop the
            // temporary preview so they are the single source of truth.
            (Application.Current.MainWindow as MainWindow)?.PreviewPlaybackTint(null);
            ApplyPlayerThemePreview(null);
            ApplyGlassTransparencyPreview(null);
            _knownSourceRules.Clear();
            foreach (var rule in _settingsService.Settings.MediaSource.AllowedApps)
            {
                _knownSourceRules[rule.CanonicalKey] = rule;
            }
            _hasUnsavedChanges = false;
            UpdateLastFmStatus();
            UpdateDiscordStatus();
            UpdateMediaSourcesStatus();
            if (CategoriesListBox.SelectedItem == SourcesCategoryItem)
            {
                _ = RefreshMediaSourcesListAsync();
            }
            if (CategoriesListBox.SelectedItem == CacheCategoryItem)
            {
                _ = PruneAndRefreshCacheStatsAsync();
            }
            UpdateDirtyStatus();
            if (showSuccess)
            {
                AppDialogWindow.ShowConfirmation(
                    this,
                    Loc.Get("SettingsSaved"),
                    Loc.Get("YourSettingsWereSavedSuccessfully"));
            }
            return true;
        }
        catch (Exception ex)
        {
            AppDialogWindow.ShowError(
                this,
                Loc.Get("CouldNotSaveSettings"),
                ex.Message);
            return false;
        }
        finally
        {
            _isSaving = false;
            UpdateDirtyStatus();
        }
    }

    private AppSettings CreateSettingsFromFields()
    {
        return new AppSettings
        {
            Language = LanguageComboBox.SelectedValue as string ?? "en",
            Downloads = new DownloadSettings
            {
                LookupEnabled = EnableLookup.IsChecked == true,
                TermsAccepted = AcceptDownloads.IsChecked == true,
                YtDlpPath = DownloaderBox.Text,
                DenoPath = DenoBox.Text.Trim(),
                FFmpegPath = FFmpegBox.Text,
                Folder = DownloadFolderBox.Text == AudioDownloadService.DefaultFolder ? "" : DownloadFolderBox.Text,
                UseLibrary = LibraryMode.IsChecked == true,
                SaveAsWav = DownloadFormat.SelectedIndex == 1,
                TurboMode = TurboMode.IsChecked == true,
                SanitizeResults = SanitizeResults.IsChecked == true,
                FetchMetadata = FetchDownloadData.IsChecked == true
            },
            LastFm = new LastFmCredentials
            {
                Enabled = EnableLastFmCheckBox.IsChecked == true,
                ApiKey = ApiKeyBox.Text.Trim(),
                ApiSecret = ApiSecretBox.Text.Trim(),
                Username = UsernameBox.Text.Trim(),
                Password = PasswordBox.Password,
                ScrobblingEnabled = ScrobbleCheckBox.IsChecked == true
            },
            Behavior = new BehaviorSettings
            {
                CloseToTray = CloseToTrayCheckBox.IsChecked == true,
                EnableNotifications = EnableNotificationsCheckBox.IsChecked == true,
                AlwaysOnTop = _settingsService.Settings.Behavior.AlwaysOnTop,
                StartWithWindows = StartWithWindowsCheckBox.IsChecked == true,
                StartWithWindowsInTray = StartWithWindowsInTrayCheckBox.IsChecked == true,
                CheckForUpdatesOnStartup = CheckForUpdatesOnStartupCheckBox.IsChecked == true,
                PreferOnlineCoverArt = PreferOnlineCoverArtCheckBox.IsChecked == true,
                ShowLyricOffsetOverlay = ShowLyricOffsetOverlayCheckBox.IsChecked == true,
                DefaultLyricOffsetSeconds = GetSelectedDefaultLyricOffset().TotalSeconds,
                PlayerLyricsProvider = PlayerLyricsProviderComboBox.SelectedIndex switch
                {
                    1 => PlayerLyricsProvider.LyricsPlus,
                    2 => PlayerLyricsProvider.Lrclib,
                    _ => PlayerLyricsProvider.Auto
                },
                BurnLyricsProvider = BurnLyricsProviderComboBox.SelectedIndex switch
                {
                    1 => BurnLyricsProvider.MusicBrainzLyricsPlus,
                    2 => BurnLyricsProvider.MusicBrainzLrclib,
                    3 => BurnLyricsProvider.LyricsPlus,
                    4 => BurnLyricsProvider.Lrclib,
                    _ => BurnLyricsProvider.MusicBrainzAssisted
                },
                AutomaticallyFetchBurnData = _settingsService.Settings.Behavior.AutomaticallyFetchBurnData,
                AllowIndividualBurnArtwork = _settingsService.Settings.Behavior.AllowIndividualBurnArtwork,
                OverwriteBurnData = _settingsService.Settings.Behavior.OverwriteBurnData,
                HasSeenBurnWelcomeGuide = _settingsService.Settings.Behavior.HasSeenBurnWelcomeGuide
            },
            Appearance = new AppearanceSettings
            {
                PlayerThemeColor = PlayerThemeComboBox.SelectedIndex == 1
                    ? AppearanceSettings.FormatPlayerThemeColor(
                        _selectedPlayerThemeColor.R,
                        _selectedPlayerThemeColor.G,
                        _selectedPlayerThemeColor.B)
                    : string.Empty,
                GlassTransparency = GetSelectedGlassTransparency(),
                TintPlaybackControls = TintPlaybackControlsCheckBox.IsChecked == true,
                CompactSideActionButtons = SideActionButtonsCheckBox.IsChecked == true
            },
            Social = new SocialSettings
            {
                IsAccountLinked = _isSocialAccountLinked,
                AutomaticallyShareBurns = _isSocialAccountLinked
                    && AutomaticallyShareBurnsCheckBox.IsChecked == true,
                // A choice that outlasts the link: it applies again on relinking.
                SendPlaysToGlobe = SendPlaysToGlobeCheckBox.IsChecked == true
            },
            ListenBrainz = new ListenBrainzSettings
            {
                SendPlays = _listenBrainzService.IsConnected
                    ? _listenBrainzService.HasSendingConnection
                    : _settingsService.Settings.ListenBrainz.SendPlays
            },
            DiscordRichPresence = new DiscordRichPresenceSettings
            {
                Enabled = EnableDiscordRichPresenceCheckBox.IsChecked == true,
                ApplicationId = DiscordRichPresenceSettings.NormalizeApplicationId(DiscordApplicationIdBox.Text),
                StatusDisplayMode = DiscordStatusDisplayComboBox.SelectedIndex switch
                {
                    1 => DiscordStatusDisplayMode.TrackTitle,
                    2 => DiscordStatusDisplayMode.AppName,
                    _ => DiscordStatusDisplayMode.Artist
                },
                TreatComposerAsArtist = DiscordTreatComposerAsArtistCheckBox.IsChecked == true
            },
            MediaSource = new MediaSourceSettings
            {
                LockToSelectedApps = LockToSelectedAppsRadio.IsChecked == true,
                AllowedApps = _selectedSourceRules.Values
                    .Select(MediaAppRule.Normalize)
                    .ToList()
            },
            Cache = new AssetCacheSettings
            {
                Enabled = EnableCacheCheckBox.IsChecked == true,
                MaxSizeMegabytes = GetSelectedCacheLimitMegabytes()
            }
        };
    }

    // ───── Sources: global or locked to selected apps ─────

    private void MediaSourceMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingSettings)
        {
            return;
        }

        UpdateMediaSourcesStatus();
        RefreshDirtyState();
    }

    private void RefreshSourcesButton_Click(object sender, RoutedEventArgs e)
    {
        _ = RefreshMediaSourcesListAsync();
    }

    private void AddSourceAppButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Get("AddAppTitle"),
            Filter = Loc.Get("Applications") + " (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var selfExecutableName = Path.GetFileName(Environment.ProcessPath ?? string.Empty);
        var addedAny = false;
        var skippedSelf = false;
        foreach (var filePath in dialog.FileNames)
        {
            var rule = _mediaAppDiscoveryService.CreateRuleFromBrowsedExecutable(filePath);
            if (rule is null)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(selfExecutableName)
                && string.Equals(rule.Value, selfExecutableName, StringComparison.OrdinalIgnoreCase))
            {
                skippedSelf = true;
                continue;
            }

            _selectedSourceRules[rule.CanonicalKey] = rule;
            _knownSourceRules[rule.CanonicalKey] = rule;
            addedAny = true;
        }

        if (skippedSelf && !addedAny)
        {
            AppDialogWindow.ShowWarning(
                this,
                Loc.Get("ChooseAMediaApp"),
                Loc.Get("MystralDoesNotPlayMediaItselfChoose"));
            return;
        }

        if (addedAny)
        {
            _ = RefreshMediaSourcesListAsync();
            RefreshDirtyState();
        }
    }

    private void SourceAppCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_isLoadingSettings || sender is not CheckBox { DataContext: MediaSourceRowItem item })
        {
            return;
        }

        var key = item.Rule.CanonicalKey;
        if (item.IsSelected)
        {
            _selectedSourceRules[key] = item.Rule;
            _knownSourceRules[key] = item.Rule;
        }
        else
        {
            _selectedSourceRules.Remove(key);
        }

        UpdateSelectedSourcesCount();
        UpdateMediaSourcesStatus();
        RefreshDirtyState();
    }

    private void RemoveSourceAppItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: MediaSourceRowItem item })
        {
            return;
        }

        var key = item.Rule.CanonicalKey;
        _selectedSourceRules.Remove(key);
        _knownSourceRules.Remove(key);
        _ = RefreshMediaSourcesListAsync();
        RefreshDirtyState();
    }

    private async Task RefreshMediaSourcesListAsync()
    {
        var generation = ++_mediaSourcesRefreshGeneration;
        var selectedSnapshot = _selectedSourceRules.Values.ToArray();
        var knownSnapshot = _knownSourceRules.Values.ToArray();

        IReadOnlyList<DiscoveredMediaApp> discovered;
        ImageSource[] icons;
        try
        {
            (discovered, icons) = await Task.Run(() =>
            {
                var apps = _mediaAppDiscoveryService.DiscoverApps(
                    _mediaSessionService,
                    selectedSnapshot,
                    knownSnapshot);
                var resolvedIcons = new ImageSource[apps.Count];
                for (var i = 0; i < apps.Count; i++)
                {
                    resolvedIcons[i] = _mediaAppDiscoveryService.ResolveIcon(apps[i]);
                }

                return (apps, resolvedIcons);
            });
        }
        catch
        {
            return;
        }

        if (_isWindowClosed || generation != _mediaSourcesRefreshGeneration)
        {
            return;
        }

        var rows = new List<MediaSourceRowItem>(discovered.Count);
        for (var i = 0; i < discovered.Count; i++)
        {
            var app = discovered[i];
            var isSelected = _selectedSourceRules.ContainsKey(app.Rule.CanonicalKey);
            if (isSelected)
            {
                _selectedSourceRules[app.Rule.CanonicalKey] = app.Rule;
                _knownSourceRules[app.Rule.CanonicalKey] = app.Rule;
            }

            var tooltip = string.IsNullOrWhiteSpace(app.Subtitle)
                ? app.DisplayName
                : $"{app.DisplayName} ({app.Subtitle})";
            rows.Add(new MediaSourceRowItem
            {
                Rule = app.Rule,
                DisplayName = app.DisplayName,
                StatusText = app.StatusText,
                StatusBrush = GetSourceStatusBrush(app.Presence),
                ToolTipText = tooltip,
                Icon = icons[i],
                IsSelected = isSelected,
                CanRemove = app.Presence == DiscoveredMediaAppPresence.NotRunning
            });
        }

        SourcesListBox.ItemsSource = rows;
        SourcesEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelectedSourcesCount();
        UpdateMediaSourcesStatus();
    }

    private void UpdateSelectedSourcesCount()
    {
        var count = _selectedSourceRules.Count;
        SelectedSourcesCountText.Text = count switch
        {
            0 => string.Empty,
            1 => Loc.Get("Count1Selected"),
            _ => Loc.Get("Selected", count)
        };
    }

    private void UpdateMediaSourcesStatus()
    {
        if (LockToSelectedAppsRadio.IsChecked != true)
        {
            SetMediaSourcesStatus(Loc.Get("MystralListensToAnyActiveMediaApp"), isWarning: false);
            return;
        }

        var count = _selectedSourceRules.Count;
        if (count == 0)
        {
            SetMediaSourcesStatus(Loc.Get("SelectAtLeastOneAppBeforeSaving"), isWarning: true);
            return;
        }

        if (count == 1)
        {
            var only = _selectedSourceRules.Values.First();
            SetMediaSourcesStatus(Loc.Get("MystralWillOnlyListenTo", only.DisplayName), isWarning: false);
            return;
        }

        SetMediaSourcesStatus(Loc.Get("MystralWillOnlyListenToSelectedApps", count), isWarning: false);
    }

    private void SetMediaSourcesStatus(string message, bool isWarning)
    {
        SourcesStatusText.Text = message;
        SourcesStatusText.Foreground = isWarning
            ? System.Windows.Media.Brushes.DarkRed
            : System.Windows.Media.Brushes.DimGray;
        SourcesStatusIcon.Source = isWarning
            ? IconImageSource.LoadSiteImage("Resources/Images/WarningIcon.png")
            : IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
    }

    private static readonly SolidColorBrush SourcePlayingBrush = CreateFrozenBrush(0x1A, 0x6E, 0x2E);
    private static readonly SolidColorBrush SourceActiveBrush = CreateFrozenBrush(0x55, 0x55, 0x55);
    private static readonly SolidColorBrush SourceMutedBrush = CreateFrozenBrush(0x88, 0x88, 0x88);

    private static SolidColorBrush CreateFrozenBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    private static Brush GetSourceStatusBrush(DiscoveredMediaAppPresence presence)
    {
        return presence switch
        {
            DiscoveredMediaAppPresence.PlayingMedia => SourcePlayingBrush,
            DiscoveredMediaAppPresence.PausedMedia or DiscoveredMediaAppPresence.ActiveMedia or DiscoveredMediaAppPresence.PlayingAudio
                => SourceActiveBrush,
            _ => SourceMutedBrush
        };
    }

    private sealed class MediaSourceRowItem
    {
        public required MediaAppRule Rule { get; init; }
        public required string DisplayName { get; init; }
        public required string StatusText { get; init; }
        public required Brush StatusBrush { get; init; }
        public required string ToolTipText { get; init; }
        public required ImageSource Icon { get; init; }
        public bool IsSelected { get; set; }
        public bool CanRemove { get; init; }
    }

    // ───── Scrobbling: ListenBrainz-compatible servers ─────

    private const int ScrobblingPictureSourceLimit = 8192;
    private const long ScrobblingPicturePixelLimit = 32L * 1024 * 1024;
    private const int ScrobblingPictureDecodeSize = 256;
    private bool _isScrobblingConnecting;
    private bool _isAddingScrobblingServer;
    private readonly Dictionary<string, ScrobblingAvatarCacheEntry> _scrobblingPictures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScrobblingServerRowVisual> _scrobblingRows = new(StringComparer.Ordinal);
    private int _scrobblingAvatarGeneration;

    private sealed record ScrobblingAvatarCacheEntry(ImageSource Image, Uri AvatarUri, string Hash);

    private sealed class ScrobblingServerRowVisual
    {
        public required Border Root { get; init; }
        public required Controls.SocialProfileFrame ProfileFrame { get; init; }
        public required TextBlock HostText { get; init; }
        public required TextBlock UserText { get; init; }
        public required TextBlock CountText { get; init; }
        public required CheckBox SendPlaysCheckBox { get; init; }
        public bool IsUpdatingCheckBox { get; set; }
    }

    private void ListenBrainzService_StateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => ListenBrainzService_StateChanged(sender, e));
            return;
        }

        if (_isWindowClosed)
        {
            return;
        }

        TryLoadCachedScrobblingAvatars();
        UpdateScrobblingPanel(animate: true);
        _ = RefreshScrobblingAvatarsAsync(animate: true);
    }

    private async Task RefreshScrobblingProfileAsync()
    {
        if (!_listenBrainzService.HasStoredToken)
        {
            return;
        }

        try
        {
            await _listenBrainzService.ValidateAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Validation publishes per-server connected/offline/disconnected states and
            // MainWindow owns the once-per-outage warning dialog.
        }
    }

    private void UpdateScrobblingPanel(bool animate)
    {
        var connections = _listenBrainzService.Connections;
        var hasConnections = connections.Count > 0;
        var connecting = _isScrobblingConnecting || (!hasConnections && _listenBrainzService.State.Status == ListenBrainzConnectionStatus.Connecting);

        if (!hasConnections)
        {
            _isAddingScrobblingServer = false;
        }

        ScrobblingEmptyState.Visibility = !hasConnections && !connecting ? Visibility.Visible : Visibility.Collapsed;
        ScrobblingConnectionsList.Visibility = hasConnections ? Visibility.Visible : Visibility.Collapsed;
        ScrobblingConnectingPanel.Visibility = connecting ? Visibility.Visible : Visibility.Collapsed;

        if (connecting)
        {
            StartScrobblingConnectingAnimation();
        }
        else
        {
            StopScrobblingConnectingAnimation();
        }

        var showForm = !connecting && (!hasConnections || _isAddingScrobblingServer);
        ScrobblingConnectForm.Visibility = showForm ? Visibility.Visible : Visibility.Collapsed;
        CancelAddScrobblingServerButton.Visibility = hasConnections && showForm ? Visibility.Visible : Visibility.Collapsed;
        AddScrobblingServerButton.Visibility = hasConnections
            && !connecting
            && !_isAddingScrobblingServer
            && connections.Count < ListenBrainzConnectionService.MaximumConnections
                ? Visibility.Visible
                : Visibility.Collapsed;
        ConnectScrobblingButton.IsEnabled = !connecting;
        ScrobblingServerBox.IsEnabled = !connecting;
        ScrobblingTokenBox.IsEnabled = !connecting;

        var placeholder = IconImageSource.LoadSiteImage("Resources/Images/placeholder_pfp.png");
        if (!hasConnections)
        {
            ScrobblingConnectionsList.Children.Clear();
            _scrobblingRows.Clear();
            ScrobblingEmptyProfileFrame.SetProfile(SocialProfilePresence.Offline, placeholder, animate: false);
            var stateMessage = _listenBrainzService.State.Message;
            ScrobblingMessageText.Text = string.IsNullOrWhiteSpace(stateMessage)
                ? Loc.Get("NoServerConnected")
                : stateMessage;
            return;
        }

        var activeIds = new HashSet<string>(connections.Select(static c => c.ConnectionId), StringComparer.Ordinal);
        foreach (var staleId in _scrobblingRows.Keys.Where(id => !activeIds.Contains(id)).ToList())
        {
            if (_scrobblingRows.Remove(staleId, out var staleRow))
            {
                ScrobblingConnectionsList.Children.Remove(staleRow.Root);
            }
        }

        for (var i = 0; i < connections.Count; i++)
        {
            var connection = connections[i];
            if (!_scrobblingRows.TryGetValue(connection.ConnectionId, out var row))
            {
                row = CreateScrobblingServerRow(connection.ConnectionId);
                _scrobblingRows[connection.ConnectionId] = row;
                ScrobblingConnectionsList.Children.Add(row.Root);
            }

            if (ScrobblingConnectionsList.Children.IndexOf(row.Root) != i)
            {
                ScrobblingConnectionsList.Children.Remove(row.Root);
                ScrobblingConnectionsList.Children.Insert(i, row.Root);
            }

            ApplyScrobblingRowSeparator(row.Root, ShouldShowScrobblingRowSeparator(i, connections.Count));

            row.HostText.Text = connection.Host;
            row.UserText.Text = connection.UserName;
            if (connection.IsOffline)
            {
                row.CountText.Text = connection.WaitingCount > 0
                    ? Loc.Get("OfflinePending", connection.WaitingCount)
                    : Loc.Get("OfflineCheckingAutomatically");
                row.CountText.ToolTip = string.IsNullOrWhiteSpace(connection.Message) ? null : connection.Message;
            }
            else
            {
                row.CountText.Text = Loc.Get("PlaysSent", connection.PlaysSent)
                    + (connection.WaitingCount > 0 ? Loc.Get("Waiting", connection.WaitingCount) : string.Empty);
                row.CountText.ToolTip = null;
            }

            row.IsUpdatingCheckBox = true;
            try
            {
                if (row.SendPlaysCheckBox.IsChecked != connection.SendPlays)
                {
                    row.SendPlaysCheckBox.IsChecked = connection.SendPlays;
                }
            }
            finally
            {
                row.IsUpdatingCheckBox = false;
            }

            var picture = connection.AvatarUri is not null
                && _scrobblingPictures.TryGetValue(connection.ConnectionId, out var cached)
                && cached.AvatarUri == connection.AvatarUri
                    ? cached.Image
                    : placeholder;
            row.ProfileFrame.SetProfile(GetScrobblingFramePresence(connection), picture, animate);
        }
    }

    private ScrobblingServerRowVisual CreateScrobblingServerRow(string connectionId)
    {
        var profileFrame = new Controls.SocialProfileFrame();
        var avatarViewbox = new Viewbox
        {
            Width = 84,
            Height = 84,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Stretch = Stretch.Uniform,
            Child = profileFrame
        };

        var hostText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var userText = new TextBlock
        {
            Margin = new Thickness(0, 0, 0, 1),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11)),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var countText = new TextBlock
        {
            Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var sendPlaysCheckBox = new CheckBox
        {
            Content = Loc.Get("SendWhatIPlay"),
            VerticalAlignment = VerticalAlignment.Center
        };

        var disconnectLink = new Hyperlink(new Run(Loc.Get("Disconnect")));
        disconnectLink.Click += (_, _) => DisconnectScrobblingServer(connectionId);
        var disconnectBlock = new TextBlock(disconnectLink)
        {
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };

        var actionRow = new StackPanel
        {
            Margin = new Thickness(0, 6, 0, 0),
            Orientation = Orientation.Horizontal
        };
        actionRow.Children.Add(sendPlaysCheckBox);
        actionRow.Children.Add(disconnectBlock);

        var detailsPanel = new StackPanel
        {
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        detailsPanel.Children.Add(hostText);
        detailsPanel.Children.Add(userText);
        detailsPanel.Children.Add(countText);
        detailsPanel.Children.Add(actionRow);

        var rowGrid = new Grid();
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(avatarViewbox, 0);
        Grid.SetColumn(detailsPanel, 1);
        rowGrid.Children.Add(avatarViewbox);
        rowGrid.Children.Add(detailsPanel);

        var root = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
            Child = rowGrid
        };
        ApplyScrobblingRowSeparator(root, hasSeparator: false);

        var visual = new ScrobblingServerRowVisual
        {
            Root = root,
            ProfileFrame = profileFrame,
            HostText = hostText,
            UserText = userText,
            CountText = countText,
            SendPlaysCheckBox = sendPlaysCheckBox
        };

        sendPlaysCheckBox.Click += (_, _) =>
        {
            if (visual.IsUpdatingCheckBox)
            {
                return;
            }

            _listenBrainzService.SetSendPlays(connectionId, sendPlaysCheckBox.IsChecked == true);
        };

        return visual;
    }

    internal static bool ShouldShowScrobblingRowSeparator(int index, int totalCount) =>
        index >= 0 && index < totalCount - 1;

    private static void ApplyScrobblingRowSeparator(Border rowRoot, bool hasSeparator)
    {
        if (hasSeparator)
        {
            rowRoot.BorderThickness = new Thickness(0, 0, 0, 1);
            rowRoot.Padding = new Thickness(0, 0, 0, 10);
            rowRoot.Margin = new Thickness(0, 0, 0, 10);
        }
        else
        {
            rowRoot.BorderThickness = new Thickness(0);
            rowRoot.Padding = new Thickness(0);
            rowRoot.Margin = new Thickness(0, 0, 0, 8);
        }
    }

    private static SocialProfilePresence GetScrobblingFramePresence(ListenBrainzConnectionState state)
    {
        if (!state.IsConnected || state.IsOffline)
        {
            return SocialProfilePresence.Offline;
        }

        return state.SendPlays
            ? SocialProfilePresence.Online
            : SocialProfilePresence.DoNotDisturb;
    }

    private void AddScrobblingServer_Click(object sender, RoutedEventArgs e)
    {
        _isAddingScrobblingServer = true;
        ScrobblingTokenBox.Clear();
        var hasListenBrainzOrg = _listenBrainzService.Connections.Any(static c =>
            c.Server is not null && string.Equals(c.Server.Host, "api.listenbrainz.org", StringComparison.OrdinalIgnoreCase));
        ScrobblingServerBox.Text = hasListenBrainzOrg ? string.Empty : "https://api.listenbrainz.org/";
        UpdateScrobblingPanel(animate: false);
        ScrobblingServerBox.Focus();
    }

    private void CancelAddScrobblingServer_Click(object sender, RoutedEventArgs e)
    {
        _isAddingScrobblingServer = false;
        ScrobblingTokenBox.Clear();
        UpdateScrobblingPanel(animate: false);
    }

    private async void ConnectScrobbling_Click(object sender, RoutedEventArgs e)
    {
        if (_isScrobblingConnecting)
        {
            return;
        }

        if (!ListenBrainzClient.TryNormalizeServer(ScrobblingServerBox.Text, out _, out var serverError))
        {
            AppDialogWindow.ShowWarning(this, Loc.Get("ConnectionFailed"), serverError);
            return;
        }

        if (string.IsNullOrWhiteSpace(ScrobblingTokenBox.Password))
        {
            AppDialogWindow.ShowWarning(this, Loc.Get("ConnectionFailed"), Loc.Get("PasteTheTokenTheServerGaveYou"));
            return;
        }

        _isScrobblingConnecting = true;
        UpdateScrobblingPanel(animate: false);
        try
        {
            await _listenBrainzService.ConnectAsync(ScrobblingServerBox.Text, ScrobblingTokenBox.Password);
            ScrobblingTokenBox.Clear();
            ScrobblingServerBox.Text = _listenBrainzService.LastServerText;
            _isAddingScrobblingServer = false;
        }
        catch (Exception ex) when (ex is ListenBrainzUnavailableException or ListenBrainzUnauthorizedException or ListenBrainzRefusedException)
        {
            AppDialogWindow.ShowWarning(this, Loc.Get("ConnectionFailed"), ex.Message);
        }
        catch (Exception ex)
        {
            AppDialogWindow.ShowWarning(this, Loc.Get("ConnectionFailed"), Loc.Get("TokenStorageFailure") + ex.Message);
        }
        finally
        {
            _isScrobblingConnecting = false;
            UpdateScrobblingPanel(animate: true);
        }
    }

    private void DisconnectScrobblingServer(string connectionId)
    {
        var state = _listenBrainzService.GetConnection(connectionId);
        if (state is null)
        {
            return;
        }

        var waiting = state.WaitingCount;
        var question = Loc.Get("StopSendingYourPlaysTo", state.Host, state.UserName)
            + (waiting > 0 ? " " + Loc.Get("DropPlays", waiting) : string.Empty);
        if (AppDialogWindow.ShowQuestion(this, Loc.Get("DisconnectTitle"), question) != MessageBoxResult.Yes)
        {
            return;
        }

        _listenBrainzService.Disconnect(connectionId);
        _scrobblingPictures.Remove(connectionId);
        UpdateScrobblingPanel(animate: true);
    }

    private void TryLoadCachedScrobblingAvatars()
    {
        var connections = _listenBrainzService.Connections;
        var activeIds = new HashSet<string>(connections.Select(static c => c.ConnectionId), StringComparer.Ordinal);
        foreach (var staleId in _scrobblingPictures.Keys.Where(id => !activeIds.Contains(id)).ToList())
        {
            _scrobblingPictures.Remove(staleId);
        }

        foreach (var connection in connections)
        {
            if (connection.AvatarUri is null)
            {
                _scrobblingPictures.Remove(connection.ConnectionId);
                continue;
            }

            if (_scrobblingPictures.TryGetValue(connection.ConnectionId, out var existing)
                && existing.AvatarUri == connection.AvatarUri)
            {
                continue;
            }

            var cachedBytes = _listenBrainzService.GetCachedAvatar(connection.ConnectionId, connection.AvatarUri);
            if (cachedBytes is null)
            {
                _scrobblingPictures.Remove(connection.ConnectionId);
                continue;
            }

            try
            {
                var decoded = DecodeScrobblingPicture(cachedBytes);
                _scrobblingPictures[connection.ConnectionId] = new ScrobblingAvatarCacheEntry(
                    decoded,
                    connection.AvatarUri,
                    ComputeAvatarHash(EncodeSocialAvatar(decoded)));
            }
            catch
            {
                _scrobblingPictures.Remove(connection.ConnectionId);
            }
        }
    }

    /// <summary>Refreshes every connected server's account picture, updating frames if any changed.</summary>
    private async Task RefreshScrobblingAvatarsAsync(bool animate)
    {
        var generation = ++_scrobblingAvatarGeneration;
        var connections = _listenBrainzService.Connections;
        foreach (var connection in connections)
        {
            if (!connection.CanSend || connection.AvatarUri is null)
            {
                if (connection.AvatarUri is null && _scrobblingPictures.Remove(connection.ConnectionId))
                {
                    UpdateScrobblingPanel(animate);
                }

                continue;
            }

            var avatar = connection.AvatarUri;
            var connectionId = connection.ConnectionId;
            var bytes = await _listenBrainzService.DownloadAvatarAsync(connectionId);
            if (generation != _scrobblingAvatarGeneration
                || _isWindowClosed
                || bytes is null)
            {
                continue;
            }

            var latest = _listenBrainzService.GetConnection(connectionId);
            if (latest is null || latest.AvatarUri != avatar)
            {
                continue;
            }

            try
            {
                var decoded = DecodeScrobblingPicture(bytes);
                var encoded = EncodeSocialAvatar(decoded);
                var nextHash = ComputeAvatarHash(encoded);
                if (generation != _scrobblingAvatarGeneration
                    || _isWindowClosed
                    || _listenBrainzService.GetConnection(connectionId)?.AvatarUri != avatar)
                {
                    continue;
                }

                if (_scrobblingPictures.TryGetValue(connectionId, out var existing)
                    && existing.AvatarUri == avatar
                    && string.Equals(existing.Hash, nextHash, StringComparison.Ordinal))
                {
                    continue;
                }

                _scrobblingPictures[connectionId] = new ScrobblingAvatarCacheEntry(decoded, avatar, nextHash);
                _listenBrainzService.CacheAvatar(connectionId, avatar, encoded);
                UpdateScrobblingPanel(animate);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException or System.Runtime.InteropServices.COMException or FileFormatException)
            {
                // A picture that can't be shown keeps the cached image or placeholder.
            }
        }
    }

    private static string ComputeAvatarHash(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>Decodes a server's picture small, refusing images too large to decode safely.</summary>
    private static System.Windows.Media.Imaging.BitmapSource DecodeScrobblingPicture(byte[] bytes)
    {
        using var metadataStream = new MemoryStream(bytes, writable: false);
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
            metadataStream,
            System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
            System.Windows.Media.Imaging.BitmapCacheOption.None);
        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException(Loc.Get("ThePictureIsEmpty"));
        }

        var width = decoder.Frames[0].PixelWidth;
        var height = decoder.Frames[0].PixelHeight;
        if (width <= 0 || height <= 0
            || Math.Max(width, height) > ScrobblingPictureSourceLimit
            || (long)width * height > ScrobblingPicturePixelLimit)
        {
            throw new InvalidDataException(Loc.Get("ThePictureIsTooLarge"));
        }

        using var stream = new MemoryStream(bytes, writable: false);
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        if (width >= height)
        {
            image.DecodePixelWidth = ScrobblingPictureDecodeSize;
        }
        else
        {
            image.DecodePixelHeight = ScrobblingPictureDecodeSize;
        }

        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void StartScrobblingConnectingAnimation()
    {
        const int frameCount = 32;
        const int frameWidth = 48;
        const int frameDurationMilliseconds = 58;

        if (ScrobblingConnectingSpriteTranslate.HasAnimatedProperties)
        {
            return;
        }

        var spriteAnimation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(frameCount * frameDurationMilliseconds),
            RepeatBehavior = RepeatBehavior.Forever
        };
        for (var frame = 0; frame < frameCount; frame++)
        {
            spriteAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(
                -frame * frameWidth,
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(frame * frameDurationMilliseconds))));
        }

        ScrobblingConnectingSpriteTranslate.BeginAnimation(TranslateTransform.XProperty, spriteAnimation);
    }

    private void StopScrobblingConnectingAnimation()
    {
        ScrobblingConnectingSpriteTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        ScrobblingConnectingSpriteTranslate.X = 0;
    }

    private void SocialAd_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = AppMetadata.GlobeBaseUri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppDialogWindow.ShowWarning(this, Loc.Get("CouldNotOpenGlobe"), ex.Message);
        }
    }

    private async void LinkSocialAccount_Click(object sender, RoutedEventArgs e)
    {
        if (_isSocialSigningIn)
        {
            return;
        }

        if (_isSocialAccountLinked)
        {
            ShowGlobeAccountAlreadyLinkedWarning();
            return;
        }

        if (_globeConnectionService.HasStoredToken)
        {
            AppDialogWindow.ShowWarning(
                this,
                Loc.Get("CheckingGlobeLink"),
                Loc.Get("MystralIsStillCheckingTheSavedGlobe"));
            return;
        }

        _startSocialLinkRequested = false;
        var transitionId = ++_socialSignInTransitionId;
        using var cancellation = new CancellationTokenSource();
        _socialSignInCancellation = cancellation;
        SocialSigningInText.Text = Loc.Get("WaitingForGlobeApproval");
        SetSocialSigningInState(true);
        SetGlobeApprovalPending(true);

        try
        {
            var profile = await _globeConnectionService.LinkAsync(
                approvalUri => Process.Start(new ProcessStartInfo
                {
                    FileName = approvalUri.AbsoluteUri,
                    UseShellExecute = true
                }),
                cancellation.Token);
            SetGlobeApprovalPending(false);
            if (cancellation.IsCancellationRequested ||
                transitionId != _socialSignInTransitionId ||
                !IsLoaded)
            {
                return;
            }

            _isSocialAccountLinked = true;
            _isSocialSharingAvailable = true;
            _socialProfile = profile;
            AutomaticallyShareBurnsCheckBox.IsChecked = false;
            UpdateSocialPanel(animate: true);
            _ = RefreshSocialAvatarAsync(profile, animate: true);
            RefreshDirtyState();
            SetSocialSigningInState(false);
            AppDialogWindow.ShowConfirmationWithBadge(
                this,
                Loc.Get("GlobeAccountLinked"),
                Loc.Get("YourGlobeAccountIsNowLinkedTo"),
                "Resources/user.ico",
                "Resources/checkmark.ico");
        }
        catch (OperationCanceledException)
        {
            SetGlobeApprovalPending(false);
        }
        catch (GlobeLinkCancelledException)
        {
            SetGlobeApprovalPending(false);
            if (IsLoaded && transitionId == _socialSignInTransitionId)
            {
                SetSocialSigningInState(false);
                AppDialogWindow.ShowError(
                    this,
                    Loc.Get("LinkCanceled"),
                    Loc.Get("TheGlobeAccountLinkWasCanceled"));
            }
        }
        catch (Exception ex)
        {
            SetGlobeApprovalPending(false);
            if (IsLoaded)
            {
                SetSocialSigningInState(false);
                AppDialogWindow.ShowError(this, Loc.Get("CouldNotLinkGlobe"), ex.Message);
            }
        }
        finally
        {
            if (transitionId == _socialSignInTransitionId)
            {
                _socialSignInCancellation = null;
                SetGlobeApprovalPending(false);
                SetSocialSigningInState(false);
            }
        }
    }

    private void TryStartRequestedSocialLink()
    {
        if (!_startSocialLinkRequested || !IsLoaded)
        {
            return;
        }

        if (_isSocialSigningIn)
        {
            _startSocialLinkRequested = false;
            if (_isSocialAccountLinked && !_isGlobeApprovalPending)
            {
                ShowGlobeAccountAlreadyLinkedWarning();
            }
            return;
        }

        if (_isSocialAccountLinked)
        {
            if (_globeConnectionService.State.Status == GlobeConnectionStatus.Validating
                && _globeConnectionService.HasStoredToken)
            {
                return;
            }

            _startSocialLinkRequested = false;
            ShowGlobeAccountAlreadyLinkedWarning();
            return;
        }

        // A cached token may still be completing its initial validation. Wait
        // for StateChanged instead of opening a second, conflicting flow.
        if (_globeConnectionService.HasStoredToken)
        {
            return;
        }

        _startSocialLinkRequested = false;
        LinkSocialAccount_Click(this, new RoutedEventArgs());
    }

    private async void UnlinkSocialAccount_Click(object sender, RoutedEventArgs e)
    {
        CancelSocialSignIn(restoreProfile: true);
        if (!_isSocialAccountLinked || _globeConnectionService.State.IsOffline)
        {
            return;
        }

        if (AppDialogWindow.ShowQuestion(
                this,
                Loc.Get("UnlinkGlobeAccount"),
                Loc.Get("AreYouSureYouWantToUnlink")) != MessageBoxResult.Yes)
        {
            return;
        }

        SocialSigningInText.Text = Loc.Get("UnlinkingFromGlobe");
        SetSocialSigningInState(true);
        try
        {
            await _globeConnectionService.UnlinkAsync();
            _isSocialAccountLinked = false;
            _isSocialSharingAvailable = false;
            _socialProfile = null;
            _socialProfileImage = null;
            AutomaticallyShareBurnsCheckBox.IsChecked = false;
            UpdateSocialPanel(animate: true);
            RefreshDirtyState();
            SetSocialSigningInState(false);
            AppDialogWindow.ShowConfirmationWithBadge(
                this,
                Loc.Get("AccountUnlinked"),
                Loc.Get("YourAccountWasUnlinkedSuccessfully"),
                "Resources/user.ico",
                "Resources/cross.ico");
        }
        catch (Exception ex)
        {
            SetSocialSigningInState(false);
            AppDialogWindow.ShowError(this, Loc.Get("CouldNotUnlinkGlobe"), ex.Message);
        }
        finally
        {
            if (IsLoaded)
            {
                SetSocialSigningInState(false);
            }
        }
    }

    private void SetSocialSigningInState(bool isSigningIn)
    {
        _isSocialSigningIn = isSigningIn;
        SocialProfileContent.Visibility = isSigningIn
            ? Visibility.Collapsed
            : Visibility.Visible;
        SocialSigningInPanel.Visibility = isSigningIn
            ? Visibility.Visible
            : Visibility.Collapsed;
        AutomaticallyShareBurnsCheckBox.IsEnabled = !isSigningIn
            && _isSocialAccountLinked
            && _isSocialSharingAvailable;
        SendPlaysToGlobeCheckBox.IsEnabled = !isSigningIn && _isSocialAccountLinked;

        if (isSigningIn)
        {
            StartSocialSignInAnimation();
        }
        else
        {
            StopSocialSignInAnimation();
        }
    }

    private void SetGlobeApprovalPending(bool isPending)
    {
        _isGlobeApprovalPending = isPending;
        CloseButton.IsEnabled = !isPending;
    }

    private void ShowGlobeAccountAlreadyLinkedWarning()
    {
        AppDialogWindow.ShowWarning(
            this,
            Loc.Get("GlobeAlreadyLinked"),
            Loc.Get("UnlinkYourCurrentGlobeAccountBeforeLinking"));
    }

    private void StartSocialSignInAnimation()
    {
        const int frameCount = 32;
        const int frameWidth = 48;
        const int frameDurationMilliseconds = 58;

        SocialSigningInSpriteTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        SocialSigningInSpriteTranslate.X = 0;

        var spriteAnimation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(frameCount * frameDurationMilliseconds),
            RepeatBehavior = RepeatBehavior.Forever
        };
        for (var frame = 0; frame < frameCount; frame++)
        {
            spriteAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(
                -frame * frameWidth,
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(frame * frameDurationMilliseconds))));
        }

        SocialSigningInSpriteTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            spriteAnimation);
    }

    private void StopSocialSignInAnimation()
    {
        SocialSigningInSpriteTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        SocialSigningInSpriteTranslate.X = 0;
    }

    private void CancelSocialSignIn(bool restoreProfile)
    {
        if (!_isSocialSigningIn && _socialSignInCancellation is null)
        {
            return;
        }

        _socialSignInTransitionId++;
        _socialSignInCancellation?.Cancel();
        _socialSignInCancellation = null;
        SetGlobeApprovalPending(false);

        if (restoreProfile)
        {
            SetSocialSigningInState(false);
        }
        else
        {
            _isSocialSigningIn = false;
        }
    }

    private void GlobeConnectionService_StateChanged(
        object? sender,
        GlobeConnectionStateChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(
                () => GlobeConnectionService_StateChanged(sender, e));
            return;
        }

        var wasLinked = _isSocialAccountLinked;
        var previousAvatarUrl = _socialProfile?.AvatarUrl;
        _isSocialAccountLinked = e.State.IsLinked;
        _isSocialSharingAvailable = e.State.CanShare;
        _socialProfile = e.State.Profile;
        if (e.State.Status == GlobeConnectionStatus.Unlinked)
        {
            _socialProfileImage = null;
            AutomaticallyShareBurnsCheckBox.IsChecked = false;
        }
        else if (_socialProfile is not null
                 && (!string.Equals(previousAvatarUrl, _socialProfile.AvatarUrl, StringComparison.Ordinal)
                     || _socialProfileImage is null))
        {
            _socialProfileImage = TryLoadCachedSocialAvatar(_socialProfile);
        }

        var nextFramePresence = GetSocialFramePresence();
        UpdateSocialPanel(
            animate: wasLinked != _isSocialAccountLinked
                || _socialFramePresence != nextFramePresence);
        if (_socialProfile is not null
            && !e.State.IsChecking
            && string.IsNullOrWhiteSpace(e.State.ErrorMessage))
        {
            _ = RefreshSocialAvatarAsync(_socialProfile, animate: false);
        }
        RefreshDirtyState();
        TryStartRequestedSocialLink();
    }

    private async Task RefreshSocialProfileAsync()
    {
        if (!_globeConnectionService.HasStoredToken
            || _globeConnectionService.State.IsChecking)
        {
            return;
        }

        try
        {
            await _globeConnectionService.ValidateAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Validation publishes its linked/offline state and the main
            // window owns the once-per-outage warning. Opening Settings must
            // not add a second error dialog for the same background check.
        }
    }

    private async Task RefreshSocialAvatarAsync(GlobeProfile profile, bool animate)
    {
        var generation = ++_socialAvatarGeneration;
        var placeholder = IconImageSource.LoadSiteImage("Resources/Images/placeholder_pfp.png");
        if (!Uri.TryCreate(profile.AvatarUrl, UriKind.Absolute, out var avatarUri)
            || !AppMetadata.IsTrustedGlobeAvatarUri(avatarUri))
        {
            _socialProfileImage = placeholder;
            UpdateSocialPanel(animate);
            return;
        }

        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(15)
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            client.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                CreateFreshAvatarRequestUri(avatarUri));
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue
            {
                NoCache = true
            };
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is > MaximumSocialAvatarDownloadBytes)
            {
                throw new InvalidDataException(Loc.Get("TheGlobeProfileImageIsTooLarge"));
            }

            var bytes = await ReadSocialAvatarBytesAsync(response.Content, timeout.Token);

            var image = DecodeSocialAvatar(bytes);
            if (generation != _socialAvatarGeneration
                || _socialProfile?.AvatarUrl != profile.AvatarUrl
                || !IsLoaded)
            {
                return;
            }

            _socialProfileImage = image;
            _globeConnectionService.CacheAvatar(profile, EncodeSocialAvatar(image));
            UpdateSocialPanel(animate);
        }
        catch
        {
            if (generation == _socialAvatarGeneration
                && _socialProfile?.AvatarUrl == profile.AvatarUrl
                && IsLoaded)
            {
                _socialProfileImage ??= placeholder;
                UpdateSocialPanel(animate);
            }
        }
    }

    internal static Uri CreateFreshAvatarRequestUri(Uri avatarUri)
    {
        ArgumentNullException.ThrowIfNull(avatarUri);
        var cdnBase = AppMetadata.GlobeAvatarCdnBaseUri;
        if (!avatarUri.IsAbsoluteUri
            || cdnBase is null
            || !string.IsNullOrEmpty(avatarUri.Query)
            || !string.Equals(avatarUri.Scheme, cdnBase.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(avatarUri.IdnHost, cdnBase.IdnHost, StringComparison.OrdinalIgnoreCase)
            || avatarUri.Port != cdnBase.Port)
        {
            return avatarUri;
        }

        var builder = new UriBuilder(avatarUri)
        {
            Query = "mystral_refresh=" + Guid.NewGuid().ToString("N")
        };
        return builder.Uri;
    }

    private ImageSource? TryLoadCachedSocialAvatar(GlobeProfile? profile)
    {
        if (profile is null)
        {
            return null;
        }

        var bytes = _globeConnectionService.GetCachedAvatar(profile.AvatarUrl);
        if (bytes is null)
        {
            return null;
        }

        try
        {
            return DecodeSocialAvatar(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static System.Windows.Media.Imaging.BitmapSource DecodeSocialAvatar(byte[] bytes)
    {
        using var metadataStream = new MemoryStream(bytes, writable: false);
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
            metadataStream,
            System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation,
            System.Windows.Media.Imaging.BitmapCacheOption.None);
        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException(Loc.Get("TheGlobeProfileImageIsInvalid"));
        }

        var sourceWidth = decoder.Frames[0].PixelWidth;
        var sourceHeight = decoder.Frames[0].PixelHeight;
        if (!AreSocialAvatarDimensionsSafe(sourceWidth, sourceHeight))
        {
            throw new InvalidDataException(Loc.Get("TheGlobeProfileImageDimensionsAreNot"));
        }

        using var stream = new MemoryStream(bytes, writable: false);
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        if (sourceWidth >= sourceHeight)
        {
            image.DecodePixelWidth = SocialAvatarDecodeDimension;
        }
        else
        {
            image.DecodePixelHeight = SocialAvatarDecodeDimension;
        }
        image.StreamSource = stream;
        image.EndInit();
        if (image.PixelWidth <= 0
            || image.PixelHeight <= 0
            || image.PixelWidth > SocialAvatarDecodeDimension
            || image.PixelHeight > SocialAvatarDecodeDimension)
        {
            throw new InvalidDataException(Loc.Get("TheGlobeProfileImageIsInvalid"));
        }

        image.Freeze();
        return image;
    }

    internal static bool AreSocialAvatarDimensionsSafe(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        var smallerDimension = Math.Min(width, height);
        var largerDimension = Math.Max(width, height);
        return largerDimension <= MaximumSocialAvatarSourceDimension
               && (long)width * height <= MaximumSocialAvatarSourcePixels
               && (long)largerDimension <= (long)smallerDimension * MaximumSocialAvatarAspectRatio;
    }

    private static async Task<byte[]> ReadSocialAvatarBytesAsync(
        HttpContent content,
        CancellationToken cancellationToken)
    {
        await using var input = await content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await input.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0)
            {
                return output.ToArray();
            }

            if (output.Length + read > MaximumSocialAvatarDownloadBytes)
            {
                throw new InvalidDataException(Loc.Get("TheGlobeProfileImageIsTooLarge"));
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }

    private static byte[] EncodeSocialAvatar(System.Windows.Media.Imaging.BitmapSource image)
    {
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private void UpdateSocialPanel(bool animate)
    {
        AutomaticallyShareBurnsCheckBox.IsEnabled = _isSocialAccountLinked
            && _isSocialSharingAvailable
            && !_isSocialSigningIn;
        SendPlaysToGlobeCheckBox.IsEnabled = _isSocialAccountLinked && !_isSocialSigningIn;
        AutomaticallyShareBurnsCheckBox.ToolTip = _isSocialAccountLinked && !_isSocialSharingAvailable
            ? Loc.Get("SharingWillBeAvailableWhenGlobeReconnects")
            : null;
        var isGlobeOffline = _globeConnectionService.State.IsOffline;
        UnlinkSocialAccountLink.IsEnabled = _isSocialAccountLinked && !isGlobeOffline;
        UnlinkSocialAccountLink.ToolTip = isGlobeOffline
            ? Loc.Get("UnlinkingWillBeAvailableWhenGlobeReconnects")
            : null;
        var profile = _socialProfile;
        SocialUsernameText.Text = profile?.DisplayUsername
            ?? (_isSocialAccountLinked ? Loc.Get("GlobeUnavailable") : string.Empty);
        SocialDisplayNameText.Text = profile?.DisplayName
            ?? (_isSocialAccountLinked ? Loc.Get("AccountLinked") : string.Empty);
        var cdCount = profile?.CdCount ?? 0;
        SocialCdCountText.Text = profile is null && _isSocialAccountLinked
            ? Loc.Get("AccountDetailsWillRefreshWhenGlobeReconnects")
            : Loc.Get("BurnedTotal", cdCount);
        // The frame reflects reachability and scrobbling state: an unreachable
        // globe settles into offline, while linked + paused scrobbling shows DND.
        UpdateSocialProfileFrame(animate);

        var transitionId = ++_socialProfileTransitionId;
        SocialProfileDetailsHost.BeginAnimation(OpacityProperty, null);
        if (!animate)
        {
            ApplySocialProfileDetailsVisibility();
            SocialProfileDetailsHost.Opacity = 1;
            return;
        }

        SocialProfileDetailsHost.Opacity = 0;
        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(120));
        fadeOut.Completed += (_, _) =>
        {
            if (transitionId != _socialProfileTransitionId)
            {
                return;
            }

            ApplySocialProfileDetailsVisibility();
            SocialProfileDetailsHost.Opacity = 1;
            SocialProfileDetailsHost.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        };
        SocialProfileDetailsHost.BeginAnimation(OpacityProperty, fadeOut);
    }

    private SocialProfilePresence GetSocialFramePresence()
    {
        if (!_isSocialAccountLinked || _globeConnectionService.State.IsOffline)
        {
            return SocialProfilePresence.Offline;
        }

        return SendPlaysToGlobeCheckBox.IsChecked == true
            ? SocialProfilePresence.Online
            : SocialProfilePresence.DoNotDisturb;
    }

    private void UpdateSocialProfileFrame(bool animate)
    {
        var presence = GetSocialFramePresence();
        SocialProfileFrame.SetProfile(
            presence,
            _socialProfileImage
            ?? IconImageSource.LoadSiteImage("Resources/Images/placeholder_pfp.png"),
            animate);
        _socialFramePresence = presence;
    }

    private void ApplySocialProfileDetailsVisibility()
    {
        UnlinkedSocialProfilePanel.Visibility = _isSocialAccountLinked
            ? Visibility.Collapsed
            : Visibility.Visible;
        LinkedSocialProfilePanel.Visibility = _isSocialAccountLinked
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    internal void PrepareForCloseRequest()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        if (!IsVisible)
        {
            Show();
        }

        Activate();
    }

    internal bool WarnIfGlobeApprovalPreventsClose()
    {
        if (!_isGlobeApprovalPending)
        {
            return false;
        }

        if (_isGlobeApprovalCloseWarningOpen)
        {
            return true;
        }

        _isGlobeApprovalCloseWarningOpen = true;
        try
        {
            AppDialogWindow.ShowWarning(
                this,
                Loc.Get("GlobeApprovalPending"),
                Loc.Get("FinishOrCancelTheGlobeApprovalBefore"));
        }
        finally
        {
            _isGlobeApprovalCloseWarningOpen = false;
        }

        return true;
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (WarnIfGlobeApprovalPreventsClose())
        {
            e.Cancel = true;
            CloseRequestCanceled?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (_isCloseRequestPending)
        {
            e.Cancel = true;
            return;
        }

        if (_isSaving)
        {
            e.Cancel = true;
            CloseRequestCanceled?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (_isClosingConfirmed || !_hasUnsavedChanges)
        {
            return;
        }

        _isCloseRequestPending = true;
        try
        {
            var result = AppDialogWindow.ShowQuestion(
                this,
                Loc.Get("UnsavedChanges"),
                Loc.Get("SaveYourSettingsBeforeClosing"));

            if (result == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
                CloseRequestCanceled?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (result == MessageBoxResult.No)
            {
                _isClosingConfirmed = true;
                return;
            }

            e.Cancel = true;
            if (await SaveSettingsAsync(showSuccess: false))
            {
                _isClosingConfirmed = true;
                _ = Dispatcher.BeginInvoke(Close);
            }
            else
            {
                CloseRequestCanceled?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            _isCloseRequestPending = false;
        }
    }

    private void UpdateLastFmStatus()
    {
        var credentials = CreateSettingsFromFields().LastFm;
        if (!credentials.Enabled)
        {
            SetLastFmStatus(Loc.Get("LastFmDisabled"), isWarning: false);
            return;
        }

        if (credentials.IsConfigured && _lastFmService.IsKeyRefusedFor(credentials.ApiKey))
        {
            SetLastFmStatus(
                Loc.Get("CheckItOrTurnLastFmOff", LastFmService.KeyRefusedMessage),
                isWarning: true);
            return;
        }

        if (credentials.IsConfigured)
        {
            SetLastFmStatus(
                credentials.ScrobblingEnabled
                    ? Loc.Get("LastFmAccountAndScrobblingAccessWill")
                    : Loc.Get("LastFmAPIKeyAndUsernameWill"),
                isWarning: false);
            return;
        }

        SetLastFmStatus(
            credentials.ScrobblingEnabled && credentials.HasViewerCredentials
                ? Loc.Get("ScrobblingAlsoNeedsTheAPISecretAnd")
                : Loc.Get("LastFmNeedsAnAPIKeyAnd"),
            isWarning: true);
    }

    private void SetLastFmStatus(string message, bool isWarning)
    {
        LastFmStatusText.Text = message;
        LastFmStatusText.Foreground = isWarning
            ? System.Windows.Media.Brushes.DarkRed
            : System.Windows.Media.Brushes.DimGray;
        StatusIcon.Source = isWarning
            ? IconImageSource.LoadSiteImage("Resources/Images/WarningIcon.png")
            : IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
    }

    private void DiscordRichPresenceService_StateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => DiscordRichPresenceService_StateChanged(sender, e));
            return;
        }

        if (_isWindowClosed)
        {
            return;
        }

        UpdateDiscordStatus();
    }

    private void OpenDiscordDeveloperPortal_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://discord.com/developers/applications",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppDialogWindow.ShowWarning(this, Loc.Get("CouldNotOpenBrowser"), ex.Message);
        }
    }

    private void UpdateDiscordStatus()
    {
        var draft = CreateSettingsFromFields().DiscordRichPresence;
        var saved = _settingsService.Settings.DiscordRichPresence;

        if (!draft.Enabled)
        {
            SetDiscordStatus(Loc.Get("DiscordRichPresenceIsOff"), isWarning: false);
            return;
        }

        if (!draft.HasValidApplicationId)
        {
            SetDiscordStatus(
                Loc.Get("DiscordIdRequired"),
                isWarning: true);
            return;
        }

        if (draft != saved)
        {
            SetDiscordStatus(
                Loc.Get("SaveSettingsToConnectToDiscordWith"),
                isWarning: false);
            return;
        }

        var state = _discordRichPresenceService.State;
        SetDiscordStatus(
            state.StatusMessage,
            isWarning: state.Status is DiscordPresenceConnectionStatus.Error
                or DiscordPresenceConnectionStatus.InvalidConfiguration
                or DiscordPresenceConnectionStatus.InvalidApplicationId
                or DiscordPresenceConnectionStatus.Unavailable);
    }

    private void SetDiscordStatus(string message, bool isWarning)
    {
        DiscordStatusText.Text = message;
        DiscordStatusText.Foreground = isWarning
            ? System.Windows.Media.Brushes.DarkRed
            : System.Windows.Media.Brushes.DimGray;
        DiscordStatusIcon.Source = isWarning
            ? IconImageSource.LoadSiteImage("Resources/Images/WarningIcon.png")
            : IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
    }

    private void UpdateDirtyStatus()
    {
        var settings = CreateSettingsFromFields();
        SaveButton.IsEnabled = _hasUnsavedChanges && !_isSaving && CanSave(settings);
        DirtyStatusText.Text = _isSaving
            ? Loc.Get("Saving")
            : _hasUnsavedChanges
                ? CanSave(settings)
                    ? Loc.Get("UnsavedChanges")
                    : !settings.DiscordRichPresence.IsValid
                        ? Loc.Get("EnterAValidDiscordAppID")
                        : !settings.MediaSource.IsValid
                            ? Loc.Get("SelectAtLeastOneApp")
                            : Loc.Get("CompleteRequiredFields")
                : string.Empty;
    }

    private static bool CanSave(AppSettings settings)
    {
        return (!settings.LastFm.Enabled || settings.LastFm.IsConfigured)
            && settings.DiscordRichPresence.IsValid
            && settings.MediaSource.IsValid;
    }

    private void LoadHistory()
    {
        try
        {
            var records = LocalScrobbleCacheService.Instance.LoadAllRecords();
            HistoryListView.ItemsSource = records;

            bool hasHistory = records != null && records.Count > 0;
            ClearHistoryButton.IsEnabled = hasHistory;
            ExportHistoryButton.IsEnabled = hasHistory;
        }
        catch
        {
            ClearHistoryButton.IsEnabled = false;
            ExportHistoryButton.IsEnabled = false;
        }
    }

    private void LocalScrobbleCache_ScrobbleAdded(object? sender, ScrobbleRecord record)
    {
        Dispatcher.Invoke(() =>
        {
            if (CategoriesListBox.SelectedItem == HistoryCategoryItem)
            {
                LoadHistory();
            }
        });
    }

    private void RefreshHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        LoadHistory();
    }

    internal static async Task CheckForUpdatesAsync(Window owner, bool showNoUpdateMessage, bool showErrors, Button? sourceButton = null)
    {
        var originalContent = sourceButton?.Content;
        OperationProgressWindow? progressWindow = null;
        if (sourceButton is not null)
        {
            sourceButton.IsEnabled = false;
            sourceButton.Content = Loc.Get("Checking");
        }

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);

            using var response = await client.GetAsync("https://api.github.com/repos/ponkis/mystral/releases/latest");
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync();
            using var release = await JsonDocument.ParseAsync(stream);
            var root = release.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(tag))
            {
                throw new InvalidOperationException(Loc.Get("GitHubReleaseDidNotIncludeATag"));
            }

            if (!IsNewerRelease(tag, AppMetadata.Version))
            {
                if (showNoUpdateMessage)
                {
                    AppDialogWindow.ShowInformation(owner, Loc.Get("NoUpdatesFound"), Loc.Get("MystralIsUpToDate", AppMetadata.Version));
                }
                return;
            }

            var latestVersion = tag.Trim().TrimStart('v', 'V');
            var (installerName, installerUrl) = FindInstallerAsset(root);
            if (AppDialogWindow.ShowQuestion(owner, Loc.Get("UpdateAvailable"), Loc.Get("MystralIsAvailableDownloadAndRunThe", latestVersion)) != MessageBoxResult.Yes)
            {
                return;
            }

            if (sourceButton is not null)
            {
                sourceButton.Content = Loc.Get("Downloading");
            }

            string? installerPath = null;
            while (installerPath is null)
            {
                using var downloadCancellation = new CancellationTokenSource();
                Exception? downloadError = null;
                var activeProgressWindow = new OperationProgressWindow(
                    owner,
                    Loc.Get("DownloadingUpdate"),
                    Loc.Get("DownloadingUpdate"),
                    $"Mystral {latestVersion}",
                    isIndeterminate: false,
                    downloadCancellation.Cancel,
                    iconPath: "Resources/ico.ico");
                progressWindow = activeProgressWindow;
                activeProgressWindow.ContentRendered += async (_, _) =>
                {
                    try
                    {
                        installerPath = await DownloadInstallerAsync(
                            client,
                            installerUrl,
                            installerName,
                            activeProgressWindow.SetByteProgress,
                            downloadCancellation.Token);
                    }
                    catch (Exception ex)
                    {
                        downloadError = ex;
                    }
                    finally
                    {
                        activeProgressWindow.CloseOperationWindow();
                    }
                };
                activeProgressWindow.ShowDialog();
                progressWindow = null;

                if (downloadCancellation.IsCancellationRequested)
                {
                    DeleteDownloadedInstaller(installerPath);
                    AppDialogWindow.ShowInformation(
                        owner,
                        Loc.Get("UpdateCanceled"),
                        Loc.Get("UpdateCanceledDetails"));
                    return;
                }

                downloadError ??= activeProgressWindow.CancellationError;
                if (downloadError is null && installerPath is not null)
                {
                    break;
                }

                downloadError ??= new IOException(Loc.Get("TheUpdateDownloadEndedWithoutProducingAn"));
                var retry = AppDialogWindow.ShowRetryCancel(
                    owner,
                    Loc.Get("UpdateDownloadFailed"),
                    Loc.Get("UpdateDownloadFailure", latestVersion, DescribeUpdateDownloadFailure(downloadError)));
                if (retry != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            if (sourceButton is not null)
            {
                sourceButton.Content = Loc.Get("Launching");
            }

            if (Process.Start(new ProcessStartInfo { FileName = installerPath, UseShellExecute = true }) is null)
            {
                throw new InvalidOperationException(Loc.Get("WindowsDidNotStartTheInstaller"));
            }

            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (showErrors)
            {
                AppDialogWindow.ShowWarning(owner, Loc.Get("UpdateCheckFailed"), Loc.Get("CouldNotCheckGitHubReleases", ex.Message));
            }
        }
        finally
        {
            progressWindow?.CloseOperationWindow();
            if (sourceButton is not null)
            {
                sourceButton.Content = originalContent;
                sourceButton.IsEnabled = true;
            }
        }
    }

    private static (string Name, string Url) FindInstallerAsset(JsonElement release)
    {
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? string.Empty;
            if (!name.EndsWith("-win-x64-setup.exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var url = asset.GetProperty("browser_download_url").GetString();
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new InvalidOperationException(Loc.Get("GitHubReleaseInstallerDidNotIncludeA"));
            }

            return (name, url);
        }

        throw new InvalidOperationException(Loc.Get("NoWinX64InstallerWasAttachedTo"));
    }

    internal static async Task<string> DownloadInstallerAsync(HttpClient client, string url, string assetName, Action<long, long?> progress, CancellationToken cancellationToken)
    {
        var fileName = Path.GetFileName(assetName);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new InvalidOperationException(Loc.Get("GitHubReleaseInstallerHadAnInvalidFile"));
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(Loc.Get("GitHubReleaseInstallerURLWasNotHTTPS"));
        }

        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var path = Path.Combine(Path.GetTempPath(), fileName);
        var totalBytes = response.Content.Headers.ContentLength;
        var downloadedBytes = 0L;
        var buffer = new byte[81920];
        progress(0, totalBytes);

        try
        {
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var output = File.Create(path);
            int bytesRead;
            while ((bytesRead = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                downloadedBytes += bytesRead;
                progress(downloadedBytes, totalBytes);
            }

            if (downloadedBytes == 0)
            {
                throw new IOException(Loc.Get("TheUpdateServerReturnedAnEmptyInstaller"));
            }

            if (totalBytes is > 0 && downloadedBytes != totalBytes.Value)
            {
                throw new IOException(Loc.Get("TheConnectionClosedBeforeTheInstallerFinished"));
            }

            progress(downloadedBytes, totalBytes ?? downloadedBytes);
            return path;
        }
        catch
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
            }

            throw;
        }
    }

    internal static string DescribeUpdateDownloadFailure(Exception exception)
    {
        if (exception is TaskCanceledException)
        {
            return Loc.Get("TheDownloadTimedOut");
        }

        var cause = exception;
        while (cause.InnerException is not null)
        {
            cause = cause.InnerException;
        }

        if (cause is TaskCanceledException)
        {
            return Loc.Get("TheDownloadTimedOut");
        }

        return string.IsNullOrWhiteSpace(cause.Message)
            ? Loc.Get("TheConnectionWasInterruptedBeforeTheDownload")
            : cause.Message.Trim();
    }

    private static void DeleteDownloadedInstaller(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch
        {
        }
    }

    private void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        var result = AppDialogWindow.ShowQuestion(
            this,
            Loc.Get("ClearHistoryTitle"),
            Loc.Get("ClearHistoryPrompt"));

        if (result == MessageBoxResult.Yes)
        {
            if (LocalScrobbleCacheService.Instance.ClearHistory())
            {
                LoadHistory();
                AppDialogWindow.ShowInformation(
                    this,
                    Loc.Get("HistoryCleared"),
                    Loc.Get("PlaybackHistoryHasBeenSuccessfullyCleared"));
            }
            else
            {
                AppDialogWindow.ShowError(
                    this,
                    Loc.Get("ErrorClearingHistory"),
                    Loc.Get("FailedToClearPlaybackHistory"));
            }
        }
    }

    private void RemoveHistoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem menuItem && menuItem.DataContext is ScrobbleRecord record)
        {
            if (HistoryListView.ItemsSource is List<ScrobbleRecord> records)
            {
                var selectedRecords = records.Where(r => r.IsSelected).ToList();
                if (selectedRecords.Count > 0)
                {
                    if (!selectedRecords.Contains(record))
                    {
                        selectedRecords.Add(record);
                    }

                    var result = AppDialogWindow.ShowQuestion(
                        this,
                        Loc.Get("DeleteItems"),
                        Loc.Get("DeleteItemsPrompt", selectedRecords.Count));

                    if (result == MessageBoxResult.Yes)
                    {
                        LocalScrobbleCacheService.Instance.RemoveRecords(selectedRecords);
                        LoadHistory();
                    }
                }
                else
                {
                    var result = AppDialogWindow.ShowQuestion(
                        this,
                        Loc.Get("DeleteItem"),
                        Loc.Get("DeleteScrobblePrompt", record.Title));

                    if (result == MessageBoxResult.Yes)
                    {
                        LocalScrobbleCacheService.Instance.RemoveRecord(record);
                        LoadHistory();
                    }
                }
            }
        }
    }

    private void ExportHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Filter = Loc.Get("CsvFiles") + " (*.csv)|*.csv",
            FileName = "mystral_scrobbles.csv"
        };

        if (sfd.ShowDialog() == true)
        {
            try
            {
                var records = LocalScrobbleCacheService.Instance.LoadAllRecords();
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("Artist,Album,Track,Timestamp");
                foreach (var record in records)
                {
                    var artist = EscapeCsv(record.Artist);
                    var album = EscapeCsv(record.Album);
                    var track = EscapeCsv(record.Title);
                    sb.AppendLine($"{artist},{album},{track},{record.Timestamp}");
                }

                System.IO.File.WriteAllText(sfd.FileName, sb.ToString(), System.Text.Encoding.UTF8);
                AppDialogWindow.ShowConfirmationWithIcon(
                    this,
                    Loc.Get("ExportComplete"),
                    Loc.Get("PlaybackHistoryExportedSuccessfully"),
                    "Resources/csv.ico");
            }
            catch (Exception ex)
            {
                AppDialogWindow.ShowWarning(this, Loc.Get("ExportFailed"), Loc.Get("FailedToExportHistory", ex.Message));
            }
        }
    }

    private static string EscapeCsv(string val)
    {
        if (string.IsNullOrEmpty(val)) return string.Empty;
        if (val.Contains(",") || val.Contains("\"") || val.Contains("\n") || val.Contains("\r"))
        {
            return $"\"{val.Replace("\"", "\"\"")}\"";
        }
        return val;
    }

    private void InitializeCacheCategoryRows()
    {
        _cacheCategoryItems.Clear();
        foreach (var category in AssetCacheService.Categories)
        {
            _cacheCategoryItems.Add(new CacheCategoryDisplayItem(
                category,
                AssetCacheService.GetCategoryDisplayName(category)));
        }

        CacheCategoriesItemsControl.ItemsSource = _cacheCategoryItems;
    }

    private void PopulateCacheLimitComboBox(int selectedMegabytes)
    {
        var normalized = AssetCacheSettings.NormalizeMaxSizeMegabytes(selectedMegabytes);
        CacheLimitComboBox.Items.Clear();

        var presets = new List<int>(AssetCacheSettings.SizePresetsMegabytes);
        if (!presets.Contains(normalized))
        {
            presets.Add(normalized);
            presets.Sort(static (a, b) =>
            {
                if (a == 0) return 1;
                if (b == 0) return -1;
                return a.CompareTo(b);
            });
        }

        ComboBoxItem? match = null;
        foreach (var preset in presets)
        {
            var label = preset switch
            {
                AssetCacheSettings.UnlimitedMaxSizeMegabytes => Loc.Get("Unlimited"),
                AssetCacheSettings.DefaultMaxSizeMegabytes => Loc.Get("DefaultCacheLimit"),
                1024 => "1 GB",
                >= 1024 when preset % 1024 == 0 => $"{preset / 1024} GB",
                _ => $"{preset} MB"
            };
            var item = new ComboBoxItem
            {
                Content = label,
                Tag = preset
            };
            CacheLimitComboBox.Items.Add(item);
            if (preset == normalized)
            {
                match = item;
            }
        }

        CacheLimitComboBox.SelectedItem = match ?? CacheLimitComboBox.Items[0];
    }

    private int GetSelectedCacheLimitMegabytes()
    {
        if (CacheLimitComboBox.SelectedItem is ComboBoxItem { Tag: int value })
        {
            return AssetCacheSettings.NormalizeMaxSizeMegabytes(value);
        }

        return AssetCacheSettings.DefaultMaxSizeMegabytes;
    }

    private void CacheSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingSettings)
        {
            return;
        }

        _cacheActionFeedback = string.Empty;
        _cacheActionFeedbackIsWarning = false;
        UpdateCacheUsagePreview();
        UpdateCacheStatusMessage();
        RefreshDirtyState();
    }

    private void CacheCategoryCheckBox_Click(object sender, RoutedEventArgs e)
    {
        UpdateClearCacheButtonState();
    }

    private async void RefreshCacheButton_Click(object sender, RoutedEventArgs e)
    {
        _cacheActionFeedback = string.Empty;
        _cacheActionFeedbackIsWarning = false;
        await RefreshCacheStatsAsync();
    }

    private void OpenTranslations_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Loc.PrepareUserDirectory();
            Process.Start(new ProcessStartInfo(Loc.UserDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppDialogWindow.ShowWarning(this, Loc.Get("CouldNotOpenFolder"), ex.Message);
        }
    }

    private void OpenCacheFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = _assetCacheService.CacheDirectory;
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppDialogWindow.ShowWarning(
                this,
                Loc.Get("CouldNotOpenFolder"),
                Loc.Get("CouldNotOpenTheCacheFolder", ex.Message));
        }
    }

    private async void ClearCacheButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isClearingCache)
        {
            return;
        }

        var selectedCategories = _cacheCategoryItems
            .Where(static item => item.IsSelected)
            .Select(static item => item.Category)
            .ToArray();
        if (selectedCategories.Length == 0)
        {
            return;
        }

        var clearingAll = selectedCategories.Length == _cacheCategoryItems.Count;
        var selectedBytes = _cacheCategoryItems
            .Where(static item => item.IsSelected)
            .Sum(static item => item.TotalBytes);
        var selectedItems = _cacheCategoryItems
            .Where(static item => item.IsSelected)
            .Sum(static item => item.ItemCount);

        var prompt = clearingAll
            ? Loc.Get("RemoveAllCachedAssetsMystralWillDownload", AssetCacheService.FormatByteSize(selectedBytes))
            : selectedItems > 0
                ? Loc.Get("RemoveCachedItems", selectedItems, AssetCacheService.FormatByteSize(selectedBytes))
                : Loc.Get("RemoveCachedDataFromTheSelectedCategories", AssetCacheService.FormatByteSize(selectedBytes));

        var confirmation = AppDialogWindow.ShowQuestion(
            this,
            clearingAll ? Loc.Get("ClearCache") : Loc.Get("ClearSelectedCache"),
            prompt);
        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        _isClearingCache = true;
        RefreshCacheButton.IsEnabled = false;
        ClearCacheButton.IsEnabled = false;
        SetCacheStatus(Loc.Get("ClearingCache"), isWarning: false);
        try
        {
            var result = await _assetCacheService.ClearAsync(selectedCategories);
            if (_isWindowClosed)
            {
                return;
            }

            if (result.SkippedLockedCount > 0)
            {
                _cacheActionFeedback = result.FreedBytes > 0
                    ? Loc.Get("CacheFreedSkipped", AssetCacheService.FormatByteSize(result.FreedBytes), result.SkippedLockedCount)
                    : Loc.Get("CacheSkipped", result.SkippedLockedCount);
                _cacheActionFeedbackIsWarning = true;
            }
            else if (result.DeletedItemCount > 0)
            {
                _cacheActionFeedback = Loc.Get("CacheClearedCount", result.DeletedItemCount, AssetCacheService.FormatByteSize(result.FreedBytes));
                _cacheActionFeedbackIsWarning = false;
            }
            else if (result.FreedBytes > 0)
            {
                _cacheActionFeedback = Loc.Get("ClearedCacheFreed", AssetCacheService.FormatByteSize(result.FreedBytes));
                _cacheActionFeedbackIsWarning = false;
            }
            else
            {
                _cacheActionFeedback = Loc.Get("CacheIsAlreadyEmpty");
                _cacheActionFeedbackIsWarning = false;
            }

            await RefreshCacheStatsAsync();
        }
        catch (Exception ex)
        {
            if (!_isWindowClosed)
            {
                _cacheActionFeedback = Loc.Get("CouldNotClearCache", ex.Message);
                _cacheActionFeedbackIsWarning = true;
                UpdateCacheStatusMessage();
            }
        }
        finally
        {
            _isClearingCache = false;
            if (!_isWindowClosed)
            {
                RefreshCacheButton.IsEnabled = true;
                UpdateClearCacheButtonState();
            }
        }
    }

    private async Task PruneAndRefreshCacheStatsAsync()
    {
        try
        {
            await _assetCacheService.PruneAsync();
        }
        catch
        {
        }

        await RefreshCacheStatsAsync();
    }

    private async Task RefreshCacheStatsAsync()
    {
        var generation = ++_cacheStatsRefreshGeneration;
        if (_latestCacheStats is null)
        {
            CacheUsageText.Text = Loc.Get("CheckingCache");
            CacheTotalCountText.Text = string.Empty;
        }

        try
        {
            var stats = await _assetCacheService.GetStatsAsync();
            if (_isWindowClosed || generation != _cacheStatsRefreshGeneration)
            {
                return;
            }

            _latestCacheStats = stats;
            var byCategory = stats.Categories.ToDictionary(static c => c.Category);
            foreach (var row in _cacheCategoryItems)
            {
                if (byCategory.TryGetValue(row.Category, out var categoryStats))
                {
                    row.Update(categoryStats.ItemCount, categoryStats.TotalBytes);
                }
                else
                {
                    row.Update(0, 0);
                }
            }

            UpdateCacheUsagePreview();
            UpdateClearCacheButtonState();
            UpdateCacheStatusMessage();
        }
        catch
        {
            if (_isWindowClosed || generation != _cacheStatsRefreshGeneration)
            {
                return;
            }

            CacheUsageText.Text = Loc.Get("CacheInformationUnavailable");
            CacheTotalCountText.Text = string.Empty;
        }
    }

    private void UpdateCacheUsagePreview()
    {
        var stats = _latestCacheStats;
        if (stats is null)
        {
            return;
        }

        var selectedLimitMb = GetSelectedCacheLimitMegabytes();
        var limitBytes = selectedLimitMb <= 0 ? 0L : (long)selectedLimitMb * 1024L * 1024L;
        var usedText = AssetCacheService.FormatByteSize(stats.TotalBytes);

        if (limitBytes > 0)
        {
            var limitText = AssetCacheService.FormatByteSize(limitBytes);
            CacheUsageText.Text = Loc.Get("CacheUsage", usedText, limitText);
            var percent = Math.Clamp((stats.TotalBytes * 100.0) / limitBytes, 0.0, 100.0);
            CacheUsageProgressBar.Visibility = Visibility.Visible;
            CacheUsageProgressBar.Value = percent;
            CacheUsageProgressBar.ToolTip = Loc.Get("CachePercent", percent);
        }
        else
        {
            CacheUsageText.Text = Loc.Get("Used", usedText);
            CacheUsageProgressBar.Visibility = Visibility.Collapsed;
            CacheUsageProgressBar.ToolTip = null;
        }

        CacheTotalCountText.Text = stats.TotalItemCount == 0
            ? Loc.Get("Empty")
            : stats.TotalItemCount == 1 ? Loc.Get("OneItem") : Loc.Get("ItemsCount", stats.TotalItemCount);

        if (stats.SessionHitCount > 0)
        {
            CacheSessionSummaryText.Text = Loc.Get("ReusedAssets", stats.SessionHitCount);
        }
        else if (stats.TotalItemCount == 0)
        {
            CacheSessionSummaryText.Text = Loc.Get("NoCachedAssetsStoredYet");
        }
        else if (limitBytes > 0)
        {
            CacheSessionSummaryText.Text = Loc.Get("OldestItemsAreRemovedAutomaticallyWhenFull");
        }
        else
        {
            CacheSessionSummaryText.Text = Loc.Get("CachedItemsExpireAutomaticallyOverTime");
        }
    }

    private void UpdateClearCacheButtonState()
    {
        if (_isClearingCache)
        {
            ClearCacheButton.IsEnabled = false;
            return;
        }

        var selectedNonEmpty = _cacheCategoryItems
            .Where(static item => item.IsSelected && (item.TotalBytes > 0 || item.ItemCount > 0))
            .ToList();
        var allNonEmpty = _cacheCategoryItems
            .Where(static item => item.TotalBytes > 0 || item.ItemCount > 0)
            .ToList();
        var allSelected = _cacheCategoryItems.All(static item => item.IsSelected);

        ClearCacheButton.Content = allSelected || selectedNonEmpty.Count == allNonEmpty.Count
            ? Loc.Get("ClearCache")
            : Loc.Get("ClearSelected");
        ClearCacheButton.IsEnabled = selectedNonEmpty.Count > 0;
    }

    private void UpdateCacheStatusMessage()
    {
        if (!string.IsNullOrWhiteSpace(_cacheActionFeedback))
        {
            SetCacheStatus(_cacheActionFeedback, _cacheActionFeedbackIsWarning);
            return;
        }

        if (EnableCacheCheckBox.IsChecked != true)
        {
            SetCacheStatus(
                Loc.Get("DiskCachingIsTurnedOffExistingCached"),
                isWarning: false);
            return;
        }

        SetCacheStatus(
            Loc.Get("PlaybackHistoryAccountsAndLyricTimingOffsets"),
            isWarning: false);
    }

    private void SetCacheStatus(string message, bool isWarning)
    {
        CacheStatusText.Text = message;
        CacheStatusText.Foreground = isWarning
            ? System.Windows.Media.Brushes.DarkRed
            : System.Windows.Media.Brushes.DimGray;
        CacheStatusIcon.Source = isWarning
            ? IconImageSource.LoadSiteImage("Resources/Images/WarningIcon.png")
            : IconImageSource.LoadBestFitFrame("Resources/Images/info.ico", 16);
    }

    private sealed class CacheCategoryDisplayItem : INotifyPropertyChanged
    {
        private bool _isSelected = true;
        private int _itemCount;
        private long _totalBytes;

        public CacheCategoryDisplayItem(AssetCacheCategory category, string displayName)
        {
            Category = category;
            DisplayName = displayName;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public AssetCacheCategory Category { get; }

        public string DisplayName { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value)
                {
                    return;
                }

                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }

        public int ItemCount => _itemCount;

        public long TotalBytes => _totalBytes;

        public string CountText =>
            _itemCount > 0
                ? _itemCount == 1 ? Loc.Get("OneItem") : Loc.Get("ItemsCount", _itemCount)
                : _totalBytes > 0
                    ? Loc.Get("Cached")
                    : Loc.Get("Empty");

        public string SizeText => AssetCacheService.FormatByteSize(_totalBytes);

        public void Update(int itemCount, long totalBytes)
        {
            _itemCount = itemCount;
            _totalBytes = totalBytes;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ItemCount)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TotalBytes)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CountText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SizeText)));
        }
    }

    internal static bool IsNewerRelease(string latestTag, string currentVersion)
    {
        if (!TryReleaseVersion(latestTag, out var latest, out var latestIsPrerelease)
            || !TryReleaseVersion(currentVersion, out var current, out var currentIsPrerelease))
        {
            return false;
        }

        var versionCompare = latest.CompareTo(current);
        return versionCompare > 0 || (versionCompare == 0 && currentIsPrerelease && !latestIsPrerelease);
    }

    private static bool TryReleaseVersion(string value, out Version version, out bool isPrerelease)
    {
        version = new Version(0, 0, 0, 0);
        isPrerelease = false;
        value = value.Trim().TrimStart('v', 'V');

        var suffixIndex = value.IndexOf('-');
        if (suffixIndex >= 0)
        {
            isPrerelease = true;
            value = value[..suffixIndex];
        }

        if (!Version.TryParse(value, out var parsed))
        {
            return false;
        }

        version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0), Math.Max(parsed.Revision, 0));
        return true;
    }
}
