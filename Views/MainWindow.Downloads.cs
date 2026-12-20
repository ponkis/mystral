using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class MainWindow
{
    private readonly YouTubeSearchService _youtube = new();
    private readonly DownloadMetadataService _downloadMetadata;
    private CancellationTokenSource? _lookup;
    private (string Artist, string Title, string Album, long Seconds)? _lookupKey;
    private YouTubeMatch[] _matches = [];
    private DownloadWindow? _downloads;
    private TurboDownloadWindow? _turbo;
    private Color? _downloadTint;
    private bool _downloadsClosed;

    private async void RefreshDownloadMatches(MediaSnapshot snapshot)
    {
        if (_downloadsClosed) return;
        var enabled = _settingsService.Settings.Downloads.LookupEnabled && snapshot.HasSession
            && !string.IsNullOrWhiteSpace(snapshot.Title);
        (string, string, string, long)? key = enabled
            ? (snapshot.Artist, snapshot.Title, snapshot.Album, (long)snapshot.Duration.TotalSeconds) : null;
        if (_lookupKey == key) return;
        _lookupKey = key;
        _lookup?.Cancel();
        _lookup = null;
        _matches = [];
        foreach (var pill in PlaybackPills) pill.ShowDownload(false);
        if (key is null) return;

        snapshot = AudioDownloadService.NormalizeTrack(snapshot);
        using var lookup = new CancellationTokenSource();
        _lookup = lookup;
        try
        {
            await Task.Delay(1800, lookup.Token);
            YouTubeMatch[] matches;
            try
            {
                matches = await _youtube.SearchAsync(snapshot, lookup.Token);
            }
            catch (Exception ex) when ((ex is HttpRequestException { StatusCode: null } or TaskCanceledException)
                                       && !lookup.IsCancellationRequested)
            {
                // A session may resume before the network does. Retry only the current track.
                await Task.Delay(TimeSpan.FromSeconds(15), lookup.Token);
                matches = await _youtube.SearchAsync(snapshot, lookup.Token);
            }
            if (lookup.IsCancellationRequested || matches.Length == 0) return;
            _matches = matches;
            foreach (var pill in PlaybackPills) pill.ShowDownload(true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        finally
        {
            if (_lookup == lookup) _lookup = null;
        }
    }

    private async void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        var settings = _settingsService.Settings.Downloads;
        if (_matches.Length == 0 || !settings.LookupEnabled || _turbo?.Running == true) return;
        if (_downloads?.HasProgress == true)
        {
            _downloads.BringForward();
            return;
        }
        if (settings.TurboMode && AudioDownloadService.CanDownload(settings))
        {
            var track = Snapshot;
            var match = _matches[0];
            _downloads?.Close();
            _turbo?.Close();
            var toast = new TurboDownloadWindow(_downloadTint, _playbackAccent, CreateDownloadOperation(track, match));
            _turbo = toast;
            ShowTransferPopup(toast);
            await toast.RunAsync(settings, track);
            return;
        }
        if (_downloads is not null)
        {
            if (_downloads.Matches == _matches)
            {
                _downloads.BringForward();
                return;
            }
            _downloads.Close();
        }
        _downloads = new DownloadWindow(Snapshot, _matches, _youtube, CreateDownloadOperation, _settingsService, () =>
        {
            ShowSettingsWindow();
            _settingsWindow?.ShowDownloadsSection();
        });
        _downloads.Closed += (_, _) => _downloads = null;
        _downloads.Show();
    }

    private DownloadOperation CreateDownloadOperation(MediaSnapshot track, YouTubeMatch match) =>
        new(track, match, _downloadMetadata, (outcome, message) =>
        {
            if (_downloadsClosed || !_settingsService.Settings.Behavior.EnableNotifications) return;
            ShowNotification(message, match.Title, track.CoverArt);
            if (outcome == DownloadOutcome.Started) return;
            AppDialogWindow.PlayDialogSound(outcome switch
            {
                DownloadOutcome.Saved => "confirmation.wav",
                DownloadOutcome.Failed => "error.wav",
                _ => "warning.wav"
            });
        });

    private readonly List<TurboDownloadWindow> _transferPopups = [];

    private void ShowTransferPopup(TurboDownloadWindow toast)
    {
        if (_transferPopups.Count == 0)
        {
            LocationChanged += PositionTransfers;
            SizeChanged += PositionTransfers;
            IsVisibleChanged += TransferVisibilityChanged;
            StateChanged += PositionTransfers;
        }
        _transferPopups.Add(toast);
        toast.Closed += (_, _) =>
        {
            _transferPopups.Remove(toast);
            if (_turbo == toast) _turbo = null;
            if (_updatePopup == toast) _updatePopup = null;
            if (_transferPopups.Count == 0)
            {
                LocationChanged -= PositionTransfers;
                SizeChanged -= PositionTransfers;
                IsVisibleChanged -= TransferVisibilityChanged;
                StateChanged -= PositionTransfers;
            }
            else PositionTransfers();
        };
        PositionTransfers();
        toast.Show();
    }

    private void TransferVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => PositionTransfers();

    private void PositionTransfers(object? sender = null, EventArgs? args = null)
    {
        if (_transferPopups.Count == 0) return;
        var toast = _transferPopups[0];
        var height = toast.Height * _transferPopups.Count;
        var work = GetCurrentMonitorWorkArea();
        // A tray-only startup has no arranged player or HWND yet.
        var x = work.Right - toast.Width - 12;
        var y = work.Bottom - height - 12;
        if (!_isFullscreen && IsVisible && IsLoaded && WindowState != WindowState.Minimized)
        {
            var player = GetBoundsRelativeTo(GlassSurface, this);
            x = Left + player.Left + (player.Width - toast.Width) / 2;
            y = Top + player.Bottom;
            if (y + height > work.Bottom) y = Top + player.Top - height;
        }
        else if (_updatePopup != null && _settingsService.Settings.Behavior.EnableNotifications)
        {
            y -= 132; // Leave room for the ready notification.
        }
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - height));
        foreach (var popup in _transferPopups)
        {
            popup.Left = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - popup.Width));
            popup.Top = y;
            y += popup.Height;
        }
    }

    private void UpdateDownloadSettings()
    {
        RefreshDownloadMatches(Snapshot);
        _downloads?.RefreshSettings();
        if (_turbo != null && !AudioDownloadService.CanDownload(_settingsService.Settings.Downloads))
            _turbo.Close();
        if (!_settingsService.Settings.Downloads.LookupEnabled) _downloads?.Close();
    }

    private void CloseDownloads()
    {
        _downloadsClosed = true;
        _lookup?.Cancel();
        _turbo?.Close();
        _downloads?.Close();
        _youtube.Dispose();
    }
}
