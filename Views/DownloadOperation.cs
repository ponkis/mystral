using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Mystral.Models;
using Mystral.Services;

namespace Mystral.Views;

internal enum DownloadOutcome { Started, Saved, Existing, Partial, Failed }

// Both windows use the same transfer, post-processing and terminal notification path.
internal sealed class DownloadOperation(MediaSnapshot track, YouTubeMatch video, DownloadMetadataService metadata,
    Action<DownloadOutcome, string> notify)
{
    private DateTime _savedAt;
    internal string? FilePath { get; private set; }
    internal bool CanFetch { get; private set; }
    internal event Action<string, double?>? Progress;
    internal event Action<DownloadOutcome, string>? Finished;

    internal async Task RunAsync(DownloadSettings settings, string folder, string name, bool skipExisting, CancellationToken token)
    {
        var reporting = true;
        Progress?.Invoke(Loc.Get("Downloading"), null);
        try
        {
            if (skipExisting)
            {
                var path = AudioDownloadService.TargetPath(folder, name, settings.Extension);
                if (await Task.Run(() => File.Exists(path), token))
                {
                    if (token.IsCancellationRequested) return;
                    FilePath = path;
                    Finish(DownloadOutcome.Existing, Loc.Get("DownloadExisting"));
                    return;
                }
            }

            var announced = false;
            var progress = new Progress<double>(value =>
            {
                if (!reporting || token.IsCancellationRequested) return;
                if (!announced)
                {
                    announced = true;
                    notify(DownloadOutcome.Started, Loc.Get("Downloading"));
                }
                Progress?.Invoke(value >= 96
                    ? Loc.Get("ConvertingAudio", settings.Extension[1..].ToUpperInvariant())
                    : Loc.Get("Downloading"), value);
            });
            FilePath = await AudioDownloadService.DownloadAsync(settings, video.Id, folder, name, progress, token);
            _savedAt = File.GetLastWriteTimeUtc(FilePath);
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            var message = ex switch
            {
                InvalidOperationException => ex.Message,
                Win32Exception => Loc.Get("DownloadSetup"),
                IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException =>
                    Loc.Get("TheDestinationFolderIsInvalid"),
                _ => Loc.Get("DownloadFailed")
            };
            Finish(DownloadOutcome.Failed, message);
            return;
        }
        finally { reporting = false; }
        if (token.IsCancellationRequested) return;
        CanFetch = video.MatchesRecording;
        if (settings.FetchMetadata && CanFetch) await FetchAsync(token, automatic: true);
        else Finish(DownloadOutcome.Saved, Loc.Get("DownloadComplete"));
    }

    internal async Task FetchAsync(CancellationToken token, bool automatic = false)
    {
        if (!CanFetch || FilePath == null || token.IsCancellationRequested) return;
        CanFetch = false;
        Progress?.Invoke(Loc.Get("FetchingSongData"), null);
        bool complete;
        try
        {
            complete = await metadata.FetchMetadataAsync(track, FilePath, _savedAt, token);
            if (token.IsCancellationRequested) return;
            _savedAt = File.GetLastWriteTimeUtc(FilePath);
        }
        catch (Exception)
        {
            if (token.IsCancellationRequested) return;
            try { CanFetch = File.Exists(FilePath) && File.GetLastWriteTimeUtc(FilePath) == _savedAt; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Finish(DownloadOutcome.Partial, Loc.Get(CanFetch ? "DownloadTagMiss" : "DownloadChanged"));
            return;
        }
        CanFetch = !complete;
        Finish(complete ? DownloadOutcome.Saved : DownloadOutcome.Partial,
            Loc.Get(!complete ? "DownloadPartial" : automatic ? "DownloadComplete" : "FetchComplete"));
    }

    private void Finish(DownloadOutcome outcome, string message)
    {
        Finished?.Invoke(outcome, message);
        notify(outcome, message);
    }

    internal bool Reveal() => RevealFile(FilePath);

    internal static bool RevealFile(string? path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
                { ArgumentList = { "/select,", path } });
            return true;
        }
        catch (Exception) { return false; }
    }
}
