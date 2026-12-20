using System.IO;
using Mystral.Models;

namespace Mystral.Services;

public enum MediaSessionPlaybackKind
{
    Unknown,
    Closed,
    Stopped,
    Paused,
    Playing
}

public sealed record MediaSessionCandidate<TSession>(
    TSession Session,
    string SourceAppUserModelId,
    string? ResolvedExecutablePath,
    MediaSessionPlaybackKind Playback,
    bool IsCurrentWindowsSession,
    bool IsCurrentlyAttached);

/// <summary>
/// Pure rules for matching Windows media sessions against user-selected apps
/// and selecting which open session Mystral should follow when listening is locked.
/// </summary>
public static class MediaSourceFilter
{
    /// <summary>
    /// Builds a durable rule from a Windows media session's <c>SourceAppUserModelId</c>.
    /// Packaged apps use their package family name, desktop apps with a known executable
    /// use that executable name, and unrecognized desktop IDs keep the exact ID.
    /// </summary>
    public static MediaAppRule? CreateRuleFromMediaSession(
        string? sourceAppUserModelId,
        string? resolvedExecutablePath = null,
        string? displayName = null)
    {
        var id = (sourceAppUserModelId ?? string.Empty).Trim();
        if (id.Length == 0)
        {
            return null;
        }

        var bang = id.IndexOf('!');
        if (bang > 0)
        {
            var family = id[..bang].Trim();
            if (family.Length == 0)
            {
                return null;
            }

            return MediaAppRule.Normalize(new MediaAppRule
            {
                Kind = MediaAppMatchKind.PackageFamily,
                Value = family,
                DisplayName = string.IsNullOrWhiteSpace(displayName)
                    ? FormatPackageFamilyFallbackName(family)
                    : displayName
            });
        }

        if (!string.IsNullOrWhiteSpace(resolvedExecutablePath)
            && resolvedExecutablePath.Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            var exeName = Path.GetFileName(resolvedExecutablePath.Trim());
            return MediaAppRule.Normalize(new MediaAppRule
            {
                Kind = MediaAppMatchKind.Executable,
                Value = exeName,
                DisplayName = displayName ?? string.Empty
            });
        }

        var leaf = id.Replace('/', '\\');
        leaf = leaf[(leaf.LastIndexOf('\\') + 1)..].Trim();
        if (leaf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return MediaAppRule.Normalize(new MediaAppRule
            {
                Kind = MediaAppMatchKind.Executable,
                Value = leaf,
                DisplayName = displayName ?? string.Empty
            });
        }

        return MediaAppRule.Normalize(new MediaAppRule
        {
            Kind = MediaAppMatchKind.AppUserModelId,
            Value = id,
            DisplayName = displayName ?? string.Empty
        });
    }

    /// <summary>
    /// Builds a durable rule from a Core Audio session's owning process.
    /// </summary>
    public static MediaAppRule? CreateRuleFromAudioOwner(
        AudioSessionOwner owner,
        string? displayName = null)
    {
        ArgumentNullException.ThrowIfNull(owner);

        if (!string.IsNullOrWhiteSpace(owner.PackageFamilyName))
        {
            var family = owner.PackageFamilyName.Trim();
            return MediaAppRule.Normalize(new MediaAppRule
            {
                Kind = MediaAppMatchKind.PackageFamily,
                Value = family,
                DisplayName = string.IsNullOrWhiteSpace(displayName)
                    ? FormatPackageFamilyFallbackName(family)
                    : displayName
            });
        }

        if (!string.IsNullOrWhiteSpace(owner.ExecutableName)
            && owner.ExecutableName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return MediaAppRule.Normalize(new MediaAppRule
            {
                Kind = MediaAppMatchKind.Executable,
                Value = owner.ExecutableName,
                DisplayName = displayName ?? string.Empty
            });
        }

        return null;
    }

    /// <summary>
    /// Builds a durable rule from a user-browsed desktop executable path.
    /// </summary>
    public static MediaAppRule? CreateRuleFromExecutablePath(
        string? executablePath,
        string? displayName = null)
    {
        var trimmed = (executablePath ?? string.Empty).Trim();
        if (trimmed.Length == 0 || !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var leaf = trimmed.Replace('/', '\\');
        leaf = leaf[(leaf.LastIndexOf('\\') + 1)..].Trim();
        if (leaf.Length <= 4)
        {
            return null;
        }

        return MediaAppRule.Normalize(new MediaAppRule
        {
            Kind = MediaAppMatchKind.Executable,
            Value = leaf,
            DisplayName = displayName ?? string.Empty
        });
    }

    public static bool MatchesRule(
        MediaAppRule? rule,
        string? sourceAppUserModelId,
        string? resolvedExecutablePath = null)
    {
        if (rule is null || !rule.IsValid)
        {
            return false;
        }

        var id = (sourceAppUserModelId ?? string.Empty).Trim();
        if (id.Length == 0)
        {
            return false;
        }

        var normalizedValue = MediaAppRule.NormalizeValue(rule.Kind, rule.Value);
        if (normalizedValue.Length == 0)
        {
            return false;
        }

        if (rule.Kind == MediaAppMatchKind.AppUserModelId)
        {
            return string.Equals(id, rule.Value.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        var identity = AppAudioSessionMatcher.Describe(id, resolvedExecutablePath);
        if (identity.IsEmpty)
        {
            return false;
        }

        if (rule.Kind == MediaAppMatchKind.PackageFamily)
        {
            return !string.IsNullOrEmpty(identity.PackageFamilyName)
                && string.Equals(identity.PackageFamilyName, normalizedValue, StringComparison.OrdinalIgnoreCase);
        }

        // Desktop executable rule: never match packaged apps.
        return string.IsNullOrEmpty(identity.PackageFamilyName)
            && identity.ExecutableNames.Contains(normalizedValue);
    }

    public static bool IsAllowed(
        MediaSourceSettings? settings,
        string? sourceAppUserModelId,
        string? resolvedExecutablePath = null)
    {
        if (settings is null || !settings.LockToSelectedApps)
        {
            return true;
        }

        if (settings.AllowedApps is null || settings.AllowedApps.Count == 0)
        {
            return false;
        }

        foreach (var rule in settings.AllowedApps)
        {
            if (MatchesRule(rule, sourceAppUserModelId, resolvedExecutablePath))
            {
                return true;
            }
        }

        return false;
    }

    public static bool MatchesAudioOwner(MediaAppRule? rule, AudioSessionOwner owner)
    {
        if (rule is null || !rule.IsValid || owner is null)
        {
            return false;
        }

        var normalizedValue = MediaAppRule.NormalizeValue(rule.Kind, rule.Value);
        if (normalizedValue.Length == 0)
        {
            return false;
        }

        if (rule.Kind == MediaAppMatchKind.PackageFamily)
        {
            return !string.IsNullOrEmpty(owner.PackageFamilyName)
                && string.Equals(owner.PackageFamilyName, normalizedValue, StringComparison.OrdinalIgnoreCase);
        }

        if (rule.Kind == MediaAppMatchKind.Executable)
        {
            return string.IsNullOrEmpty(owner.PackageFamilyName)
                && !string.IsNullOrEmpty(owner.ExecutableName)
                && string.Equals(owner.ExecutableName, normalizedValue, StringComparison.OrdinalIgnoreCase);
        }

        var identity = AppAudioSessionMatcher.Describe(rule.Value);
        return AppAudioSessionMatcher.Matches(identity, owner);
    }

    public static TSession? SelectSession<TSession>(
        MediaSourceSettings? settings,
        IReadOnlyList<MediaSessionCandidate<TSession>> candidates)
        where TSession : class
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        if (settings is null || !settings.LockToSelectedApps)
        {
            foreach (var candidate in candidates)
            {
                if (candidate.IsCurrentWindowsSession)
                {
                    return candidate.Session;
                }
            }

            return null;
        }

        var allowed = new List<MediaSessionCandidate<TSession>>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (IsAllowed(settings, candidate.SourceAppUserModelId, candidate.ResolvedExecutablePath))
            {
                allowed.Add(candidate);
            }
        }

        if (allowed.Count == 0)
        {
            return null;
        }

        // Prefer actively playing allowed sessions first.
        MediaSessionCandidate<TSession>? playingCurrent = null;
        MediaSessionCandidate<TSession>? playingAttached = null;
        MediaSessionCandidate<TSession>? firstPlaying = null;
        foreach (var candidate in allowed)
        {
            if (candidate.Playback != MediaSessionPlaybackKind.Playing)
            {
                continue;
            }

            firstPlaying ??= candidate;
            if (candidate.IsCurrentWindowsSession)
            {
                playingCurrent ??= candidate;
            }

            if (candidate.IsCurrentlyAttached)
            {
                playingAttached ??= candidate;
            }
        }

        if (playingCurrent is not null)
        {
            return playingCurrent.Session;
        }

        if (playingAttached is not null)
        {
            return playingAttached.Session;
        }

        if (firstPlaying is not null)
        {
            return firstPlaying.Session;
        }

        // No allowed app is playing: keep Windows' current session if allowed,
        // otherwise keep the currently attached allowed session, then paused, then first.
        foreach (var candidate in allowed)
        {
            if (candidate.IsCurrentWindowsSession)
            {
                return candidate.Session;
            }
        }

        foreach (var candidate in allowed)
        {
            if (candidate.IsCurrentlyAttached)
            {
                return candidate.Session;
            }
        }

        foreach (var candidate in allowed)
        {
            if (candidate.Playback == MediaSessionPlaybackKind.Paused)
            {
                return candidate.Session;
            }
        }

        return allowed[0].Session;
    }

    public static string CreateIdleDescription(MediaSourceSettings? settings)
    {
        if (settings is null || !settings.LockToSelectedApps)
        {
            return MediaSnapshot.Empty.Description;
        }

        var allowed = MediaSourceSettings.NormalizeAllowedApps(settings.AllowedApps);
        return allowed.Count switch
        {
            0 => Loc.Get("SelectAnAppInSettingsToStart"),
            1 => Loc.Get("StartPlaybackIn", allowed[0].DisplayName),
            2 => Loc.Get("StartPlaybackInOr", allowed[0].DisplayName, allowed[1].DisplayName),
            _ => Loc.Get("StartPlaybackInOneOfSelectedApps", allowed.Count)
        };
    }

    internal static string FormatPackageFamilyFallbackName(string packageFamilyName)
    {
        var trimmed = (packageFamilyName ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        // Strip trailing publisher hash (e.g. "AppleInc.AppleMusicWin_nzyj5cx40ttqa" -> "AppleMusicWin").
        var underscore = trimmed.LastIndexOf('_');
        var withoutHash = underscore > 0 ? trimmed[..underscore] : trimmed;
        var dot = withoutHash.LastIndexOf('.');
        return dot >= 0 && dot + 1 < withoutHash.Length
            ? withoutHash[(dot + 1)..]
            : withoutHash;
    }
}
