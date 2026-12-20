using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

internal sealed record DownloadRow(YouTubeMatch Video, BitmapSource? Thumbnail, MusicBrainzTrackData? Metadata = null)
{
    public string Title => Metadata?.Title ?? Video.Title;
    public string Byline => Metadata is null ? Video.Channel : $"{Metadata.Artist}  ·  {Metadata.Album}";
    public string Details => Metadata is null ? Video.ViewLabel : $"{Video.Channel}  ·  {Video.ViewLabel}";
    public int ImageWidth => Metadata?.CoverArtwork is null ? 112 : 63;
}

public partial class DownloadWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly MediaSnapshot _track;
    private readonly YouTubeSearchService _search;
    private readonly DownloadMetadataService _metadataService;
    private readonly AppSettingsService _settings;
    private readonly Action _openSettings;
    private DownloadProgressWindow? _progress;
    private string? _defaultFolder;
    private bool _sanitize;
    private readonly List<DownloadRow> _originalRows = [];
    private MusicBrainzTrackData? _metadata;
    private BitmapSource? _cover;
    private CancellationTokenSource? _enrichment;
    internal YouTubeMatch[] Matches { get; }
    internal bool HasProgress => _progress != null;

    internal DownloadWindow(MediaSnapshot track, YouTubeMatch[] matches, YouTubeSearchService search,
        DownloadMetadataService metadataService, AppSettingsService settings, Action openSettings)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        _track = AudioDownloadService.NormalizeTrack(track);
        Matches = matches;
        _search = search;
        _metadataService = metadataService;
        _settings = settings;
        _openSettings = openSettings;
        TrackName.Text = string.IsNullOrWhiteSpace(track.Artist) ? track.Title : $"{track.Artist} — {track.Title}";
        FileName.Text = AudioDownloadService.FileName(_track);
        _sanitize = settings.Settings.Downloads.SanitizeResults;
        RefreshSettings();
        Loaded += async (_, _) =>
        {
            if (_sanitize) _ = PrefetchAsync();
            await LoadPageAsync();
        };
    }

    internal void BringForward()
    {
        Window window = _progress is null ? this : _progress;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    internal void RefreshSettings()
    {
        var settings = _settings.Settings.Downloads;
        ExtensionLabel.Text = settings.Extension;
        var folder = AudioDownloadService.Folder(settings, _track);
        if (folder != _defaultFolder) Folder.Text = _defaultFolder = folder;
        var enabled = AudioDownloadService.CanDownload(settings);
        if (!enabled) _progress?.Close();
        Destination.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        SetupNotice.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        Download.IsEnabled = enabled && Results.SelectedIndex >= 0 && !HasProgress;
        if (IsLoaded && settings.SanitizeResults != _sanitize)
        {
            _sanitize = settings.SanitizeResults;
            _enrichment?.Cancel();
            _metadata = null;
            _cover = null;
            if (_sanitize) _ = PrefetchAsync();
            else UpdateRows();
        }
    }

    private async Task PrefetchAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _enrichment = timeout;
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var data = await _metadataService.LookupAsync(_track, timeout.Token);
            if (data == null) return;
            var cover = data.CoverArtwork is { Length: > 0 } art
                ? (await new ImageArtworkLoader().LoadAsync(art, timeout.Token)).Preview : null;
            timeout.Token.ThrowIfCancellationRequested();
            _metadata = data;
            _cover = cover;
            UpdateRows();
        }
        catch (Exception) { /* Keep the original results if enrichment is unavailable. */ }
        finally
        {
            if (_enrichment == timeout) _enrichment = null;
        }
    }

    private DownloadRow Present(DownloadRow row) => row.Video.MatchesRecording && _metadata != null
        ? row with { Metadata = _metadata, Thumbnail = _cover ?? row.Thumbnail } : row;

    private void UpdateRows()
    {
        var selected = Results.SelectedIndex;
        for (var i = 0; i < _originalRows.Count; i++)
            Results.Items[i] = Present(_originalRows[i]);
        Results.SelectedIndex = selected;
    }

    private async Task LoadPageAsync()
    {
        var start = Results.Items.Count;
        Busy.Visibility = Visibility.Visible;
        More.Visibility = Visibility.Collapsed;
        var token = _lifetime.Token;
        try
        {
            var buffer = Task.Delay(420, token);
            var rows = await Task.WhenAll(Matches.Skip(start).Take(5).Select(async video =>
                new DownloadRow(video, await _search.ThumbnailAsync(video.Id, token))));
            await buffer;
            token.ThrowIfCancellationRequested();
            _originalRows.AddRange(rows);
            foreach (var row in rows) Results.Items.Add(Present(row));
            if (start == 0) Results.SelectedIndex = 0;
            else Results.ScrollIntoView(Results.Items[Results.Items.Count - 1]);
        }
        catch (OperationCanceledException) { }
        finally
        {
            Busy.Visibility = Visibility.Collapsed;
            More.Visibility = Results.Items.Count < Matches.Length ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async void More_Click(object sender, RoutedEventArgs e) => await LoadPageAsync();

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) =>
        Download.IsEnabled = Results.SelectedIndex >= 0 && !HasProgress
            && AudioDownloadService.CanDownload(_settings.Settings.Downloads);

    private void Settings_Click(object sender, RoutedEventArgs e) => _openSettings();

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog();
        if (picker.ShowDialog(this) == true) Folder.Text = picker.FolderName;
    }

    private void Download_Click(object sender, RoutedEventArgs e)
    {
        var settings = _settings.Settings.Downloads;
        if (HasProgress || Results.SelectedItem is not DownloadRow row || !AudioDownloadService.CanDownload(settings))
            return;
        var name = string.IsNullOrWhiteSpace(FileName.Text) ? TrackName.Text : FileName.Text.Trim();
        _progress = new DownloadProgressWindow(row, _track, settings, Folder.Text, name, _metadataService) { Owner = this };
        Download.IsEnabled = false;
        _progress.Closed += (_, _) =>
        {
            _progress = null;
            RefreshSettings();
        };
        _progress.Show();
    }

    protected override void OnClosed(EventArgs e)
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        base.OnClosed(e);
    }
}
