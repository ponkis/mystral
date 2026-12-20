using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public sealed partial class GlobePostWindow : Window
{
    private const int MaxCoverEdgePixels = 600;
    private static readonly TimeSpan MusicBrainzResolveWait = TimeSpan.FromMilliseconds(2500);
    private static readonly Brush DefaultCountBrush = new SolidColorBrush(Color.FromRgb(85, 85, 85));
    private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(180, 35, 24));
    private static readonly Brush MutedStatusBrush = new SolidColorBrush(Color.FromRgb(85, 85, 85));

    private readonly GlobeConnectionService _globeConnectionService;
    private readonly MusicBrainzService? _musicBrainzService;
    private readonly string _trackTitle;
    private readonly string _trackArtist;
    private readonly string _trackAlbum;
    private readonly TimeSpan _trackDuration;
    private readonly BitmapSource? _coverSource;
    private readonly CancellationTokenSource _dialogCancellation = new();
    private readonly Task<string> _musicBrainzUrlTask;
    private GlobeSongPostConfig? _config;
    private bool _isLoadingConfig;
    private bool _isPosting;
    private bool _linkRevoked;

    internal GlobePostWindow(
        Window owner,
        MediaSnapshot snapshot,
        GlobeConnectionService globeConnectionService,
        MusicBrainzService? musicBrainzService = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(globeConnectionService);

        InitializeComponent();

        _globeConnectionService = globeConnectionService;
        _musicBrainzService = musicBrainzService;

        var normalized = AppleMusicMediaMetadata.NormalizeLyricsLookup(snapshot);
        _trackTitle = string.IsNullOrWhiteSpace(normalized.Title) ? "Unknown track" : normalized.Title.Trim();
        _trackArtist = string.IsNullOrWhiteSpace(normalized.Artist) ? "Unknown artist" : normalized.Artist.Trim();
        _trackAlbum = string.IsNullOrWhiteSpace(normalized.Album) ? string.Empty : normalized.Album.Trim();
        _trackDuration = normalized.Duration;
        _coverSource = normalized.CoverArt;

        var profile = _globeConnectionService.State.Profile;

        Icon = IconImageSource.LoadBestFitFrame("Resources/globe.ico", 16);
        DialogIcon.Source = IconImageSource.LoadBestFitFrame("Resources/globe.ico", 48);

        if (owner is not null && owner.IsVisible)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        AccountText.Text = profile is not null && !string.IsNullOrWhiteSpace(profile.DisplayUsername)
            ? Loc.Get("PostingAs", profile.DisplayUsername)
            : Loc.Get("PostingToYourGlobeProfile");

        TrackTitleText.Text = _trackTitle;
        TrackTitleText.ToolTip = _trackTitle;
        TrackArtistText.Text = _trackArtist;
        TrackArtistText.ToolTip = _trackArtist;
        if (string.IsNullOrWhiteSpace(_trackAlbum))
        {
            TrackAlbumText.Visibility = Visibility.Collapsed;
        }
        else
        {
            TrackAlbumText.Text = _trackAlbum;
            TrackAlbumText.ToolTip = _trackAlbum;
        }

        TrackArtworkImage.Source = _coverSource ?? LoadFallbackArtwork();

        if (profile?.SongPostConfig is { } cachedConfig)
        {
            ApplySongPostConfig(cachedConfig);
        }
        else
        {
            _isLoadingConfig = true;
            VisibilityComboBox.IsEnabled = false;
            ShowMutedStatus(Loc.Get("LoadingOptions"));
            UpdateCaptionUi();
        }

        _musicBrainzUrlTask = ResolveMusicBrainzRecordingUrlAsync(_dialogCancellation.Token);
        Loaded += (_, _) => _ = RefreshSongPostConfigAsync(_dialogCancellation.Token);
        ContentRendered += (_, _) => CaptionTextBox.Focus();
    }

    internal GlobeSongPostResult? Result { get; private set; }

    private void CaptionTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateCaptionUi();
        if (!_isPosting
            && !_linkRevoked
            && !_isLoadingConfig
            && (_config?.CanPost ?? true)
            && StatusText.Visibility == Visibility.Visible)
        {
            StatusText.Visibility = Visibility.Collapsed;
        }
    }

    private void CaptionTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            if (PostButton.IsEnabled)
            {
                _ = SubmitPostAsync();
            }
        }
    }

    private void PostButton_Click(object sender, RoutedEventArgs e)
    {
        _ = SubmitPostAsync();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isPosting)
        {
            Close();
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_isPosting)
        {
            e.Cancel = true;
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _dialogCancellation.Cancel();
        _dialogCancellation.Dispose();
    }

    private async Task RefreshSongPostConfigAsync(CancellationToken cancellationToken)
    {
        try
        {
            var freshConfig = await _globeConnectionService.GetSongPostConfigAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _isLoadingConfig = false;
            ApplySongPostConfig(freshConfig);
            if (freshConfig.CanPost && !_isPosting && StatusText.Foreground == MutedStatusBrush)
            {
                StatusText.Visibility = Visibility.Collapsed;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (GlobeAuthenticationException ex)
        {
            _isLoadingConfig = false;
            _linkRevoked = true;
            VisibilityComboBox.IsEnabled = false;
            ShowError(string.IsNullOrWhiteSpace(ex.Message)
                ? Loc.Get("YourGlobeAccountIsNoLongerLinked")
                : ex.Message);
            UpdatePostButtonEnabled();
        }
        catch (GlobeNotLinkedException ex)
        {
            _isLoadingConfig = false;
            _linkRevoked = true;
            VisibilityComboBox.IsEnabled = false;
            ShowError(ex.Message);
            UpdatePostButtonEnabled();
        }
        catch (Exception ex)
        {
            _isLoadingConfig = false;
            if (_config is null)
            {
                VisibilityComboBox.IsEnabled = false;
                ShowError(string.IsNullOrWhiteSpace(ex.Message)
                    ? Loc.Get("GlobeCouldntLoadPostingOptionsRight")
                    : ex.Message);
            }

            UpdatePostButtonEnabled();
        }
    }

    private void ApplySongPostConfig(GlobeSongPostConfig config)
    {
        var previousSelection = (VisibilityComboBox.SelectedItem as GlobePostVisibilityOption)?.Value;
        _config = config;

        VisibilityComboBox.ItemsSource = config.Visibilities;
        var selected = config.Visibilities.FirstOrDefault(option =>
                !string.IsNullOrWhiteSpace(previousSelection)
                && string.Equals(option.Value, previousSelection, StringComparison.OrdinalIgnoreCase))
            ?? config.Visibilities.FirstOrDefault(option =>
                string.Equals(option.Value, config.DefaultVisibility, StringComparison.OrdinalIgnoreCase))
            ?? config.Visibilities.FirstOrDefault();
        VisibilityComboBox.SelectedItem = selected;
        VisibilityComboBox.IsEnabled = !_isPosting && !_linkRevoked && config.CanPost && config.Visibilities.Count > 0;

        if (!config.CanPost)
        {
            ShowError(GlobeApiClient.FriendlyRestrictionMessage(config.RestrictionCode));
        }

        UpdateCaptionUi();
    }

    private async Task SubmitPostAsync()
    {
        if (_isPosting || _linkRevoked || _config is not { CanPost: true } config)
        {
            return;
        }

        var normalizedLength = GetNormalizedLength(CaptionTextBox.Text);
        if (normalizedLength > config.MaxLength)
        {
            ShowError(Loc.Get("YourMessageCanBeCharactersAtMost", config.MaxLength));
            return;
        }

        var visibility = (VisibilityComboBox.SelectedItem as GlobePostVisibilityOption)?.Value;
        if (string.IsNullOrWhiteSpace(visibility))
        {
            ShowError(Loc.Get("ChooseAPrivacySettingAndTryAgain"));
            return;
        }

        var caption = GlobeSongPostRequest.NormalizeCaption(CaptionTextBox.Text);
        var coverBytes = EncodeCoverBytes(_coverSource);

        SetPostingState(true);
        try
        {
            var trackUrl = await TryAwaitMusicBrainzUrlAsync();
            var request = new GlobeSongPostRequest(
                track: _trackTitle,
                artist: _trackArtist,
                visibility: visibility,
                album: _trackAlbum,
                text: caption,
                trackUrl: trackUrl,
                cover: coverBytes);

            Result = await _globeConnectionService.CreateSongPostAsync(request, CancellationToken.None);
            _isPosting = false;
            DialogResult = true;
            Close();
        }
        catch (GlobeAuthenticationException ex)
        {
            _linkRevoked = true;
            SetPostingState(false);
            ShowError(string.IsNullOrWhiteSpace(ex.Message)
                ? Loc.Get("YourGlobeAccountIsNoLongerLinked")
                : ex.Message);
            UpdatePostButtonEnabled();
        }
        catch (GlobeNotLinkedException ex)
        {
            _linkRevoked = true;
            SetPostingState(false);
            ShowError(ex.Message);
            UpdatePostButtonEnabled();
        }
        catch (Exception ex)
        {
            SetPostingState(false);
            ShowError(string.IsNullOrWhiteSpace(ex.Message)
                ? Loc.Get("GlobeCouldntPostThisTrackRight")
                : ex.Message);
        }
    }

    private async Task<string> ResolveMusicBrainzRecordingUrlAsync(CancellationToken cancellationToken)
    {
        if (_musicBrainzService is null
            || string.IsNullOrWhiteSpace(_trackTitle)
            || string.Equals(_trackArtist, "Unknown artist", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        try
        {
            var trackInfo = await _musicBrainzService.FetchTrackInfoAsync(
                _trackTitle,
                _trackArtist,
                _trackAlbum,
                _trackDuration,
                cancellationToken).ConfigureAwait(false);
            return trackInfo is null
                ? string.Empty
                : MusicBrainzService.BuildRecordingUrl(trackInfo.RecordingId);
        }
        catch
        {
            return string.Empty;
        }
    }

    private async Task<string> TryAwaitMusicBrainzUrlAsync()
    {
        try
        {
            if (_musicBrainzUrlTask.IsCompleted)
            {
                return await _musicBrainzUrlTask;
            }

            var completed = await Task.WhenAny(_musicBrainzUrlTask, Task.Delay(MusicBrainzResolveWait));
            if (ReferenceEquals(completed, _musicBrainzUrlTask))
            {
                return await _musicBrainzUrlTask;
            }
        }
        catch
        {
        }

        return string.Empty;
    }

    private void SetPostingState(bool isPosting)
    {
        _isPosting = isPosting;
        CaptionTextBox.IsReadOnly = isPosting;
        VisibilityComboBox.IsEnabled = !isPosting
            && !_linkRevoked
            && _config is { CanPost: true, Visibilities.Count: > 0 };
        CancelButton.IsEnabled = !isPosting;
        PostProgressBar.Visibility = isPosting ? Visibility.Visible : Visibility.Collapsed;
        if (isPosting)
        {
            ShowMutedStatus(Loc.Get("PostingToGlobe"));
        }

        UpdatePostButtonEnabled();
    }

    private void ShowMutedStatus(string message)
    {
        StatusText.Foreground = MutedStatusBrush;
        StatusText.Text = message;
        StatusText.Visibility = Visibility.Visible;
    }

    private void ShowError(string message)
    {
        StatusText.Foreground = ErrorBrush;
        StatusText.Text = message;
        StatusText.Visibility = Visibility.Visible;
    }

    private void UpdateCaptionUi()
    {
        var text = CaptionTextBox.Text ?? string.Empty;
        CaptionPlaceholderText.Visibility = text.Length == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        var length = GetNormalizedLength(text);
        if (_config is { MaxLength: > 0 } config)
        {
            CharacterCountText.Text = $"{length} / {config.MaxLength}";
            CharacterCountText.Foreground = length > config.MaxLength ? ErrorBrush : DefaultCountBrush;
        }
        else
        {
            CharacterCountText.Text = string.Empty;
        }

        UpdatePostButtonEnabled();
    }

    private void UpdatePostButtonEnabled()
    {
        var length = GetNormalizedLength(CaptionTextBox.Text ?? string.Empty);
        PostButton.IsEnabled = !_isPosting
            && !_linkRevoked
            && !_isLoadingConfig
            && _config is { CanPost: true } config
            && VisibilityComboBox.SelectedItem is GlobePostVisibilityOption
            && length <= config.MaxLength;
    }

    private static int GetNormalizedLength(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Length;
    }

    private static byte[]? EncodeCoverBytes(BitmapSource? source)
    {
        if (source is null || source.PixelWidth <= 0 || source.PixelHeight <= 0)
        {
            return null;
        }

        try
        {
            BitmapSource target = source;
            var longestEdge = Math.Max(source.PixelWidth, source.PixelHeight);
            if (longestEdge > MaxCoverEdgePixels)
            {
                var scale = MaxCoverEdgePixels / (double)longestEdge;
                target = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            }

            var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource LoadFallbackArtwork()
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri("pack://siteoforigin:,,,/Resources/Images/unknown.png", UriKind.Absolute);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
