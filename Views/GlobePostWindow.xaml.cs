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
    private static readonly Brush SendingStatusBrush = new SolidColorBrush(Color.FromRgb(85, 85, 85));

    private readonly GlobeConnectionService _globeConnectionService;
    private readonly MusicBrainzService? _musicBrainzService;
    private readonly string _trackTitle;
    private readonly string _trackArtist;
    private readonly string _trackAlbum;
    private readonly TimeSpan _trackDuration;
    private readonly BitmapSource? _coverSource;
    private readonly int _maxCaptionLength;
    private readonly CancellationTokenSource _dialogCancellation = new();
    private readonly Task<string> _musicBrainzUrlTask;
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
        _maxCaptionLength = profile is { PostMaxLength: > 0 }
            ? profile.PostMaxLength
            : GlobeSongPostRequest.DefaultMaximumCaptionLength;

        Icon = IconImageSource.LoadBestFitFrame("Resources/globe.ico", 16);
        DialogIcon.Source = IconImageSource.LoadBestFitFrame("Resources/globe.ico", 32);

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
            ? $"Posting as {profile.DisplayUsername}"
            : "Posting to your globe profile";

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
        UpdateCaptionUi();

        _musicBrainzUrlTask = ResolveMusicBrainzRecordingUrlAsync(_dialogCancellation.Token);
        ContentRendered += (_, _) => CaptionTextBox.Focus();
    }

    internal GlobeSongPostResult? Result { get; private set; }

    private void CaptionTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateCaptionUi();
        if (!_isPosting && !_linkRevoked && StatusText.Visibility == Visibility.Visible)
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

    private async Task SubmitPostAsync()
    {
        if (_isPosting || _linkRevoked)
        {
            return;
        }

        var normalizedLength = GetNormalizedLength(CaptionTextBox.Text);
        if (normalizedLength > _maxCaptionLength)
        {
            ShowError($"Your message can be {_maxCaptionLength} characters at most.");
            return;
        }

        var caption = GlobeSongPostRequest.NormalizeCaption(CaptionTextBox.Text);
        var visibility = GetSelectedVisibility();
        var coverBytes = EncodeCoverBytes(_coverSource);

        SetPostingState(true);
        try
        {
            var trackUrl = await TryAwaitMusicBrainzUrlAsync();
            var request = new GlobeSongPostRequest(
                track: _trackTitle,
                artist: _trackArtist,
                album: _trackAlbum,
                text: caption,
                visibility: visibility,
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
                ? "Your globe account is no longer linked."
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
                ? "globe couldn't post this track right now. Please try again."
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
        VisibilityComboBox.IsEnabled = !isPosting && !_linkRevoked;
        CancelButton.IsEnabled = !isPosting;
        PostProgressBar.Visibility = isPosting ? Visibility.Visible : Visibility.Collapsed;
        if (isPosting)
        {
            StatusText.Foreground = SendingStatusBrush;
            StatusText.Text = "Posting to globe...";
            StatusText.Visibility = Visibility.Visible;
        }

        UpdatePostButtonEnabled();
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
        CharacterCountText.Text = $"{length} / {_maxCaptionLength}";
        CharacterCountText.Foreground = length > _maxCaptionLength ? ErrorBrush : DefaultCountBrush;
        UpdatePostButtonEnabled();
    }

    private void UpdatePostButtonEnabled()
    {
        var length = GetNormalizedLength(CaptionTextBox.Text ?? string.Empty);
        PostButton.IsEnabled = !_isPosting && !_linkRevoked && length <= _maxCaptionLength;
    }

    private GlobePostVisibility GetSelectedVisibility()
    {
        var tag = (VisibilityComboBox.SelectedItem as ComboBoxItem)?.Tag as string;
        return tag switch
        {
            "friends" => GlobePostVisibility.Friends,
            "private" => GlobePostVisibility.Private,
            _ => GlobePostVisibility.Public
        };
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
