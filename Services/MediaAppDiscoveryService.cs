using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using Mystral.Infrastructure.Audio;
using Mystral.Models;
using Windows.Management.Deployment;

namespace Mystral.Services;

public enum DiscoveredMediaAppPresence
{
    PlayingMedia = 0,
    PausedMedia = 1,
    ActiveMedia = 2,
    PlayingAudio = 3,
    InactiveAudio = 4,
    NotRunning = 5
}

public sealed record ActiveMediaSessionInfo(
    string SourceAppUserModelId,
    string ResolvedExecutablePath,
    string DisplayName,
    MediaSessionPlaybackKind Playback);

public sealed record ActiveAudioAppInfo(
    AudioSessionOwner Owner,
    string DisplayName,
    string AppUserModelId,
    bool IsActiveAudio);

public sealed record DiscoveredMediaApp(
    MediaAppRule Rule,
    string DisplayName,
    string Subtitle,
    string StatusText,
    DiscoveredMediaAppPresence Presence,
    bool IsSelected,
    string IconLookupAumid = "",
    string IconLookupExecutablePath = "");

/// <summary>
/// Discovers media and audio-playing apps for the Sources settings picker, merging
/// live Windows media sessions, active Core Audio sessions, and saved rules into
/// one deduplicated, human-named list.
/// </summary>
public sealed class MediaAppDiscoveryService
{
    private const int ClsctxAll = 23;

    // Shared across Settings opens so Store package names and extracted icons
    // do not get re-queried from WinRT/Shell every time the dialog reopens.
    private static readonly ConcurrentDictionary<string, (string DisplayName, string FirstAumid)> PackageInfoCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, ImageSource> IconCache =
        new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> ExecutableDisplayNameCache =
        new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<DiscoveredMediaApp> DiscoverApps(
        MediaSessionService mediaSessionService,
        IReadOnlyList<MediaAppRule> selectedRules,
        IReadOnlyList<MediaAppRule>? knownRules = null)
    {
        ArgumentNullException.ThrowIfNull(mediaSessionService);
        ArgumentNullException.ThrowIfNull(selectedRules);

        var mediaSessions = mediaSessionService.GetActiveSessionInfos();
        var audioApps = EnumerateActiveAudioApps();
        return MergeCandidates(mediaSessions, audioApps, selectedRules, knownRules);
    }

    public MediaAppRule? CreateRuleFromBrowsedExecutable(string executablePath)
    {
        var displayName = ResolveExecutableDisplayName(executablePath);
        var rule = MediaSourceFilter.CreateRuleFromExecutablePath(executablePath, displayName);
        if (rule is not null && !string.IsNullOrWhiteSpace(executablePath))
        {
            var icon = AppUserModelInterop.TryExtractExecutableIcon(executablePath, 16);
            if (icon is not null)
            {
                IconCache[rule.CanonicalKey] = icon;
            }
        }

        return rule;
    }

    public ImageSource ResolveIcon(DiscoveredMediaApp app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (IconCache.TryGetValue(app.Rule.CanonicalKey, out var cached))
        {
            return cached;
        }

        ImageSource? icon = null;
        if (!string.IsNullOrWhiteSpace(app.IconLookupAumid))
        {
            icon = AppUserModelInterop.TryGetIcon(app.IconLookupAumid, 16);
        }

        if (icon is null && !string.IsNullOrWhiteSpace(app.IconLookupExecutablePath))
        {
            icon = AppUserModelInterop.TryExtractExecutableIcon(app.IconLookupExecutablePath, 16);
        }

        if (icon is not null)
        {
            IconCache[app.Rule.CanonicalKey] = icon;
            return icon;
        }

        return IconImageSource.LoadBestFitFrame("Resources/ico.ico", 16);
    }

    /// <summary>
    /// Pure merge, deduplication, selection matching, and sorting logic.
    /// </summary>
    public static IReadOnlyList<DiscoveredMediaApp> MergeCandidates(
        IReadOnlyList<ActiveMediaSessionInfo> mediaSessions,
        IReadOnlyList<ActiveAudioAppInfo> audioApps,
        IReadOnlyList<MediaAppRule> selectedRules,
        IReadOnlyList<MediaAppRule>? knownRules = null)
    {
        var entries = new List<MutableEntry>();
        var consumedAudioIndices = new HashSet<int>();

        // 1. Active Windows media sessions first (guaranteed to supply track metadata).
        foreach (var session in mediaSessions)
        {
            if (string.IsNullOrWhiteSpace(session.SourceAppUserModelId))
            {
                continue;
            }

            var effectiveExePath = session.ResolvedExecutablePath;
            var effectiveDisplayName = session.DisplayName;
            var identity = AppAudioSessionMatcher.Describe(
                session.SourceAppUserModelId,
                effectiveExePath);

            // Match and absorb corresponding Core Audio sessions so the same app never appears twice.
            for (var i = 0; i < audioApps.Count; i++)
            {
                if (!AppAudioSessionMatcher.Matches(identity, audioApps[i].Owner))
                {
                    continue;
                }

                consumedAudioIndices.Add(i);
                if (string.IsNullOrWhiteSpace(effectiveExePath)
                    && string.IsNullOrWhiteSpace(audioApps[i].Owner.PackageFamilyName)
                    && !string.IsNullOrWhiteSpace(audioApps[i].Owner.ExecutablePath))
                {
                    effectiveExePath = audioApps[i].Owner.ExecutablePath;
                }

                if (string.IsNullOrWhiteSpace(effectiveDisplayName)
                    && !string.IsNullOrWhiteSpace(audioApps[i].DisplayName))
                {
                    effectiveDisplayName = audioApps[i].DisplayName;
                }
            }

            var rule = MediaSourceFilter.CreateRuleFromMediaSession(
                session.SourceAppUserModelId,
                effectiveExePath,
                effectiveDisplayName);
            if (rule is null)
            {
                continue;
            }

            var presence = MapMediaPresence(session.Playback);
            var existing = entries.FirstOrDefault(e =>
                string.Equals(e.Rule.CanonicalKey, rule.CanonicalKey, StringComparison.Ordinal));
            if (existing is not null)
            {
                if (presence < existing.Presence)
                {
                    existing.Presence = presence;
                }

                if (!string.IsNullOrWhiteSpace(effectiveDisplayName)
                    && IsFallbackDisplayName(existing.DisplayName, existing.Rule))
                {
                    existing.DisplayName = effectiveDisplayName.Trim();
                    existing.Rule = existing.Rule with { DisplayName = existing.DisplayName };
                }

                if (string.IsNullOrWhiteSpace(existing.IconLookupAumid))
                {
                    existing.IconLookupAumid = session.SourceAppUserModelId.Trim();
                }

                if (string.IsNullOrWhiteSpace(existing.IconLookupExecutablePath)
                    && !string.IsNullOrWhiteSpace(effectiveExePath))
                {
                    existing.IconLookupExecutablePath = effectiveExePath.Trim();
                }

                existing.SourceAumids.Add(session.SourceAppUserModelId.Trim());
                continue;
            }

            entries.Add(new MutableEntry(
                rule,
                rule.DisplayName,
                presence,
                session.SourceAppUserModelId.Trim(),
                effectiveExePath?.Trim() ?? string.Empty)
            {
                SourceAumids = { session.SourceAppUserModelId.Trim() }
            });
        }

        // 2. Remaining Core Audio apps (deduplicated by canonical app rule).
        for (var i = 0; i < audioApps.Count; i++)
        {
            if (consumedAudioIndices.Contains(i))
            {
                continue;
            }

            var audio = audioApps[i];
            var rule = MediaSourceFilter.CreateRuleFromAudioOwner(audio.Owner, audio.DisplayName);
            if (rule is null)
            {
                continue;
            }

            var presence = audio.IsActiveAudio
                ? DiscoveredMediaAppPresence.PlayingAudio
                : DiscoveredMediaAppPresence.InactiveAudio;
            var existing = entries.FirstOrDefault(e =>
                string.Equals(e.Rule.CanonicalKey, rule.CanonicalKey, StringComparison.Ordinal));
            if (existing is not null)
            {
                if (presence < existing.Presence)
                {
                    existing.Presence = presence;
                }

                if (string.IsNullOrWhiteSpace(existing.IconLookupAumid)
                    && !string.IsNullOrWhiteSpace(audio.AppUserModelId))
                {
                    existing.IconLookupAumid = audio.AppUserModelId.Trim();
                }

                if (string.IsNullOrWhiteSpace(existing.IconLookupExecutablePath)
                    && !string.IsNullOrWhiteSpace(audio.Owner.ExecutablePath))
                {
                    existing.IconLookupExecutablePath = audio.Owner.ExecutablePath.Trim();
                }

                existing.AudioOwners.Add(audio.Owner);
                continue;
            }

            var entry = new MutableEntry(
                rule,
                rule.DisplayName,
                presence,
                audio.AppUserModelId?.Trim() ?? string.Empty,
                audio.Owner.ExecutablePath?.Trim() ?? string.Empty);
            entry.AudioOwners.Add(audio.Owner);
            entries.Add(entry);
        }

        // 3. Apply currently selected rules (and keep previously known rules visible during the session).
        var normalizedSelected = MediaSourceSettings.NormalizeAllowedApps(selectedRules);
        foreach (var selected in normalizedSelected)
        {
            AttachSavedRule(entries, selected, isSelected: true);
        }

        if (knownRules is not null)
        {
            foreach (var known in MediaSourceSettings.NormalizeAllowedApps(knownRules))
            {
                AttachSavedRule(entries, known, isSelected: false);
            }
        }

        // 4. Sort: live playback priority first, then selected items, then alphabetical by display name.
        return entries
            .OrderBy(static entry => entry.Presence)
            .ThenByDescending(static entry => entry.IsSelected)
            .ThenBy(static entry => entry.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(static entry => entry.Rule.CanonicalKey, StringComparer.Ordinal)
            .Select(static entry => new DiscoveredMediaApp(
                Rule: entry.Rule,
                DisplayName: entry.DisplayName,
                Subtitle: FormatSubtitle(entry.Rule, entry.DisplayName),
                StatusText: FormatPresenceStatus(entry.Presence),
                Presence: entry.Presence,
                IsSelected: entry.IsSelected,
                IconLookupAumid: entry.IconLookupAumid,
                IconLookupExecutablePath: entry.IconLookupExecutablePath))
            .ToArray();
    }

    private static void AttachSavedRule(
        List<MutableEntry> entries,
        MediaAppRule savedRule,
        bool isSelected)
    {
        var exact = entries.FirstOrDefault(e =>
            string.Equals(e.Rule.CanonicalKey, savedRule.CanonicalKey, StringComparison.Ordinal));
        if (exact is not null)
        {
            if (isSelected)
            {
                exact.IsSelected = true;
            }

            if (IsFallbackDisplayName(exact.DisplayName, exact.Rule)
                && !IsFallbackDisplayName(savedRule.DisplayName, savedRule))
            {
                exact.DisplayName = savedRule.DisplayName;
                exact.Rule = exact.Rule with { DisplayName = savedRule.DisplayName };
            }

            return;
        }

        // Check if a saved rule matches a live entry via identity rules (e.g. saved Executable("chrome.exe")
        // matching an unresolved GSMTC session "Chrome.UserData.Profile1").
        var matchedLive = entries.FirstOrDefault(e =>
            !e.IsMatchedToSavedRule
            && (e.SourceAumids.Any(aumid => MediaSourceFilter.MatchesRule(savedRule, aumid, e.IconLookupExecutablePath))
                || e.AudioOwners.Any(owner => MediaSourceFilter.MatchesAudioOwner(savedRule, owner))));
        if (matchedLive is not null)
        {
            matchedLive.IsMatchedToSavedRule = true;
            if (isSelected)
            {
                matchedLive.IsSelected = true;
            }

            var displayName = !IsFallbackDisplayName(matchedLive.DisplayName, matchedLive.Rule)
                ? matchedLive.DisplayName
                : savedRule.DisplayName;
            matchedLive.Rule = savedRule with { DisplayName = displayName };
            matchedLive.DisplayName = displayName;
            return;
        }

        entries.Add(new MutableEntry(
            savedRule,
            savedRule.DisplayName,
            DiscoveredMediaAppPresence.NotRunning,
            savedRule.Kind == MediaAppMatchKind.AppUserModelId ? savedRule.Value : string.Empty,
            string.Empty)
        {
            IsSelected = isSelected,
            IsMatchedToSavedRule = true
        });
    }

    private IReadOnlyList<ActiveAudioAppInfo> EnumerateActiveAudioApps()
    {
        var results = new List<ActiveAudioAppInfo>();
        IMMDeviceEnumerator? deviceEnumerator = null;
        IMMDevice? device = null;
        IAudioSessionManager2? sessionManager = null;
        IAudioSessionEnumerator? enumerator = null;
        var currentPid = (uint)Environment.ProcessId;

        try
        {
            deviceEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            deviceEnumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device);
            if (device is null)
            {
                return results;
            }

            var iid = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out var activated);
            sessionManager = activated as IAudioSessionManager2;
            if (sessionManager is null
                || sessionManager.GetSessionEnumerator(out enumerator) != 0
                || enumerator is null)
            {
                return results;
            }

            enumerator.GetCount(out var count);
            for (var index = 0; index < count; index++)
            {
                if (enumerator.GetSession(index, out var control) != 0 || control is null)
                {
                    continue;
                }

                try
                {
                    if (control.IsSystemSoundsSession() == 0
                        || control.GetState(out var state) != 0
                        || state == AudioSessionState.Expired
                        || control.GetProcessId(out var processId) < 0
                        || processId == 0
                        || processId == currentPid)
                    {
                        continue;
                    }

                    var (exePath, packageFamily) = ProcessIdentityInterop.Describe(processId);
                    var owner = new AudioSessionOwner(exePath, packageFamily);
                    if (string.IsNullOrEmpty(owner.PackageFamilyName) && string.IsNullOrEmpty(owner.ExecutableName))
                    {
                        continue;
                    }

                    var displayName = string.Empty;
                    var aumid = string.Empty;
                    if (!string.IsNullOrEmpty(owner.PackageFamilyName))
                    {
                        (displayName, aumid) = ResolvePackageInfo(owner.PackageFamilyName);
                        if (string.IsNullOrWhiteSpace(displayName) && !string.IsNullOrWhiteSpace(aumid))
                        {
                            displayName = AppUserModelInterop.TryGetAppInfo(aumid).DisplayName;
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(owner.ExecutablePath))
                    {
                        displayName = ResolveExecutableDisplayName(owner.ExecutablePath);
                    }

                    results.Add(new ActiveAudioAppInfo(
                        owner,
                        displayName,
                        aumid,
                        IsActiveAudio: state == AudioSessionState.Active));
                }
                catch (Exception exception) when (exception is COMException or InvalidCastException)
                {
                }
                finally
                {
                    Marshal.ReleaseComObject(control);
                }
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
        }
        finally
        {
            if (enumerator is not null)
            {
                Marshal.ReleaseComObject(enumerator);
            }

            if (sessionManager is not null)
            {
                Marshal.ReleaseComObject(sessionManager);
            }

            if (device is not null)
            {
                Marshal.ReleaseComObject(device);
            }

            if (deviceEnumerator is not null)
            {
                Marshal.ReleaseComObject(deviceEnumerator);
            }
        }

        return results;
    }

    private static (string DisplayName, string FirstAumid) ResolvePackageInfo(string packageFamilyName)
    {
        var normalized = (packageFamilyName ?? string.Empty).Trim();
        if (normalized.Length == 0)
        {
            return (string.Empty, string.Empty);
        }

        return PackageInfoCache.GetOrAdd(normalized, QuerySinglePackageFamilyInfo);
    }

    internal static bool TrySplitPackageFamilyName(
        string? packageFamilyName,
        out string packageName,
        out string publisherId)
    {
        packageName = string.Empty;
        publisherId = string.Empty;
        var trimmed = (packageFamilyName ?? string.Empty).Trim();
        var separator = trimmed.LastIndexOf('_');
        if (separator <= 0 || separator >= trimmed.Length - 1)
        {
            return false;
        }

        packageName = trimmed[..separator];
        publisherId = trimmed[(separator + 1)..];
        return packageName.Length > 0 && publisherId.Length > 0;
    }

    private static (string DisplayName, string FirstAumid) QuerySinglePackageFamilyInfo(string packageFamilyName)
    {
        try
        {
            var packageManager = new PackageManager();
            IEnumerable<Windows.ApplicationModel.Package> packages;
            if (TrySplitPackageFamilyName(packageFamilyName, out var packageName, out var publisherId))
            {
                // Query only the matching package family instead of scanning every installed UWP package.
                packages = packageManager.FindPackagesForUser(string.Empty, packageName, publisherId);
            }
            else
            {
                return (string.Empty, string.Empty);
            }

            foreach (var package in packages)
            {
                var displayName = (package.DisplayName ?? string.Empty).Trim();
                var firstAumid = string.Empty;
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                {
                    try
                    {
                        var entries = package.GetAppListEntries();
                        if (entries is { Count: > 0 })
                        {
                            firstAumid = (entries[0].AppUserModelId ?? string.Empty).Trim();
                            var entryName = (entries[0].DisplayInfo?.DisplayName ?? string.Empty).Trim();
                            if (!string.IsNullOrWhiteSpace(entryName))
                            {
                                displayName = entryName;
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                if (displayName.Length > 0 || firstAumid.Length > 0)
                {
                    return (displayName, firstAumid);
                }
            }
        }
        catch
        {
        }

        return (string.Empty, string.Empty);
    }

    internal static string ResolveExecutableDisplayName(string? executablePath)
    {
        var trimmed = (executablePath ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        return ExecutableDisplayNameCache.GetOrAdd(trimmed, static path =>
        {
            try
            {
                if (File.Exists(path))
                {
                    var info = FileVersionInfo.GetVersionInfo(path);
                    var description = CleanMetadataName(info.FileDescription);
                    if (!string.IsNullOrWhiteSpace(description))
                    {
                        return description;
                    }

                    var product = CleanMetadataName(info.ProductName);
                    if (!string.IsNullOrWhiteSpace(product))
                    {
                        return product;
                    }
                }
            }
            catch
            {
            }

            return Path.GetFileNameWithoutExtension(path);
        });
    }

    private static string CleanMetadataName(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('@'))
        {
            return string.Empty;
        }

        return trimmed;
    }

    private static DiscoveredMediaAppPresence MapMediaPresence(MediaSessionPlaybackKind playback)
    {
        return playback switch
        {
            MediaSessionPlaybackKind.Playing => DiscoveredMediaAppPresence.PlayingMedia,
            MediaSessionPlaybackKind.Paused => DiscoveredMediaAppPresence.PausedMedia,
            _ => DiscoveredMediaAppPresence.ActiveMedia
        };
    }

    private static string FormatPresenceStatus(DiscoveredMediaAppPresence presence)
    {
        return presence switch
        {
            DiscoveredMediaAppPresence.PlayingMedia => Loc.Get("Playing"),
            DiscoveredMediaAppPresence.PausedMedia => Loc.Get("Paused"),
            DiscoveredMediaAppPresence.ActiveMedia => Loc.Get("MediaApp"),
            DiscoveredMediaAppPresence.PlayingAudio => Loc.Get("PlayingAudio"),
            DiscoveredMediaAppPresence.InactiveAudio => Loc.Get("AudioApp"),
            _ => Loc.Get("NotRunning")
        };
    }

    private static string FormatSubtitle(MediaAppRule rule, string displayName)
    {
        if (rule.Kind == MediaAppMatchKind.PackageFamily)
        {
            return Loc.Get("StoreApp");
        }

        if (rule.Kind == MediaAppMatchKind.Executable)
        {
            return rule.Value;
        }

        return string.Equals(rule.Value, displayName, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : rule.Value;
    }

    private static bool IsFallbackDisplayName(string displayName, MediaAppRule rule)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return true;
        }

        if (rule.Kind == MediaAppMatchKind.PackageFamily)
        {
            return string.Equals(
                displayName,
                MediaSourceFilter.FormatPackageFamilyFallbackName(rule.Value),
                StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(
            displayName,
            MediaAppRule.DefaultDisplayName(rule.Kind, rule.Value),
            StringComparison.OrdinalIgnoreCase);
    }

    private sealed class MutableEntry(
        MediaAppRule rule,
        string displayName,
        DiscoveredMediaAppPresence presence,
        string iconLookupAumid,
        string iconLookupExecutablePath)
    {
        public MediaAppRule Rule { get; set; } = rule;
        public string DisplayName { get; set; } = displayName;
        public DiscoveredMediaAppPresence Presence { get; set; } = presence;
        public bool IsSelected { get; set; }
        public bool IsMatchedToSavedRule { get; set; }
        public string IconLookupAumid { get; set; } = iconLookupAumid;
        public string IconLookupExecutablePath { get; set; } = iconLookupExecutablePath;
        public List<string> SourceAumids { get; } = [];
        public List<AudioSessionOwner> AudioOwners { get; } = [];
    }
}
