using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

public partial class TurboDownloadWindow : Window
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DownloadOperation? _operation;
    private Action? _install;
    internal bool Running { get; private set; } = true;

    internal TurboDownloadWindow(Color? tint, PlaybackAccentEffect accent, DownloadOperation? operation = null)
    {
        InitializeComponent();
        _operation = operation;
        Symbol.Effect = accent;
        SetTint(tint);
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        if (operation is null)
        {
            Title = Message.Text = Loc.Get("DownloadingUpdate");
            Symbol.Start();
            return;
        }
        ToolTip = Loc.Get("DownloadCancelHint");
        operation.Progress += (message, percent) =>
        {
            if (operation.FilePath != null)
            {
                Symbol.Effect = null;
                Symbol.Start(fetching: true);
            }
            Message.Text = percent is >= 0 and < 96 ? $"{message} {percent:F0}%" : message;
        };
        operation.Finished += (outcome, message) =>
        {
            Symbol.Effect = accent;
            Finish(outcome, message);
        };
    }

    internal void SetUpdateProgress(long bytes, long total) =>
        Message.Text = $"{Title} {100d * bytes / total:F0}%";

    internal void FinishUpdate(string message, Action? install)
    {
        _install = install;
        Symbol.Effect = null;
        Finish(install is null ? DownloadOutcome.Failed : DownloadOutcome.Saved, message);
    }

    internal void SetTint(Color? tint)
    {
        // Keep the lettering light against its dark edge, even with dark artwork.
        static byte Channel(double value) => (byte)Math.Round(173 + 82 * value);
        var color = tint.HasValue && PlaybackAccentEffect.ResolveAccent(tint.Value) is { } hue
            ? Color.FromRgb(Channel(hue.X), Channel(hue.Y), Channel(hue.Z))
            : Color.FromRgb(187, 226, 255);
        Message.Foreground = new SolidColorBrush(color);
    }

    internal Task RunAsync(DownloadSettings settings, MediaSnapshot track)
    {
        Symbol.Start();
        return _operation!.RunAsync(settings, AudioDownloadService.Folder(settings, track),
            AudioDownloadService.FileName(track), true, _lifetime.Token);
    }

    private async void Finish(DownloadOutcome outcome, string message)
    {
        Running = false;
        var success = outcome is DownloadOutcome.Saved or DownloadOutcome.Existing;
        Symbol.Finish(success);
        Message.Text = message;
        ToolTip = _install is null ? _operation?.FilePath ?? message : Loc.Get("InstallUpdate");
        if (_operation?.FilePath != null || _install != null) Cursor = Cursors.Hand;
        var token = _lifetime.Token;
        try
        {
            await Task.Delay(success ? 6200 : 9500, token);
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(300)));
            await Task.Delay(300, token);
            if (!token.IsCancellationRequested) Close();
        }
        catch (OperationCanceledException) { }
    }

    private void Reveal_Click(object sender, MouseButtonEventArgs e)
    {
        if (_install != null)
        {
            Close();
            _install();
            return;
        }
        if (Running || _operation?.FilePath == null) return;
        if (_operation.Reveal()) Close();
        else
        {
            Message.Text = Loc.Get("CouldNotOpenFolder");
            Symbol.Finish(false);
        }
    }

    private void Dismiss_Click(object sender, MouseButtonEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        base.OnClosed(e);
    }
}
