using System.Diagnostics;
using System.IO;
using System.Windows;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class DownloadProgressWindow : Window
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly MediaSnapshot _track;
    private readonly DownloadMetadataService _metadataService;
    private readonly DownloadRow _row;
    private string _file = "";
    private DateTime _savedAt;

    internal DownloadProgressWindow(DownloadRow row, MediaSnapshot track, DownloadSettings settings,
        string folder, string name, DownloadMetadataService metadataService)
    {
        InitializeComponent();
        DataContext = row;
        _row = row;
        PathLabel.Text = folder;
        _track = track;
        _metadataService = metadataService;
        ContentRendered += Start;

        async void Start(object? sender, EventArgs e)
        {
            ContentRendered -= Start;
            if (_cancel.IsCancellationRequested) return;
            var token = _cancel.Token;
            var progress = new Progress<double>(value =>
            {
                if (token.IsCancellationRequested || _file.Length > 0) return;
                Bar.IsIndeterminate = false;
                Bar.Value = value;
                Percent.Text = $"{value:F0}%";
                if (value >= 96) Status.Text = Loc.Get("ConvertingAudio", settings.Extension[1..].ToUpperInvariant());
            });
            try
            {
                _file = await AudioDownloadService.DownloadAsync(settings, row.Video.Id, folder, name, progress, token);
                _savedAt = File.GetLastWriteTimeUtc(_file);
                PathLabel.Text = _file;
                Status.Text = Loc.Get("Downloaded", Path.GetFileName(_file));
                Bar.IsIndeterminate = false;
                Bar.Value = 100;
                Percent.Text = "100%";
                Open.Visibility = Visibility.Visible;
                Fetch.Visibility = row.Video.MatchesRecording ? Visibility.Visible : Visibility.Collapsed;
                if (settings.FetchMetadata && row.Video.MatchesRecording && !token.IsCancellationRequested) await FetchAsync();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Bar.Visibility = Visibility.Collapsed;
                Percent.Text = "";
                Status.Text = ex is UnauthorizedAccessException or DirectoryNotFoundException
                    ? Loc.Get("TheDestinationFolderIsInvalid") : Loc.Get("DownloadFailed");
            }
            Wheel.Visibility = Visibility.Collapsed;
            Dismiss.Content = Loc.Get("Close");
        }
    }

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await FetchAsync();

    private async Task FetchAsync()
    {
        Fetch.IsEnabled = false;
        Wheel.Visibility = Visibility.Visible;
        Bar.IsIndeterminate = true;
        Percent.Text = "";
        Status.Text = Loc.Get("FetchingSongData");
        Dismiss.Content = Loc.Get("Cancel");
        try
        {
            await _metadataService.FetchMetadataAsync(_track, _file, _savedAt, _cancel.Token, _row.Metadata);
            Status.Text = Loc.Get("FetchComplete");
            Fetch.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            Status.Text = Loc.Get("CouldNotFetchSongData");
            Fetch.IsEnabled = true;
        }
        Bar.IsIndeterminate = false;
        Wheel.Visibility = Visibility.Collapsed;
        Percent.Text = "100%";
        Dismiss.Content = Loc.Get("Close");
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(_file)!) { UseShellExecute = true }); }
        catch { Status.Text = Loc.Get("CouldNotOpenFolder"); }
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _cancel.Cancel();
        _cancel.Dispose();
        base.OnClosed(e);
    }
}
