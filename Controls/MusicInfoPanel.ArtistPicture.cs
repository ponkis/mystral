using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mystral.Models;

namespace Mystral.Controls;

/// <summary>
/// Artist-tab hero while the selected artist's photo loads: the previous artist
/// picture stays, grayed and dimmed under the busy wheel, then fades to the new
/// photo (or swaps in a warning/error icon briefly before settling to the initials
/// tile when the lookup times out or fails).
/// </summary>
public partial class MusicInfoPanel
{
    private const int ArtistPictureVeilFadeInMilliseconds = 160;
    private const int ArtistPictureVeilFadeOutMilliseconds = 340;
    private const int ArtistPictureFailureHoldMilliseconds = 1350;

    /// <summary>
    /// Same delay as the cover veil: a photo that arrives sooner simply replaces
    /// the previous picture without graying it first.
    /// </summary>
    private static readonly TimeSpan ArtistPictureVeilDelay = TimeSpan.FromMilliseconds(450);

    private BitmapSource? _lastArtistPicture;
    private string _lastArtistPictureArtistId = string.Empty;
    private string _lastArtistPictureArtistName = string.Empty;
    private DispatcherTimer? _artistPictureSpinnerTimer;
    private DispatcherTimer? _artistPictureFailureHoldTimer;
    private bool _isArtistPictureLoading;
    private bool _isArtistPictureVeilShown;
    private bool _isArtistPictureFailureHolding;
    private LoadingStatusIcon _pendingArtistPictureFailureIcon = LoadingStatusIcon.None;
    private readonly System.Diagnostics.Stopwatch _artistPictureLoadingClock = new();
    private int _artistPictureSpinnerFrame;
    private int _artistPictureVeilEpoch;

    /// <summary>
    /// True while a lookup that can still produce the selected artist's photo is
    /// running or about to start: the track match, the artist details, or the photo.
    /// </summary>
    private bool IsArtistPicturePending(MusicBrainzArtistCredit? credit)
    {
        if (!_isActive)
        {
            return false;
        }

        if (_trackInfo is null)
        {
            return _trackLookupInFlightKey.Length > 0
                || (_trackLookupCompletedKey.Length == 0 && _trackLookupFailure is null);
        }

        if (credit is null || string.IsNullOrWhiteSpace(credit.ArtistId))
        {
            return false;
        }

        if (_artistCache.TryGetValue(credit.ArtistId, out var info))
        {
            return HasArtistPhotoSource(info) && IsArtistPhotoRetryDue(credit.ArtistId);
        }

        return !_artistLookupErrors.ContainsKey(credit.ArtistId);
    }

    private string ArtistIdForPhoto(ArtistHeroPhoto photo)
    {
        foreach (var (artistId, cached) in _artistPhotoCache)
        {
            if (ReferenceEquals(cached, photo))
            {
                _lastArtistPictureArtistName = _artistCache.TryGetValue(artistId, out var info)
                    ? info.Name
                    : string.Empty;
                return artistId;
            }
        }

        _lastArtistPictureArtistName = string.Empty;
        return string.Empty;
    }

    /// <summary>
    /// True when the selected artist (or, before the track is matched, the
    /// player's artist text) is the one whose picture the hero already shows.
    /// </summary>
    private bool IsSameArtistAsLastPicture(MusicBrainzArtistCredit? credit)
    {
        if (_lastArtistPicture is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(credit?.ArtistId))
        {
            return string.Equals(credit.ArtistId, _lastArtistPictureArtistId, StringComparison.OrdinalIgnoreCase);
        }

        var name = _lastArtistPictureArtistName.Trim();
        return name.Length > 0
            && _snapshot.Artist.Contains(name, StringComparison.CurrentCultureIgnoreCase);
    }

    private void ShowHeldArtistPicture()
    {
        ArtistIdentityPanel.Visibility = Visibility.Collapsed;
        HeroArtLoadingHost.Visibility = Visibility.Collapsed;
        HeroArtworkPlaceholder.Visibility = Visibility.Collapsed;
        HeroArtworkImage.Visibility = Visibility.Visible;
        HeroArtVideoImage.Visibility = Visibility.Collapsed;
        HeroArtFrozenFrameImage.Visibility = Visibility.Collapsed;
        HeroArtworkImage.Source = _lastArtistPicture;
    }

    private void SetArtistPictureLoading(bool isLoading)
    {
        if (!isLoading)
        {
            var failureIcon = _pendingArtistPictureFailureIcon;
            _pendingArtistPictureFailureIcon = LoadingStatusIcon.None;

            // Nothing more is coming; the initials tile is now what the hero shows.
            _lastArtistPicture = null;
            _lastArtistPictureArtistId = string.Empty;
            _lastArtistPictureArtistName = string.Empty;

            if (_isArtistPictureVeilShown
                && failureIcon != LoadingStatusIcon.None
                && LoadingVeilAssets.GetStatusIcon(failureIcon) is { } statusIcon)
            {
                HoldArtistPictureVeilFailure(statusIcon);
                return;
            }

            if (_isArtistPictureFailureHolding)
            {
                return;
            }

            HideArtistPictureLoading(immediately: false);
            return;
        }

        _pendingArtistPictureFailureIcon = LoadingStatusIcon.None;
        if (_isArtistPictureFailureHolding)
        {
            StopArtistPictureFailureHold();
            CollapseArtistPictureVeil();
        }

        if (_isArtistPictureLoading)
        {
            return;
        }

        _isArtistPictureLoading = true;
        _isArtistPictureVeilShown = false;
        _artistPictureVeilEpoch++;
        _artistPictureLoadingClock.Restart();
        if (_artistPictureSpinnerTimer is null)
        {
            _artistPictureSpinnerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
            _artistPictureSpinnerTimer.Tick += (_, _) => OnArtistPictureLoadingTick();
        }

        _artistPictureSpinnerTimer.Start();
    }

    private void OnArtistPictureLoadingTick()
    {
        if (!_isArtistPictureLoading)
        {
            _artistPictureSpinnerTimer?.Stop();
            return;
        }

        if (_isArtistPictureVeilShown)
        {
            AdvanceArtistPictureSpinner();
        }
        else if (_artistPictureLoadingClock.Elapsed >= ArtistPictureVeilDelay)
        {
            ShowArtistPictureVeil();
        }
    }

    private void ShowArtistPictureVeil()
    {
        StopArtistPictureFailureHold();
        _isArtistPictureVeilShown = true;
        var frames = LoadingVeilAssets.BusyWheelFrames;
        ArtistPictureLoadingImage.Source = LoadingVeilAssets.CreateGrayscale(_lastArtistPicture);
        ArtistPictureLoadingSpinner.Stretch = Stretch.Uniform;
        RenderOptions.SetBitmapScalingMode(ArtistPictureLoadingSpinner, BitmapScalingMode.HighQuality);
        ArtistPictureLoadingSpinner.Source = frames.Count > 0
            ? frames[_artistPictureSpinnerFrame % frames.Count]
            : null;
        ArtistPictureLoadingVeil.Visibility = Visibility.Visible;
        ArtistPictureLoadingVeil.BeginAnimation(OpacityProperty, new DoubleAnimation
        {
            To = 1,
            Duration = TimeSpan.FromMilliseconds(ArtistPictureVeilFadeInMilliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        }, HandoffBehavior.SnapshotAndReplace);
    }

    private void HoldArtistPictureVeilFailure(ImageSource statusIcon)
    {
        StopArtistPictureFailureHold();
        _isArtistPictureLoading = false;
        _artistPictureSpinnerTimer?.Stop();
        _isArtistPictureFailureHolding = true;
        var epoch = ++_artistPictureVeilEpoch;

        ArtistPictureLoadingSpinner.Stretch = Stretch.None;
        RenderOptions.SetBitmapScalingMode(ArtistPictureLoadingSpinner, BitmapScalingMode.NearestNeighbor);
        ArtistPictureLoadingSpinner.Source = statusIcon;
        ArtistPictureLoadingVeil.Visibility = Visibility.Visible;
        ArtistPictureLoadingVeil.BeginAnimation(OpacityProperty, null);
        ArtistPictureLoadingVeil.Opacity = 1;

        _artistPictureFailureHoldTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(ArtistPictureFailureHoldMilliseconds)
        };
        _artistPictureFailureHoldTimer.Tick += (_, _) =>
        {
            StopArtistPictureFailureHold();
            if (epoch == _artistPictureVeilEpoch && _isArtistPictureVeilShown)
            {
                HideArtistPictureLoading(immediately: false);
            }
        };
        _artistPictureFailureHoldTimer.Start();
    }

    private void StopArtistPictureFailureHold()
    {
        _isArtistPictureFailureHolding = false;
        if (_artistPictureFailureHoldTimer is not null)
        {
            _artistPictureFailureHoldTimer.Stop();
            _artistPictureFailureHoldTimer = null;
        }
    }

    private void HideArtistPictureLoading(bool immediately)
    {
        StopArtistPictureFailureHold();
        _pendingArtistPictureFailureIcon = LoadingStatusIcon.None;
        if (!_isArtistPictureLoading && ArtistPictureLoadingVeil.Visibility != Visibility.Visible)
        {
            return;
        }

        _isArtistPictureLoading = false;
        _isArtistPictureVeilShown = false;
        _artistPictureSpinnerTimer?.Stop();
        var epoch = ++_artistPictureVeilEpoch;
        if (immediately)
        {
            CollapseArtistPictureVeil();
            return;
        }

        var fade = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(ArtistPictureVeilFadeOutMilliseconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        fade.Completed += (_, _) =>
        {
            if (epoch == _artistPictureVeilEpoch)
            {
                CollapseArtistPictureVeil();
            }
        };
        ArtistPictureLoadingVeil.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void CollapseArtistPictureVeil()
    {
        StopArtistPictureFailureHold();
        _isArtistPictureVeilShown = false;
        ArtistPictureLoadingVeil.BeginAnimation(OpacityProperty, null);
        ArtistPictureLoadingVeil.Opacity = 0;
        ArtistPictureLoadingVeil.Visibility = Visibility.Collapsed;
        ArtistPictureLoadingImage.Source = null;
        ArtistPictureLoadingSpinner.Stretch = Stretch.Uniform;
        RenderOptions.SetBitmapScalingMode(ArtistPictureLoadingSpinner, BitmapScalingMode.HighQuality);
        ArtistPictureLoadingSpinner.Source = null;
    }

    private void AdvanceArtistPictureSpinner()
    {
        var frames = LoadingVeilAssets.BusyWheelFrames;
        if (!_isArtistPictureLoading || frames.Count == 0)
        {
            _artistPictureSpinnerTimer?.Stop();
            return;
        }

        _artistPictureSpinnerFrame = (_artistPictureSpinnerFrame + 1) % frames.Count;
        ArtistPictureLoadingSpinner.Source = frames[_artistPictureSpinnerFrame];
    }
}
