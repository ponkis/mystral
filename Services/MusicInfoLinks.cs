using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Mystral.Services;

public sealed record MusicInfoLinkedEntity(
    string DisplayText,
    string Url,
    string Tooltip = "");

public sealed record MusicInfoTextSegment(
    string Text,
    string? Url = null,
    string? Tooltip = null);

/// <summary>
/// Validates external HTTPS links and turns description/annotation text into
/// clickable text segments for explicit markup links and known entities.
/// </summary>
public static class MusicInfoLinks
{
    private const int MaxUrlLength = 1024;

    private static readonly Regex ExplicitLinkPattern = new(
        @"\[(?<mbUrl>https://[^\s\]\|]+)(?:\s*\|\s*|\s+)(?<mbLabel>[^\]]+)\]"
        + @"|\[(?<mdLabel>[^\]]+)\]\((?<mdUrl>https://[^\s\)]+)\)"
        + @"|(?<bareUrl>https://[^\s\)\]\<\>""']+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    private static readonly HashSet<string> CommonAmbiguousWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "from", "that", "this", "have", "one", "two", "all",
        "new", "now", "you", "are", "was", "were", "his", "her", "its", "our", "out",
        "live", "love", "time", "home", "life", "play", "song", "songs", "album", "albums",
        "band", "music", "track", "single", "record", "group", "artist", "first", "second",
        "third", "best", "great", "world", "work", "sound", "rock", "pop", "jazz", "soul",
        "folk", "blue", "red", "black", "white", "gold", "dark", "light", "night", "day",
        "year", "years", "self", "true", "free", "real", "more", "back", "down", "over"
    };

    public static bool TryNormalizeExternalUri(string? value, out Uri uri)
    {
        uri = null!;
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > MaxUrlLength
            || trimmed.Any(char.IsControl)
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var candidate)
            || candidate.Scheme != Uri.UriSchemeHttps
            || !candidate.IsDefaultPort
            || !string.IsNullOrEmpty(candidate.UserInfo))
        {
            return false;
        }

        uri = candidate;
        return true;
    }

    public static bool TryOpenExternalUrl(string? value)
    {
        if (!TryNormalizeExternalUri(value, out var uri))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public static IReadOnlyList<MusicInfoTextSegment> ParseDescriptionSegments(
        string? text,
        IReadOnlyList<MusicInfoLinkedEntity>? knownEntities = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var normalizedText = text.Trim();
        var afterMarkup = ParseExplicitLinks(normalizedText);
        if (knownEntities is null || knownEntities.Count == 0)
        {
            return afterMarkup;
        }

        var validEntities = knownEntities
            .Where(entity => !string.IsNullOrWhiteSpace(entity.DisplayText)
                             && TryNormalizeExternalUri(entity.Url, out _))
            .Select(entity => new MusicInfoLinkedEntity(
                entity.DisplayText.Trim(),
                TryNormalizeExternalUri(entity.Url, out var uri) ? uri.AbsoluteUri : string.Empty,
                entity.Tooltip?.Trim() ?? string.Empty))
            .Where(entity => entity.Url.Length > 0)
            .GroupBy(entity => entity.DisplayText, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(entity => entity.DisplayText.Length)
            .ToArray();

        if (validEntities.Length == 0)
        {
            return afterMarkup;
        }

        var linkedUrls = new HashSet<string>(
            afterMarkup
                .Where(segment => !string.IsNullOrEmpty(segment.Url))
                .Select(segment => segment.Url!),
            StringComparer.OrdinalIgnoreCase);

        var output = new List<MusicInfoTextSegment>(afterMarkup.Count + 4);
        foreach (var segment in afterMarkup)
        {
            if (!string.IsNullOrEmpty(segment.Url))
            {
                output.Add(segment);
                continue;
            }

            LinkKnownEntitiesInPlainText(segment.Text, validEntities, linkedUrls, output);
        }

        return output;
    }

    private static List<MusicInfoTextSegment> ParseExplicitLinks(string text)
    {
        var segments = new List<MusicInfoTextSegment>();
        var cursor = 0;

        try
        {
            foreach (Match match in ExplicitLinkPattern.Matches(text))
            {
                if (match.Index > cursor)
                {
                    segments.Add(new MusicInfoTextSegment(text[cursor..match.Index]));
                }

                string rawUrl;
                string label;
                string trailing = string.Empty;

                if (match.Groups["mbUrl"].Success)
                {
                    rawUrl = match.Groups["mbUrl"].Value;
                    label = match.Groups["mbLabel"].Value.Trim();
                }
                else if (match.Groups["mdUrl"].Success)
                {
                    rawUrl = match.Groups["mdUrl"].Value;
                    label = match.Groups["mdLabel"].Value.Trim();
                }
                else
                {
                    (rawUrl, trailing) = TrimBareUrlTrailingPunctuation(match.Groups["bareUrl"].Value);
                    label = FormatBareUrlLabel(rawUrl);
                }

                if (TryNormalizeExternalUri(rawUrl, out var uri))
                {
                    segments.Add(new MusicInfoTextSegment(
                        label.Length > 0 ? label : uri.IdnHost,
                        uri.AbsoluteUri,
                        uri.AbsoluteUri));
                }
                else
                {
                    segments.Add(new MusicInfoTextSegment(label.Length > 0 ? label : match.Value));
                }

                if (trailing.Length > 0)
                {
                    segments.Add(new MusicInfoTextSegment(trailing));
                }

                cursor = match.Index + match.Length;
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return [new MusicInfoTextSegment(text)];
        }

        if (cursor < text.Length)
        {
            segments.Add(new MusicInfoTextSegment(text[cursor..]));
        }

        return segments;
    }

    private static void LinkKnownEntitiesInPlainText(
        string text,
        IReadOnlyList<MusicInfoLinkedEntity> entities,
        HashSet<string> linkedUrls,
        List<MusicInfoTextSegment> output)
    {
        var cursor = 0;
        while (cursor < text.Length)
        {
            var bestIndex = -1;
            MusicInfoLinkedEntity? bestEntity = null;

            foreach (var entity in entities)
            {
                if (linkedUrls.Contains(entity.Url))
                {
                    continue;
                }

                var searchAt = cursor;
                while (searchAt < text.Length)
                {
                    var found = text.IndexOf(entity.DisplayText, searchAt, StringComparison.OrdinalIgnoreCase);
                    if (found < 0)
                    {
                        break;
                    }

                    if (IsSafeEntityMatch(text, found, entity.DisplayText.Length, entity.DisplayText))
                    {
                        if (bestIndex < 0
                            || found < bestIndex
                            || (found == bestIndex && entity.DisplayText.Length > bestEntity!.DisplayText.Length))
                        {
                            bestIndex = found;
                            bestEntity = entity;
                        }
                        break;
                    }

                    searchAt = found + 1;
                }
            }

            if (bestEntity is null || bestIndex < 0)
            {
                output.Add(new MusicInfoTextSegment(text[cursor..]));
                return;
            }

            if (bestIndex > cursor)
            {
                output.Add(new MusicInfoTextSegment(text[cursor..bestIndex]));
            }

            var matchedSlice = text.Substring(bestIndex, bestEntity.DisplayText.Length);
            output.Add(new MusicInfoTextSegment(
                matchedSlice,
                bestEntity.Url,
                bestEntity.Tooltip.Length > 0 ? bestEntity.Tooltip : bestEntity.Url));
            linkedUrls.Add(bestEntity.Url);
            cursor = bestIndex + bestEntity.DisplayText.Length;
        }
    }

    private static bool IsSafeEntityMatch(string text, int start, int length, string entityText)
    {
        var end = start + length;
        if (start > 0 && IsWordCharacter(text[start - 1]))
        {
            return false;
        }

        if (end < text.Length && IsWordCharacter(text[end]))
        {
            return false;
        }

        var isQuoted = IsWrappedInQuotes(text, start, end);
        if (length < 3 && !isQuoted)
        {
            return false;
        }

        if (!isQuoted
            && !entityText.Contains(' ', StringComparison.Ordinal)
            && CommonAmbiguousWords.Contains(entityText))
        {
            return false;
        }

        return true;
    }

    private static bool IsWordCharacter(char ch) => char.IsLetterOrDigit(ch);

    private static bool IsWrappedInQuotes(string text, int start, int end)
    {
        if (start <= 0 || end >= text.Length)
        {
            return false;
        }

        var before = text[start - 1];
        var after = text[end];
        return (before == '"' && after == '"')
               || (before == '\'' && after == '\'')
               || (before == '\u201C' && after == '\u201D')
               || (before == '\u2018' && after == '\u2019')
               || (before == '\u00AB' && after == '\u00BB');
    }

    private static (string Url, string Trailing) TrimBareUrlTrailingPunctuation(string raw)
    {
        var end = raw.Length;
        while (end > 0 && raw[end - 1] is '.' or ',' or ';' or ':' or '!' or '?' or ')')
        {
            if (raw[end - 1] == ')'
                && raw[..end].Count(ch => ch == '(') >= raw[..end].Count(ch => ch == ')'))
            {
                break;
            }

            end--;
        }

        return (raw[..end], raw[end..]);
    }

    private static string FormatBareUrlLabel(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url;
        }

        var host = uri.IdnHost;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            host = host[4..];
        }

        return host;
    }
}
