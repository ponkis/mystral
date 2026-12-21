using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace Mystral.Services;

internal enum UpdateStage { Check, Download, Install }

internal sealed record UpdateFailure(string TitleKey, string DetailKey, bool Warning = false)
{
    internal string IconPath => Warning ? "Resources/Images/UpdateWarning.ico" : "Resources/Images/UpdateError.ico";

    // Keep exception messages (which can contain paths and URLs) out of desktop alerts.
    internal static UpdateFailure Describe(UpdateStage stage, Exception error)
    {
        var title = stage switch
        {
            UpdateStage.Download => "UpdateDownloadFailed",
            UpdateStage.Install => "UpdateInstallFailed",
            _ => "UpdateCheckFailed"
        };

        return error switch
        {
            Win32Exception { NativeErrorCode: 1223 } when stage == UpdateStage.Install =>
                new("UpdatePostponed", "InstallFromAbout", true),
            InvalidDataException when stage != UpdateStage.Check =>
                new("UpdateRejected", "UpdateRetryAbout"),
            InvalidDataException or JsonException or KeyNotFoundException or FormatException when stage == UpdateStage.Check =>
                new(title, "UpdateInvalidRelease"),
            OperationCanceledException or TimeoutException => new(title, "UpdateTimeout", true),
            HttpRequestException { StatusCode: null } => new(title, "UpdateCheckConnection", true),
            HttpRequestException => new(title, "UpdateTryLater", true),
            UnauthorizedAccessException or Win32Exception { NativeErrorCode: 5 } => new(title, "UpdateAccessDenied"),
            IOException io when (io.HResult & 0xffff) is 39 or 112 => new(title, "UpdateDiskFull"),
            _ => new(title, "UpdateRetryAbout")
        };
    }
}
