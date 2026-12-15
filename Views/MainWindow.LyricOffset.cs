using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class MainWindow
{
    private readonly LyricOffsetStore _lyricOffsetStore = new();
    private TimeSpan _currentLyricOffset = TimeSpan.Zero;
    private TimeSpan _lastAppliedDefaultLyricOffset = TimeSpan.Zero;
    private bool _wasLyricOffsetEnabled;

    private bool IsLyricOffsetFeatureEnabled =>
        _settingsService.Settings.Behavior.ShowLyricOffsetOverlay;

    private TimeSpan DefaultLyricOffset =>
        LyricOffsetStore.NormalizeOffset(
            TimeSpan.FromSeconds(_settingsService.Settings.Behavior.DefaultLyricOffsetSeconds));

    private TimeSpan ActiveLyricOffset =>
        LyricOffsetStore.NormalizeOffset(
            DefaultLyricOffset + (IsLyricOffsetFeatureEnabled ? _currentLyricOffset : TimeSpan.Zero));

    private void InitializeLyricOffsetOverlays()
    {
        _wasLyricOffsetEnabled = IsLyricOffsetFeatureEnabled;
        _lastAppliedDefaultLyricOffset = DefaultLyricOffset;
        foreach (var overlay in GetLyricOffsetOverlays())
        {
            overlay.StepRequested += LyricOffsetOverlay_StepRequested;
            overlay.OffsetEntered += LyricOffsetOverlay_OffsetEntered;
            overlay.EditingStateChanged += LyricOffsetOverlay_EditingStateChanged;
        }

        SyncLyricOffsetOverlays();
    }

    private IEnumerable<LyricOffsetOverlay> GetLyricOffsetOverlays()
    {
        yield return LyricsOffsetOverlay;
        yield return MusicInfoLyricsOffsetOverlay;
        yield return FullscreenLyricsOffsetOverlay;
    }

    private void LoadLyricOffsetForTrack(string trackKey)
    {
        _currentLyricOffset = IsLyricOffsetFeatureEnabled && !string.IsNullOrWhiteSpace(trackKey)
            ? _lyricOffsetStore.GetOffset(trackKey)
            : TimeSpan.Zero;
        SyncLyricOffsetOverlays();
        UpdateAllLyricOffsetOverlayVisibility();
    }

    private void SyncLyricOffsetOverlays()
    {
        var trackOffset = IsLyricOffsetFeatureEnabled ? _currentLyricOffset : TimeSpan.Zero;
        foreach (var overlay in GetLyricOffsetOverlays())
        {
            overlay.SetOffset(trackOffset);
        }
    }

    private void LyricOffsetOverlay_StepRequested(object? sender, int stepCount)
    {
        StepLyricOffset(stepCount);
    }

    private void LyricOffsetOverlay_OffsetEntered(object? sender, TimeSpan offset)
    {
        if (!IsLyricOffsetFeatureEnabled || Lyrics.Status != LyricsStatus.Synced)
        {
            return;
        }

        ApplyNewLyricOffset(offset, persist: true);
    }

    private void LyricOffsetOverlay_EditingStateChanged(object? sender, EventArgs e)
    {
        UpdateAllLyricOffsetOverlayVisibility();
    }

    private void StepLyricOffset(int stepCount)
    {
        if (!IsLyricOffsetFeatureEnabled || Lyrics.Status != LyricsStatus.Synced)
        {
            return;
        }

        var next = LyricOffsetStore.StepOffset(_currentLyricOffset, stepCount);
        ApplyNewLyricOffset(next, persist: true);
    }

    private void ApplyNewLyricOffset(TimeSpan offset, bool persist)
    {
        _currentLyricOffset = LyricOffsetStore.NormalizeOffset(offset);
        if (persist && !string.IsNullOrWhiteSpace(_lyricsTrackKey))
        {
            _lyricOffsetStore.SetOffset(_lyricsTrackKey, _currentLyricOffset);
        }

        SyncLyricOffsetOverlays();
        RefreshLyricsForActiveOffset();
    }

    private void HandleLyricOffsetSettingsChanged()
    {
        var enabled = IsLyricOffsetFeatureEnabled;
        var defaultOffset = DefaultLyricOffset;
        var enabledChanged = enabled != _wasLyricOffsetEnabled;
        var defaultOffsetChanged = defaultOffset != _lastAppliedDefaultLyricOffset;
        if (!enabledChanged && !defaultOffsetChanged)
        {
            UpdateAllLyricOffsetOverlayVisibility();
            return;
        }

        _wasLyricOffsetEnabled = enabled;
        _lastAppliedDefaultLyricOffset = defaultOffset;
        if (enabledChanged)
        {
            _currentLyricOffset = enabled && !string.IsNullOrWhiteSpace(_lyricsTrackKey)
                ? _lyricOffsetStore.GetOffset(_lyricsTrackKey)
                : TimeSpan.Zero;
            SyncLyricOffsetOverlays();
        }

        RefreshLyricsForActiveOffset();
        UpdateAllLyricOffsetOverlayVisibility();
    }

    private TimeSpan GetEffectiveLyricPosition(TimeSpan playbackPosition)
    {
        return LyricOffsetStore.ApplyOffsetToPlaybackPosition(playbackPosition, ActiveLyricOffset);
    }

    private TimeSpan GetLyricSeekTarget(TimeSpan lyricTimestamp)
    {
        return LyricOffsetStore.GetSeekTarget(lyricTimestamp, ActiveLyricOffset);
    }

    private void RefreshLyricsForActiveOffset()
    {
        if (Lyrics.Status != LyricsStatus.Synced || Lyrics.SyncedLines.Count == 0)
        {
            return;
        }

        var playbackPosition = GetCurrentPosition();
        _lastLyricsPosition = GetEffectiveLyricPosition(playbackPosition);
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
        UpdateSyncedLyricLineSeekability(Snapshot);
    }

    private void LyricsSection_MouseEnter(object sender, MouseEventArgs e)
    {
        UpdateAllLyricOffsetOverlayVisibility();
    }

    private void LyricsSection_MouseLeave(object sender, MouseEventArgs e)
    {
        UpdateAllLyricOffsetOverlayVisibility();
    }

    private void UpdateAllLyricOffsetOverlayVisibility()
    {
        var canUseOffset = IsLyricOffsetFeatureEnabled && Lyrics.Status == LyricsStatus.Synced;

        SetLyricOffsetOverlayVisible(
            LyricsOffsetOverlay,
            canUseOffset
            && _isLyricsMode
            && LyricsPanel.Visibility == Visibility.Visible
            && (LyricsViewport.IsMouseOver || LyricsOffsetOverlay.IsOverlayActive));

        SetLyricOffsetOverlayVisible(
            MusicInfoLyricsOffsetOverlay,
            canUseOffset
            && _isMusicInfoMode
            && _isMusicInfoLyricsVisible
            && MusicInfoLyricsPanel.Visibility == Visibility.Visible
            && (MusicInfoLyricsViewport.IsMouseOver || MusicInfoLyricsOffsetOverlay.IsOverlayActive));

        SetLyricOffsetOverlayVisible(
            FullscreenLyricsOffsetOverlay,
            canUseOffset
            && _isFullscreen
            && _isFullscreenLyrics
            && FullscreenLyricsPanel.Visibility == Visibility.Visible
            && (FullscreenLyricsPanel.IsMouseOver || FullscreenLyricsOffsetOverlay.IsOverlayActive));
    }

    private static void SetLyricOffsetOverlayVisible(LyricOffsetOverlay overlay, bool visible)
    {
        if (visible)
        {
            if (overlay.Visibility == Visibility.Visible && overlay.IsHitTestVisible && overlay.Opacity >= 0.99)
            {
                return;
            }

            overlay.Visibility = Visibility.Visible;
            overlay.IsHitTestVisible = true;
            var fadeIn = new DoubleAnimation
            {
                To = 1,
                Duration = TimeSpan.FromMilliseconds(140),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            overlay.BeginAnimation(OpacityProperty, fadeIn, HandoffBehavior.SnapshotAndReplace);
            return;
        }

        if (overlay.Visibility != Visibility.Visible)
        {
            overlay.IsHitTestVisible = false;
            return;
        }

        overlay.IsHitTestVisible = false;
        var fadeOut = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        fadeOut.Completed += (_, _) =>
        {
            if (!overlay.IsHitTestVisible)
            {
                overlay.Visibility = Visibility.Collapsed;
            }
        };
        overlay.BeginAnimation(OpacityProperty, fadeOut, HandoffBehavior.SnapshotAndReplace);
    }

    private bool IsAnySyncedLyricsSectionHovered()
    {
        if (!IsLyricOffsetFeatureEnabled || Lyrics.Status != LyricsStatus.Synced)
        {
            return false;
        }

        return (_isLyricsMode
                && LyricsPanel.Visibility == Visibility.Visible
                && (LyricsViewport.IsMouseOver || LyricsOffsetOverlay.IsOverlayActive))
            || (_isMusicInfoMode
                && _isMusicInfoLyricsVisible
                && MusicInfoLyricsPanel.Visibility == Visibility.Visible
                && (MusicInfoLyricsViewport.IsMouseOver || MusicInfoLyricsOffsetOverlay.IsOverlayActive))
            || (_isFullscreen
                && _isFullscreenLyrics
                && FullscreenLyricsPanel.Visibility == Visibility.Visible
                && (FullscreenLyricsPanel.IsMouseOver || FullscreenLyricsOffsetOverlay.IsOverlayActive));
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        if (!IsAnySyncedLyricsSectionHovered())
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left:
            case Key.Down:
                StepLyricOffset(-1);
                e.Handled = true;
                break;
            case Key.Right:
            case Key.Up:
                StepLyricOffset(1);
                e.Handled = true;
                break;
        }
    }
}
