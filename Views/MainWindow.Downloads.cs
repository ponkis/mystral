using System.Net.Http;
using System.Windows;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class MainWindow
{
    private readonly YouTubeSearchService _youtube = new();
    private CancellationTokenSource? _lookup;
    private (string Artist, string Title, long Seconds)? _lookupKey;
    private YouTubeMatch[] _matches = [];
    private DownloadWindow? _downloads;
    private bool _downloadsClosed;

    private async void RefreshDownloadMatches(MediaSnapshot snapshot)
    {
        if (_downloadsClosed) return;
        var enabled = _settingsService.Settings.Downloads.LookupEnabled && snapshot.HasSession
            && !string.IsNullOrWhiteSpace(snapshot.Title);
        (string, string, long)? key = enabled ? (snapshot.Artist, snapshot.Title, (long)snapshot.Duration.TotalSeconds) : null;
        if (_lookupKey == key) return;
        _lookupKey = key;
        _lookup?.Cancel();
        _lookup = null;
        _matches = [];
        foreach (var pill in PlaybackPills) pill.ShowDownload(false);
        if (key is null) return;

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
            catch (Exception ex) when (ex is HttpRequestException { StatusCode: null } or TaskCanceledException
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

    private void DownloadButton_Click(object sender, RoutedEventArgs e)
    {
        if (_matches.Length == 0 || !_settingsService.Settings.Downloads.LookupEnabled) return;
        if (_downloads is not null)
        {
            if (_downloads.Matches == _matches || _downloads.HasProgress)
            {
                _downloads.BringForward();
                return;
            }
            _downloads.Close();
        }
        _downloads = new DownloadWindow(Snapshot, _matches, _youtube, _musicBrainzService, _settingsService, () =>
        {
            ShowSettingsWindow();
            _settingsWindow?.ShowDownloadsSection();
        });
        _downloads.Closed += (_, _) => _downloads = null;
        _downloads.Show();
    }

    private void UpdateDownloadSettings()
    {
        RefreshDownloadMatches(Snapshot);
        _downloads?.RefreshSettings();
        if (!_settingsService.Settings.Downloads.LookupEnabled) _downloads?.Close();
    }

    private void CloseDownloads()
    {
        _downloadsClosed = true;
        _lookup?.Cancel();
        _downloads?.Close();
        _youtube.Dispose();
    }
}
