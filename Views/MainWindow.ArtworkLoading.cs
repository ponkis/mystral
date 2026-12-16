using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

/// <summary>
/// Track-change artwork loading: until the incoming cover is known
/// (<see cref="ArtworkLoadingPolicy"/>), every artwork surface keeps the outgoing
/// cover, grayed and dimmed under the busy wheel, then cross-fades to the new one.
/// A track with no cover ends on the bundled placeholder image, which the
/// surfaces show whenever the displayed cover is null.
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// A quick resolve never flashes the veil; until then the outgoing cover
    /// simply stays. Longer than <see cref="ArtworkLoadingPolicy.ThumbnailStableTime"/>.
    /// </summary>
    private static readonly TimeSpan CoverLoadingVeilDelay = TimeSpan.FromMilliseconds(450);
    private const int CoverLoadingVeilFadeInMilliseconds = 160;
    private const int CoverLoadingVeilFadeOutMilliseconds = 340;
    private const int CoverLoadingFailureHoldMilliseconds = 1350;

    private readonly Stopwatch _coverLoadingClock = new();
    private readonly Stopwatch _incomingCoverClock = new();
    private string _incomingCoverFingerprint = string.Empty;
    private DispatcherTimer? _coverLoadingTimer;
    private DispatcherTimer? _coverLoadingFailureHoldTimer;
    private BitmapImage? _displayedCoverArt;
    private string _displayedCoverFingerprint = string.Empty;
    private string _displayedSessionCoverFingerprint = string.Empty;
    private string _displayedCoverTrackKey = string.Empty;
    private string _displayedCoverAlbumKey = string.Empty;
    private bool _isCoverArtLoading;
    private bool _coverLoadingWantsVeil;
    private bool _isCoverLoadingVeilShown;
    private bool _isCoverLoadingFailureHolding;
    private string _coverLoadingTrackKey = string.Empty;
    private MediaSnapshot? _pendingCoverSnapshot;
    private ImageSource? _coverLoadingVeilImage;
    private int _coverLoadingSpinnerFrame;
    private int _coverLoadingVeilEpoch;

    private (FrameworkElement Root, Image Image, Image Spinner)[] CoverLoadingVeils =>
    [
        (ArtLoadingVeil, ArtLoadingVeilImage, ArtLoadingSpinner),
        (ExpandedArtLoadingVeil, ExpandedArtLoadingVeilImage, ExpandedArtLoadingSpinner),
        (LyricsHeaderArtLoadingVeil, LyricsHeaderArtLoadingVeilImage, LyricsHeaderArtLoadingSpinner),
        (FullscreenArtLoadingVeil, FullscreenArtLoadingVeilImage, FullscreenArtLoadingSpinner),
        (MusicInfoPanel.ArtworkLoadingVeil, MusicInfoPanel.ArtworkLoadingVeilImage, MusicInfoPanel.ArtworkLoadingSpinner)
    ];

    /// <summary>
    /// Returns the snapshot the window should present: the incoming one once its
    /// cover is accepted, otherwise the same metadata with the outgoing cover held.
    /// </summary>
    private MediaSnapshot ResolveDisplayedArtwork(MediaSnapshot snapshot)
    {
        if (!_incomingCoverClock.IsRunning
            || !string.Equals(snapshot.CoverArtFingerprint, _incomingCoverFingerprint, StringComparison.Ordinal))
        {
            _incomingCoverFingerprint = snapshot.CoverArtFingerprint;
            _incomingCoverClock.Restart();
        }

        var trackKey = CreateCoverTrackKey(snapshot);
        if (trackKey.Length == 0)
        {
            AcceptDisplayedCover(snapshot, trackKey);
            EndCoverLoading();
            return snapshot;
        }

        if (!_isCoverArtLoading && trackKey == _displayedCoverTrackKey)
        {
            // A thumbnail read can fail mid-track after a properties change; the
            // track's cover did not go away, so keep it instead of the placeholder.
            if (snapshot.CoverArt is null && _displayedCoverArt is not null)
            {
                return WithDisplayedCover(snapshot);
            }

            if (_isCoverLoadingFailureHolding
                && snapshot.CoverArt is not null
                && !string.Equals(snapshot.CoverArtFingerprint, _displayedCoverFingerprint, StringComparison.Ordinal))
            {
                // A late real cover arrived during the failure-icon hold: reveal it immediately.
                HideCoverLoadingVeils();
            }

            AcceptDisplayedCover(snapshot, trackKey);
            return snapshot;
        }

        if (!_isCoverArtLoading || trackKey != _coverLoadingTrackKey)
        {
            if (_isCoverLoadingFailureHolding)
            {
                StopCoverLoadingFailureHold();
                if (_isCoverLoadingVeilShown)
                {
                    HideCoverLoadingVeils();
                }
            }

            // Track changes arrive in pieces; each new key restarts the wait so a
            // provisional key cannot spend the newest track's settle time.
            _isCoverArtLoading = true;
            _coverLoadingTrackKey = trackKey;
            _coverLoadingClock.Restart();
            EnsureCoverLoadingTimer();
        }

        _coverLoadingWantsVeil = !IsSameAlbumAsDisplayed(snapshot);
        var decision = EvaluateIncomingCover(snapshot);
        if (decision.ShouldAccept)
        {
            AcceptDisplayedCover(snapshot, trackKey);
            EndCoverLoading(decision.FailureIcon);
            return snapshot;
        }

        _pendingCoverSnapshot = snapshot;
        if (_isCoverLoadingVeilShown && !_coverLoadingWantsVeil)
        {
            HideCoverLoadingVeils();
        }

        return WithDisplayedCover(snapshot);
    }

    private ArtworkLoadingDecision EvaluateIncomingCover(MediaSnapshot snapshot)
    {
        var isOnlineCover = snapshot.CoverArt is not null
            && !string.IsNullOrEmpty(snapshot.CoverArtFingerprint)
            && !string.Equals(snapshot.CoverArtFingerprint, snapshot.SessionCoverArtFingerprint, StringComparison.Ordinal);
        var stableFor = string.Equals(snapshot.CoverArtFingerprint, _incomingCoverFingerprint, StringComparison.Ordinal)
            ? _incomingCoverClock.Elapsed
            : TimeSpan.Zero;
        return ArtworkLoadingPolicy.Evaluate(
            _coverLoadingClock.Elapsed,
            snapshot.CoverArt is not null,
            snapshot.CoverArtFingerprint,
            isOnlineCover,
            stableFor,
            snapshot.IsCoverArtPending,
            _displayedCoverFingerprint,
            _displayedSessionCoverFingerprint,
            IsSameAlbumAsDisplayed(snapshot),
            snapshot.CoverArtFailureIcon);
    }

    private MediaSnapshot WithDisplayedCover(MediaSnapshot snapshot)
    {
        return snapshot with
        {
            CoverArt = _displayedCoverArt,
            CoverArtFingerprint = _displayedCoverFingerprint,
            SessionCoverArtFingerprint = _displayedSessionCoverFingerprint,
            IsCoverArtPending = false
        };
    }

    /// <summary>True while a track change still shows (or is about to show) the grayed outgoing cover.</summary>
    private bool IsCoverArtLoadingVeiled => _isCoverArtLoading && _coverLoadingWantsVeil;

    private void AcceptDisplayedCover(MediaSnapshot snapshot, string trackKey)
    {
        _displayedCoverArt = snapshot.CoverArt;
        _displayedCoverFingerprint = snapshot.CoverArtFingerprint;
        _displayedSessionCoverFingerprint = snapshot.SessionCoverArtFingerprint;
        _displayedCoverTrackKey = trackKey;
        _displayedCoverAlbumKey = CreateCoverAlbumKey(snapshot);
    }

    private bool IsSameAlbumAsDisplayed(MediaSnapshot snapshot)
    {
        var albumKey = CreateCoverAlbumKey(snapshot);
        return albumKey.Length > 0
            && string.Equals(albumKey, _displayedCoverAlbumKey, StringComparison.Ordinal);
    }

    private static string CreateCoverTrackKey(MediaSnapshot snapshot)
    {
        if (!snapshot.HasSession || string.IsNullOrWhiteSpace(snapshot.Title))
        {
            return string.Empty;
        }

        return $"{snapshot.SourceApp}|{snapshot.Title.Trim()}|{snapshot.Artist.Trim()}|{snapshot.Album.Trim()}";
    }

    private static string CreateCoverAlbumKey(MediaSnapshot snapshot)
    {
        if (!snapshot.HasSession
            || string.IsNullOrWhiteSpace(snapshot.Album)
            || string.IsNullOrWhiteSpace(snapshot.Artist))
        {
            return string.Empty;
        }

        return $"{snapshot.SourceApp}|{snapshot.Artist.Trim()}|{snapshot.Album.Trim()}"
            .ToUpperInvariant();
    }

    private void EnsureCoverLoadingTimer()
    {
        if (_coverLoadingTimer is null)
        {
            _coverLoadingTimer = new DispatcherTimer(DispatcherPriority.Normal)
            {
                Interval = TimeSpan.FromMilliseconds(65)
            };
            _coverLoadingTimer.Tick += (_, _) => OnCoverLoadingTick();
        }

        if (!_coverLoadingTimer.IsEnabled)
        {
            _coverLoadingTimer.Start();
        }
    }

    private void OnCoverLoadingTick()
    {
        if (!_isCoverArtLoading)
        {
            _coverLoadingTimer?.Stop();
            return;
        }

        if (_isCoverLoadingVeilShown)
        {
            AdvanceCoverLoadingSpinner();
        }
        else if (_coverLoadingWantsVeil && _coverLoadingClock.Elapsed >= CoverLoadingVeilDelay)
        {
            ShowCoverLoadingVeils();
        }

        var pending = _pendingCoverSnapshot;
        if (pending is null)
        {
            return;
        }

        var decision = EvaluateIncomingCover(pending);
        if (!decision.ShouldAccept)
        {
            return;
        }

        // The settle time ran out without a new snapshot: present the latest
        // incoming cover with the window's current metadata.
        AcceptDisplayedCover(pending, _coverLoadingTrackKey);
        EndCoverLoading(decision.FailureIcon);
        var presented = Snapshot with
        {
            CoverArt = pending.CoverArt,
            CoverArtFingerprint = pending.CoverArtFingerprint,
            SessionCoverArtFingerprint = pending.SessionCoverArtFingerprint,
            IsCoverArtPending = pending.IsCoverArtPending,
            OnlineCoverArtUrl = pending.OnlineCoverArtUrl,
            OnlineCoverArtResolved = pending.OnlineCoverArtResolved,
            CoverArtFailureIcon = pending.CoverArtFailureIcon
        };
        Snapshot = presented;
        ApplySnapshot(presented);
    }

    private void EndCoverLoading(LoadingStatusIcon failureIcon = LoadingStatusIcon.None)
    {
        _isCoverArtLoading = false;
        _coverLoadingWantsVeil = false;
        _coverLoadingTrackKey = string.Empty;
        _pendingCoverSnapshot = null;
        _coverLoadingClock.Reset();
        _coverLoadingTimer?.Stop();
        if (_isCoverLoadingVeilShown)
        {
            if (failureIcon != LoadingStatusIcon.None
                && LoadingVeilAssets.GetStatusIcon(failureIcon) is { } statusIcon)
            {
                HoldCoverLoadingVeilFailure(statusIcon);
            }
            else
            {
                HideCoverLoadingVeils();
            }
        }
    }

    private void StopCoverLoadingTimers()
    {
        _coverLoadingTimer?.Stop();
        StopCoverLoadingFailureHold();
    }

    private void StopCoverLoadingFailureHold()
    {
        _isCoverLoadingFailureHolding = false;
        if (_coverLoadingFailureHoldTimer is not null)
        {
            _coverLoadingFailureHoldTimer.Stop();
            _coverLoadingFailureHoldTimer = null;
        }
    }

    private void HoldCoverLoadingVeilFailure(ImageSource statusIcon)
    {
        StopCoverLoadingFailureHold();
        _isCoverLoadingFailureHolding = true;
        var epoch = ++_coverLoadingVeilEpoch;
        foreach (var (root, _, spinner) in CoverLoadingVeils)
        {
            spinner.Stretch = Stretch.None;
            RenderOptions.SetBitmapScalingMode(spinner, BitmapScalingMode.NearestNeighbor);
            spinner.Source = statusIcon;
            root.Visibility = Visibility.Visible;
            root.BeginAnimation(OpacityProperty, null);
            root.Opacity = 1;
        }

        _coverLoadingFailureHoldTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(CoverLoadingFailureHoldMilliseconds)
        };
        _coverLoadingFailureHoldTimer.Tick += (_, _) =>
        {
            StopCoverLoadingFailureHold();
            if (epoch == _coverLoadingVeilEpoch && _isCoverLoadingVeilShown)
            {
                HideCoverLoadingVeils();
            }
        };
        _coverLoadingFailureHoldTimer.Start();
    }

    private void ShowCoverLoadingVeils()
    {
        StopCoverLoadingFailureHold();
        _isCoverLoadingVeilShown = true;
        _coverLoadingVeilEpoch++;
        _coverLoadingVeilImage = CreateCoverLoadingImage(_displayedCoverArt);
        var spinnerFrame = _loadingIconFrames.Count > 0
            ? _loadingIconFrames[_coverLoadingSpinnerFrame % _loadingIconFrames.Count]
            : null;
        foreach (var (root, image, spinner) in CoverLoadingVeils)
        {
            image.Source = _coverLoadingVeilImage;
            spinner.Stretch = Stretch.Uniform;
            RenderOptions.SetBitmapScalingMode(spinner, BitmapScalingMode.HighQuality);
            spinner.Source = spinnerFrame;
            root.Visibility = Visibility.Visible;
            root.BeginAnimation(OpacityProperty, new DoubleAnimation
            {
                To = 1,
                Duration = TimeSpan.FromMilliseconds(CoverLoadingVeilFadeInMilliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            }, HandoffBehavior.SnapshotAndReplace);
        }

        RefreshArtworkBackdrops();
    }

    private void HideCoverLoadingVeils()
    {
        StopCoverLoadingFailureHold();
        _isCoverLoadingVeilShown = false;
        _coverLoadingVeilImage = null;
        var epoch = ++_coverLoadingVeilEpoch;
        foreach (var (root, image, spinner) in CoverLoadingVeils)
        {
            var fade = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(CoverLoadingVeilFadeOutMilliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            fade.Completed += (_, _) =>
            {
                if (epoch != _coverLoadingVeilEpoch)
                {
                    return;
                }

                root.BeginAnimation(OpacityProperty, null);
                root.Opacity = 0;
                root.Visibility = Visibility.Collapsed;
                image.Source = null;
                spinner.Stretch = Stretch.Uniform;
                RenderOptions.SetBitmapScalingMode(spinner, BitmapScalingMode.HighQuality);
                spinner.Source = null;
            };
            root.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
        }

        RefreshArtworkBackdrops();
    }

    private void AdvanceCoverLoadingSpinner()
    {
        if (_loadingIconFrames.Count == 0)
        {
            return;
        }

        _coverLoadingSpinnerFrame = (_coverLoadingSpinnerFrame + 1) % _loadingIconFrames.Count;
        var frame = _loadingIconFrames[_coverLoadingSpinnerFrame];
        foreach (var (_, _, spinner) in CoverLoadingVeils)
        {
            spinner.Source = frame;
        }
    }

    /// <summary>
    /// The outgoing cover in grayscale. With no outgoing cover the veil image stays
    /// empty, so the dimmed bundled placeholder beneath it shows through.
    /// </summary>
    private static ImageSource? CreateCoverLoadingImage(BitmapSource? cover)
    {
        return LoadingVeilAssets.CreateGrayscale(cover);
    }

    /// <summary>The blurred backdrops follow the veil: grayed while a track's cover loads.</summary>
    private ImageSource? GetArtworkBackdropSource(BitmapSource? cover)
    {
        return _isCoverLoadingVeilShown && _coverLoadingVeilImage is not null
            ? _coverLoadingVeilImage
            : cover;
    }

    private void RefreshArtworkBackdrops()
    {
        var source = GetArtworkBackdropSource(Snapshot.CoverArt);
        SetImageSourceIfChanged(BlurredArtImage, source);
        SetImageSourceIfChanged(LyricsArtImage, source);
        SetImageSourceIfChanged(MusicInfoLyricsBackdropImage, source);
        SetImageSourceIfChanged(FullscreenBlurredArtImage, source);
    }
}
