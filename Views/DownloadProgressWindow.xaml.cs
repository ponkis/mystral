using System.Windows;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class DownloadProgressWindow : Window
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly DownloadOperation _operation;

    internal DownloadProgressWindow(DownloadRow row, DownloadSettings settings, string folder, string name, DownloadOperation operation)
    {
        InitializeComponent();
        DataContext = row;
        PathLabel.Text = folder;
        _operation = operation;
        operation.Progress += UpdateStatus;
        operation.Finished += Finish;
        ContentRendered += Start;

        async void Start(object? sender, EventArgs e)
        {
            ContentRendered -= Start;
            if (!_cancel.IsCancellationRequested)
                await operation.RunAsync(settings, folder, name, false, _cancel.Token);
        }
    }

    private void UpdateStatus(string message, double? value)
    {
        if (value == null)
        {
            Symbol.Start(fetching: _operation.FilePath != null);
            Fetch.IsEnabled = false;
            Open.IsEnabled = false;
            Dismiss.Content = Loc.Get("Cancel");
        }
        Status.Text = message;
        PathLabel.Text = _operation.FilePath ?? PathLabel.Text;
        Progress.Bar.IsIndeterminate = value == null;
        Progress.Bar.Value = value ?? 0;
        Progress.Label.Text = value == null ? "" : $"{value:F0}%";
    }

    private void Finish(DownloadOutcome outcome, string message)
    {
        Symbol.Finish(outcome is DownloadOutcome.Saved or DownloadOutcome.Existing);
        Status.Text = message;
        Progress.Bar.IsIndeterminate = false;
        if (_operation.FilePath != null)
        {
            PathLabel.Text = _operation.FilePath;
            Progress.Bar.Value = 100;
            Progress.Label.Text = "100%";
            Open.IsEnabled = Fetch.IsEnabled = true;
            Open.Visibility = Visibility.Visible;
            Fetch.Visibility = _operation.CanFetch ? Visibility.Visible : Visibility.Collapsed;
        }
        else Progress.Visibility = Visibility.Collapsed;
        Dismiss.Content = Loc.Get("Close");
    }

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await _operation.FetchAsync(_cancel.Token);

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_operation.Reveal()) return;
        Symbol.Finish(false);
        Status.Text = Loc.Get("CouldNotOpenFolder");
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _cancel.Cancel();
        _cancel.Dispose();
        base.OnClosed(e);
    }
}
