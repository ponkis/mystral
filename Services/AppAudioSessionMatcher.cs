using System.IO;

namespace Mystral.Services;

/// <summary>The process that owns a Core Audio session.</summary>
public sealed record AudioSessionOwner(string ExecutablePath, string PackageFamilyName)
{
    public string ExecutableName => string.IsNullOrWhiteSpace(ExecutablePath)
        ? string.Empty
        : Path.GetFileName(ExecutablePath);
}

/// <summary>What a media session's app looks like from the audio side.</summary>
public sealed record AppAudioIdentity(string PackageFamilyName, IReadOnlySet<string> ExecutableNames)
{
    public bool IsEmpty => string.IsNullOrEmpty(PackageFamilyName) && ExecutableNames.Count == 0;
}

/// <summary>
/// Pure rules that map a media session's <c>SourceAppUserModelId</c> to the audio
/// sessions of the same app. A packaged app (<c>Family_hash!App</c>) matches every
/// process in its package; a desktop app matches every process running the same
/// executable, which covers browsers whose audio comes from a helper process.
/// </summary>
public static class AppAudioSessionMatcher
{
    /// <summary>
    /// Builds the identity for <paramref name="sourceAppUserModelId"/>.
    /// <paramref name="resolvedExecutablePath"/> is the executable the app's Start
    /// menu entry points to, when the ID itself names no executable (Firefox uses a hash).
    /// </summary>
    public static AppAudioIdentity Describe(string? sourceAppUserModelId, string? resolvedExecutablePath = null)
    {
        var id = (sourceAppUserModelId ?? string.Empty).Trim();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (id.Length == 0)
        {
            return new AppAudioIdentity(string.Empty, names);
        }

        var bang = id.IndexOf('!');
        if (bang > 0)
        {
            return new AppAudioIdentity(id[..bang], names);
        }

        if (!string.IsNullOrWhiteSpace(resolvedExecutablePath)
            && resolvedExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            names.Add(Path.GetFileName(resolvedExecutablePath.Trim()));
        }

        // "Spotify.exe", "chrome.exe" or a full path name the executable directly.
        var leaf = id.Replace('/', '\\');
        leaf = leaf[(leaf.LastIndexOf('\\') + 1)..];
        if (leaf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            names.Add(leaf);
            return new AppAudioIdentity(string.Empty, names);
        }

        // "Chrome", "MSEdge", or "Chrome.UserData.Profile" style IDs start with the executable's name.
        names.Add(leaf + ".exe");
        var dot = leaf.IndexOf('.');
        if (dot > 0)
        {
            names.Add(leaf[..dot] + ".exe");
        }

        return new AppAudioIdentity(string.Empty, names);
    }

    public static bool Matches(AppAudioIdentity identity, AudioSessionOwner owner)
    {
        if (identity.IsEmpty)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(identity.PackageFamilyName))
        {
            return string.Equals(identity.PackageFamilyName, owner.PackageFamilyName, StringComparison.OrdinalIgnoreCase);
        }

        // A packaged process never belongs to a desktop app ID, even with the same executable name.
        return string.IsNullOrEmpty(owner.PackageFamilyName)
            && owner.ExecutableName.Length > 0
            && identity.ExecutableNames.Contains(owner.ExecutableName);
    }

    /// <summary>
    /// The level the control shows for several sessions of one app: the loudest
    /// unmuted session, so the slider reflects what is heard.
    /// </summary>
    public static (float Volume, bool IsMuted) Combine(IReadOnlyCollection<(float Volume, bool IsMuted)> sessions)
    {
        if (sessions.Count == 0)
        {
            return (0, false);
        }

        var audible = sessions.Where(static session => !session.IsMuted).ToArray();
        if (audible.Length == 0)
        {
            return (sessions.Max(static session => session.Volume), true);
        }

        return (audible.Max(static session => session.Volume), false);
    }
}
