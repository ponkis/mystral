using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Mystral.Configuration;
using Mystral.Services;

namespace Mystral.Views;

public partial class MainWindow
{
    private const string AvailabilityIcon = "Resources/Images/UpdateAvailable.ico";
    private const string UpdateIcon = "Resources/Images/UpdateSuccess.ico";
    private readonly AppUpdateService _updates = AppUpdateService.Current;
    private UpdateRelease? _readyUpdate = AppUpdateService.Current.Pending();
    private TurboDownloadWindow? _updatePopup;
    private CancellationTokenSource? _updateLoop;
    private (bool Enabled, bool Download)? _updateMode;
    private bool _checkingUpdates;
    private string? _announcedVersion;
    private UpdateFailure? _lastUpdateFailure;

    internal void NotifyUpdateFailure(UpdateStage stage, Exception error)
    {
        if (_downloadsClosed || !_settingsService.Settings.Behavior.EnableNotifications) return;
        var failure = UpdateFailure.Describe(stage, error);
        if (failure == _lastUpdateFailure) return;
        _lastUpdateFailure = failure;
        ShowNotification(Loc.Get(failure.TitleKey), Loc.Get(failure.DetailKey),
            IconImageSource.LoadBestFrame(failure.IconPath), NotificationKind.Update);
    }

    private void ConfigureUpdates()
    {
        var settings = _settingsService.Settings.Behavior;
        var mode = (settings.CheckForUpdatesOnStartup, settings.AutoDownloadUpdates);
        if (!_hasStartedBackgroundServices || _updateMode == mode || _downloadsClosed) return;
        _updateMode = mode;
        StopUpdates();
        if (!settings.CheckForUpdatesOnStartup) return;
        _updateLoop = new();
        _ = MonitorUpdatesAsync(_updateLoop.Token);
    }

    private void StopUpdates()
    {
        _updateLoop?.Cancel();
        _updateLoop?.Dispose();
        _updateLoop = null;
        _updatePopup?.Close();
    }

    private async Task MonitorUpdatesAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                // A settings change can restart the loop while the previous request unwinds.
                while (_checkingUpdates) await Task.Delay(500, token);
                await CheckUpdatesAsync(this, null, token);
                await Task.Delay(TimeSpan.FromHours(6), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private Task CheckManuallyAsync(Window owner, Button button) =>
        CheckUpdatesAsync(owner, button, CancellationToken.None);

    private async Task CheckUpdatesAsync(Window owner, Button? button, CancellationToken token)
    {
        var manual = button != null;
        if (_checkingUpdates)
        {
            if (manual) AppDialogWindow.ShowInformation(owner, Loc.Get("CheckForUpdates"), Loc.Get("UpdateInProgress"));
            return;
        }

        _checkingUpdates = true;
        var stage = UpdateStage.Check;
        if (button != null)
        {
            button.IsEnabled = false;
            button.Content = Loc.Get("Checking");
        }

        try
        {
            if (manual && _readyUpdate != null)
            {
                InstallReadyUpdate(owner);
                return;
            }

            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(AppMetadata.UserAgent);
            var update = await AppUpdateService.CheckAsync(client, token);
            token.ThrowIfCancellationRequested();
            if (_downloadsClosed || manual && !owner.IsVisible) return;
            if (_lastUpdateFailure?.TitleKey == "UpdateCheckFailed") _lastUpdateFailure = null;
            if (update is null)
            {
                _lastUpdateFailure = null;
                if (manual) AppDialogWindow.ShowInformation(owner, Loc.Get("NoUpdatesFound"),
                    Loc.Get("MystralIsUpToDate", AppMetadata.Version));
                return;
            }
            if (_readyUpdate != null && !AppUpdateService.IsNewerRelease(update.Version, _readyUpdate.Version)) return;

            if (button != null)
            {
                if (AppDialogWindow.ShowQuestion(owner, Loc.Get("UpdateAvailable"),
                    Loc.Get("MystralIsAvailableDownloadAndRunThe", update.Version), AvailabilityIcon) != MessageBoxResult.Yes) return;
                button.Content = Loc.Get("Downloading");
                stage = UpdateStage.Download;
                if (!DownloadInteractively(owner, client, update)) return;
                button.Content = Loc.Get("Launching");
                LaunchUpdate(owner, update);
                return;
            }

            var behavior = _settingsService.Settings.Behavior;
            if (behavior.EnableNotifications && _announcedVersion != update.Version)
            {
                var detail = behavior.AutoDownloadUpdates
                    ? $"{AppMetadata.Name} {update.Version}"
                    : Loc.Get("UpdateViaAbout", update.Version);
                ShowNotification(Loc.Get("UpdateAvailable"), detail,
                    IconImageSource.LoadBestFrame(AvailabilityIcon), NotificationKind.Update);
                _announcedVersion = update.Version;
            }
            if (!behavior.AutoDownloadUpdates) return;

            stage = UpdateStage.Download;
            _updatePopup?.Close();
            var popup = new TurboDownloadWindow(_downloadTint, _playbackAccent);
            _updatePopup = popup;
            ShowTransferPopup(popup);
            IProgress<long> progress = new Progress<long>(bytes =>
            {
                if (popup == _updatePopup && popup.Running)
                    popup.SetUpdateProgress(bytes, update.Size);
            });
            await Task.Run(() => _updates.StageAsync(client, update,
                (bytes, _) => progress.Report(bytes), token), token);
            _readyUpdate = update;
            token.ThrowIfCancellationRequested();
            _lastUpdateFailure = null;
            var ready = Loc.Get("UpdateReady", update.Version);
            _updatePopup?.FinishUpdate(ready, () => InstallReadyUpdate(this));
            var nextLaunch = AppUpdateService.Installed && AppUpdateService.AutoInstall(_settingsService.Settings.Behavior);
            ShowNotification(ready, nextLaunch ? Loc.Get("UpdateNextLaunch") : Loc.Get("InstallFromAbout"),
                IconImageSource.LoadBestFrame(UpdateIcon), NotificationKind.Update);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested || _downloadsClosed) return;
            if (manual)
            {
                if (owner.IsVisible) ShowUpdateProblem(owner, stage, ex);
                return;
            }
            if (stage == UpdateStage.Download && _updatePopup?.Running == true)
                _updatePopup.FinishUpdate(Loc.Get(UpdateFailure.Describe(stage, ex).TitleKey), null);
            NotifyUpdateFailure(stage, ex);
        }
        finally
        {
            _checkingUpdates = false;
            if (button != null)
            {
                button.Content = Loc.Get(_readyUpdate == null ? "CheckForUpdates" : "InstallUpdate");
                button.IsEnabled = true;
            }
        }
    }

    private bool DownloadInteractively(Window owner, HttpClient client, UpdateRelease update)
    {
        while (true)
        {
            using var cancellation = new CancellationTokenSource();
            Exception? error = null;
            var progress = new OperationProgressWindow(owner, Loc.Get("DownloadingUpdate"), Loc.Get("DownloadingUpdate"),
                $"Mystral {update.Version}", isIndeterminate: false, cancellation.Cancel, iconPath: "Resources/ico.ico");
            progress.ContentRendered += async (_, _) =>
            {
                try
                {
                    await _updates.StageAsync(client, update, progress.SetByteProgress, cancellation.Token);
                    _readyUpdate = update;
                }
                catch (Exception ex) { error = ex; }
                finally { progress.CloseOperationWindow(); }
            };
            progress.ShowDialog();
            if (cancellation.IsCancellationRequested)
            {
                AppDialogWindow.ShowInformation(owner, Loc.Get("UpdateCanceled"), Loc.Get("UpdateCanceledDetails"));
                return false;
            }

            error ??= progress.CancellationError;
            if (error is null && _readyUpdate == update) return true;
            error ??= new IOException(Loc.Get("TheUpdateDownloadEndedWithoutProducingAn"));
            var problem = UpdateFailure.Describe(UpdateStage.Download, error);
            var details = Loc.Get("UpdateDownloadFailure", update.Version,
                AppUpdateService.DescribeUpdateDownloadFailure(error));
            if (AppDialogWindow.ShowRetryCancel(owner, Loc.Get(problem.TitleKey), details, problem.IconPath)
                != MessageBoxResult.Yes) return false;
        }
    }

    private void InstallReadyUpdate(Window owner)
    {
        if (_readyUpdate is not { } update || _downloadsClosed) return;
        if (AppDialogWindow.ShowQuestion(owner, Loc.Get("InstallUpdate"), Loc.Get("ConfirmInstallUpdate", update.Version), UpdateIcon)
            != MessageBoxResult.Yes) return;
        LaunchUpdate(owner, update);
    }

    private static void ShowUpdateProblem(Window owner, UpdateStage stage, Exception error)
    {
        var problem = UpdateFailure.Describe(stage, error);
        var message = Loc.Get(problem.DetailKey);
        if (problem.TitleKey != "UpdatePostponed")
            message += "\n\n" + AppUpdateService.DescribeUpdateDownloadFailure(error);
        AppDialogWindow.ShowWarningWithIcon(owner, Loc.Get(problem.TitleKey), message, problem.IconPath);
    }

    private void LaunchUpdate(Window owner, UpdateRelease update)
    {
        try { _updates.Launch(update, tray: false); }
        catch (Exception ex)
        {
            _readyUpdate = _updates.Pending();
            ShowUpdateProblem(owner, UpdateStage.Install, ex);
            return;
        }
        Application.Current.Shutdown();
    }
}
