using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mystral.Models;

namespace Mystral.Parsing;

internal sealed record ParsedLyricsPlus(
    IReadOnlyList<LyricLine> Lines,
    string Title,
    string Artist,
    string Album,
    double DurationSeconds,
    string SourceName,
    string SyncedLrcText,
    string PlainText);

/// <summary>
/// Parses structured multi-singer / word-timed lyric payloads returned by LyricsPlus v2
/// (<c>/v2/lyrics/get</c>), preserving Apple Music–style vocalist agent alignment,
/// syllable/word timings, and background vocals.
/// </summary>
internal static class LyricsPlusParser
{
    private static readonly TimeSpan FallbackSyllableDuration = TimeSpan.FromMilliseconds(250);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static ParsedLyricsPlus? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        LyricsPlusPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<LyricsPlusPayload>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }

        return ParsePayload(payload);
    }

    public static async Task<ParsedLyricsPlus?> ParseAsync(Stream stream, CancellationToken cancellationToken)
    {
        LyricsPlusPayload? payload;
        try
        {
            payload = await JsonSerializer.DeserializeAsync<LyricsPlusPayload>(stream, JsonOptions, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }

        return ParsePayload(payload);
    }

    private static ParsedLyricsPlus? ParsePayload(LyricsPlusPayload? payload)
    {
        if (payload?.Lyrics is null || payload.Lyrics.Count == 0)
        {
            return null;
        }

        if (string.Equals(payload.Type, "Static", StringComparison.OrdinalIgnoreCase)
            || string.Equals(payload.Type, "Unsynced", StringComparison.OrdinalIgnoreCase)
            || string.Equals(payload.Type, "None", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var agentTypes = BuildAgentTypeMap(payload.Metadata?.Agents);
        var entries = new List<(LyricLine Line, string? Agent)>(payload.Lyrics.Count);
        var hasPositiveTimestamp = false;

        foreach (var rawLine in payload.Lyrics)
        {
            var built = BuildLine(rawLine, out var lineHasPositiveTimestamp);
            if (built is null)
            {
                continue;
            }

            if (lineHasPositiveTimestamp)
            {
                hasPositiveTimestamp = true;
            }

            var agent = string.IsNullOrWhiteSpace(rawLine.Element?.Singer)
                ? null
                : rawLine.Element.Singer.Trim();
            entries.Add((built, agent));
        }

        if (entries.Count == 0)
        {
            return null;
        }

        // Reject responses that carry no real synchronization timestamps.
        if (entries.Count > 1 && !hasPositiveTimestamp)
        {
            return null;
        }

        // OrderBy is stable in .NET, preserving source order for identical timestamps.
        var ordered = entries
            .OrderBy(entry => entry.Line.Time)
            .ToList();

        var alignments = LyricVocalAlignmentResolver.Resolve(
            ordered.Select(entry => entry.Agent).ToList(),
            agentTypes);

        var lines = new List<LyricLine>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var line = ordered[i].Line;
            var alignment = alignments[i];
            lines.Add(alignment == line.Alignment ? line : line with { Alignment = alignment });
        }

        var metadata = payload.Metadata;
        var durationSeconds = ParseTotalDurationSeconds(metadata?.TotalDuration);
        var sourceName = FormatSourceName(metadata?.Source);
        var plainText = string.Join("\n", lines.Select(line => line.Text));
        var syncedLrcText = FormatLrc(lines);

        return new ParsedLyricsPlus(
            lines,
            metadata?.Title?.Trim() ?? string.Empty,
            metadata?.Artist?.Trim() ?? string.Empty,
            metadata?.Album?.Trim() ?? string.Empty,
            durationSeconds,
            sourceName,
            syncedLrcText,
            plainText);
    }

    private static LyricLine? BuildLine(LyricsPlusLine rawLine, out bool hasPositiveTimestamp)
    {
        hasPositiveTimestamp = rawLine.Time > 0;
        var lineTime = TimeSpan.FromMilliseconds(Math.Max(0, rawLine.Time));
        var lineEnd = rawLine.Duration > 0
            ? lineTime + TimeSpan.FromMilliseconds(rawLine.Duration)
            : (TimeSpan?)null;

        if (rawLine.Syllabus is { Count: > 0 })
        {
            var segments = new List<(SyllableSegment Segment, bool IsBackground)>(rawLine.Syllabus.Count);
            for (var i = 0; i < rawLine.Syllabus.Count; i++)
            {
                var syl = rawLine.Syllabus[i];
                if (string.IsNullOrEmpty(syl.Text))
                {
                    continue;
                }

                if (syl.Time > 0)
                {
                    hasPositiveTimestamp = true;
                }

                var start = TimeSpan.FromMilliseconds(Math.Max(0, syl.Time));
                TimeSpan end;
                if (syl.Duration > 0)
                {
                    end = start + TimeSpan.FromMilliseconds(syl.Duration);
                }
                else
                {
                    var nextStart = FindNextSyllableStart(rawLine.Syllabus, i + 1);
                    if (nextStart is { } next && next > start)
                    {
                        end = next;
                    }
                    else if (lineEnd is { } knownEnd && knownEnd > start)
                    {
                        end = knownEnd;
                    }
                    else
                    {
                        end = start + FallbackSyllableDuration;
                    }
                }

                segments.Add((new SyllableSegment(syl.Text, start, end), syl.IsBackground));
            }

            if (segments.Count > 0)
            {
                var hasExplicitBackground = segments.Any(item => item.IsBackground);
                List<SyllableSegment> mainSegments;
                List<SyllableSegment> bgSegments;

                if (hasExplicitBackground)
                {
                    mainSegments = segments.Where(item => !item.IsBackground).Select(item => item.Segment).ToList();
                    bgSegments = StripParentheses(
                        segments.Where(item => item.IsBackground).Select(item => item.Segment).ToList());
                }
                else
                {
                    var allSegments = segments.Select(item => item.Segment).ToList();
                    (mainSegments, bgSegments) = SplitParenthesizedBackground(allSegments);
                }

                var mainWords = ToWords(mainSegments);
                var bgWords = ToWords(bgSegments);
                var mainText = ConcatWords(mainWords);
                var bgText = ConcatWords(bgWords);

                if (!HasLetterOrDigit(mainText) && HasLetterOrDigit(bgText))
                {
                    // All-background / all-parenthetical line stays visible as lead text.
                    var allWords = ToWords(segments.Select(item => item.Segment).ToList());
                    var allText = ConcatWords(allWords);
                    if (!HasLetterOrDigit(allText))
                    {
                        return null;
                    }

                    return new LyricLine(lineTime, CollapseWhitespace(rawLine.Text) is { Length: > 0 } raw ? raw : allText)
                    {
                        MainText = allText,
                        Words = allWords,
                        End = lineEnd ?? allWords[^1].End
                    };
                }

                if (!HasLetterOrDigit(mainText))
                {
                    return null;
                }

                if (!HasLetterOrDigit(bgText))
                {
                    bgText = string.Empty;
                    bgWords = [];
                }

                var fullText = CollapseWhitespace(rawLine.Text);
                if (string.IsNullOrEmpty(fullText))
                {
                    fullText = bgText.Length > 0 ? $"{mainText} ({bgText})" : mainText;
                }

                return new LyricLine(lineTime, fullText)
                {
                    MainText = mainText,
                    BackgroundText = bgText,
                    Words = mainWords,
                    BackgroundWords = bgWords,
                    End = lineEnd
                };
            }
        }

        // Line-timed fallback (no word/syllable timing in payload).
        var text = CollapseWhitespace(rawLine.Text);
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var (plainMain, plainBg) = SplitPlainBackground(text);
        if (!HasLetterOrDigit(plainMain) || !HasLetterOrDigit(plainBg))
        {
            plainMain = text;
            plainBg = string.Empty;
        }

        return new LyricLine(lineTime, text)
        {
            MainText = plainMain,
            BackgroundText = plainBg,
            End = lineEnd
        };
    }

    private static TimeSpan? FindNextSyllableStart(IReadOnlyList<LyricsPlusSyllable> syllabus, int startIndex)
    {
        for (var i = startIndex; i < syllabus.Count; i++)
        {
            if (syllabus[i].Time > 0)
            {
                return TimeSpan.FromMilliseconds(syllabus[i].Time);
            }
        }

        return null;
    }

    private sealed record SyllableSegment(string Text, TimeSpan Start, TimeSpan End);

    private static (List<SyllableSegment> Main, List<SyllableSegment> Background) SplitParenthesizedBackground(
        List<SyllableSegment> segments)
    {
        var main = new List<SyllableSegment>();
        var background = new List<SyllableSegment>();
        var depth = 0;

        foreach (var segment in segments)
        {
            var text = segment.Text;
            var pieceStart = 0;
            for (var i = 0; i <= text.Length; i++)
            {
                var atEnd = i == text.Length;
                var c = atEnd ? '\0' : text[i];
                var isBoundary = c == '(' || (c == ')' && depth > 0);
                if (!atEnd && !isBoundary)
                {
                    continue;
                }

                if (i > pieceStart)
                {
                    var target = depth > 0 ? background : main;
                    target.Add(Slice(segment, pieceStart, i));
                }

                if (isBoundary)
                {
                    if (depth > 0)
                    {
                        background.Add(new SyllableSegment(" ", segment.Start, segment.End));
                    }

                    depth = c == '(' ? depth + 1 : depth - 1;
                    if (depth == 0)
                    {
                        main.Add(new SyllableSegment(" ", segment.Start, segment.End));
                    }
                }

                pieceStart = i + 1;
            }
        }

        return (main, background);
    }

    private static (string Main, string Background) SplitPlainBackground(string text)
    {
        var main = new StringBuilder(text.Length);
        var background = new StringBuilder();
        var depth = 0;

        foreach (var c in text)
        {
            if (c == '(')
            {
                if (depth > 0)
                {
                    background.Append(' ');
                }

                depth++;
                continue;
            }

            if (c == ')' && depth > 0)
            {
                depth--;
                if (depth == 0)
                {
                    main.Append(' ');
                    background.Append(' ');
                }

                continue;
            }

            if (depth > 0)
            {
                background.Append(c);
            }
            else
            {
                main.Append(c);
            }
        }

        return (CollapseWhitespace(main.ToString()), CollapseWhitespace(background.ToString()));
    }

    private static List<SyllableSegment> StripParentheses(List<SyllableSegment> segments)
    {
        return segments
            .Select(segment => segment with
            {
                Text = segment.Text
                    .Replace("(", string.Empty, StringComparison.Ordinal)
                    .Replace(")", string.Empty, StringComparison.Ordinal)
            })
            .ToList();
    }

    private static SyllableSegment Slice(SyllableSegment segment, int startOffset, int endOffset)
    {
        var text = segment.Text[startOffset..endOffset];
        var length = segment.Text.Length;
        var duration = segment.End - segment.Start;
        return new SyllableSegment(
            text,
            segment.Start + TimeSpan.FromTicks(duration.Ticks * startOffset / length),
            segment.Start + TimeSpan.FromTicks(duration.Ticks * endOffset / length));
    }

    private static IReadOnlyList<LyricWord> ToWords(List<SyllableSegment> segments)
    {
        var words = new List<LyricWord>();
        var pendingSpace = false;

        foreach (var segment in segments)
        {
            var text = new StringBuilder();
            foreach (var c in segment.Text)
            {
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = words.Count > 0 || text.Length > 0;
                    continue;
                }

                if (pendingSpace)
                {
                    if (text.Length > 0)
                    {
                        text.Append(' ');
                    }
                    else if (words.Count > 0 && !words[^1].Text.EndsWith(' '))
                    {
                        words[^1] = words[^1] with { Text = words[^1].Text + " " };
                    }

                    pendingSpace = false;
                }

                text.Append(c);
            }

            if (text.Length > 0)
            {
                var wordText = text.ToString();
                if (pendingSpace)
                {
                    wordText += " ";
                    pendingSpace = false;
                }

                words.Add(new LyricWord(wordText, segment.Start, segment.End));
            }
        }

        // Ensure the final word has no trailing space so ConcatWords matches MainText/BackgroundText.
        if (words.Count > 0 && words[^1].Text.EndsWith(' '))
        {
            words[^1] = words[^1] with { Text = words[^1].Text.TrimEnd() };
        }

        return words;
    }

    private static string ConcatWords(IReadOnlyList<LyricWord> words)
    {
        if (words.Count == 0)
        {
            return string.Empty;
        }

        return string.Concat(words.Select(word => word.Text)).Trim();
    }

    private static Dictionary<string, string?> BuildAgentTypeMap(Dictionary<string, LyricsPlusAgent>? agents)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (agents is null)
        {
            return map;
        }

        foreach (var (key, agent) in agents)
        {
            if (string.IsNullOrWhiteSpace(key) || agent is null)
            {
                continue;
            }

            var type = string.IsNullOrWhiteSpace(agent.Type) ? null : agent.Type.Trim();
            map[key.Trim()] = type;
            if (!string.IsNullOrWhiteSpace(agent.Alias))
            {
                map[agent.Alias.Trim()] = type;
            }
        }

        return map;
    }

    internal static double ParseTotalDurationSeconds(JsonElement? totalDuration)
    {
        if (totalDuration is not { } element)
        {
            return 0;
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var numeric))
        {
            if (numeric <= 0)
            {
                return 0;
            }

            // Values above 10 hours in seconds are millisecond durations.
            return numeric > 36000 ? numeric / 1000.0 : numeric;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return 0;
        }

        var raw = element.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0;
        }

        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSeconds))
        {
            return parsedSeconds > 36000 ? parsedSeconds / 1000.0 : Math.Max(0, parsedSeconds);
        }

        var parts = raw.Split(':');
        if (parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            return Math.Max(0, (minutes * 60) + seconds);
        }

        if (parts.Length == 3
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mins)
            && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var secs))
        {
            return Math.Max(0, (hours * 3600) + (mins * 60) + secs);
        }

        return 0;
    }

    private static string FormatSourceName(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return "LyricsPlus";
        }

        var trimmed = source.Trim();
        if (string.Equals(trimmed, "Apple", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Apple Music", StringComparison.OrdinalIgnoreCase))
        {
            return "LyricsPlus (Apple Music)";
        }

        if (string.Equals(trimmed, "LyricsPlus", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "lrc.red", StringComparison.OrdinalIgnoreCase))
        {
            return "LyricsPlus";
        }

        return $"LyricsPlus ({trimmed})";
    }

    private static string FormatLrc(IReadOnlyList<LyricLine> lines)
    {
        return string.Join("\n", lines.Select(line =>
        {
            var totalMinutes = Math.Max(0, (int)Math.Floor(line.Time.TotalMinutes));
            var seconds = Math.Max(0, line.Time.TotalSeconds - (totalMinutes * 60));
            return $"[{totalMinutes:00}:{seconds.ToString("00.00", CultureInfo.InvariantCulture)}]{line.Text}";
        }));
    }

    private static string CollapseWhitespace(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static bool HasLetterOrDigit(string value)
    {
        return value.Any(char.IsLetterOrDigit);
    }

    private sealed class LyricsPlusPayload
    {
        public string? Type { get; set; }
        public LyricsPlusMetadata? Metadata { get; set; }
        public List<LyricsPlusLine>? Lyrics { get; set; }
    }

    private sealed class LyricsPlusMetadata
    {
        public string? Source { get; set; }
        public string? Title { get; set; }
        public string? Artist { get; set; }
        public string? Album { get; set; }
        public JsonElement? TotalDuration { get; set; }
        public Dictionary<string, LyricsPlusAgent>? Agents { get; set; }
    }

    private sealed class LyricsPlusAgent
    {
        public string? Type { get; set; }
        public string? Name { get; set; }
        public string? Alias { get; set; }
    }

    private sealed class LyricsPlusLine
    {
        public double Time { get; set; }
        public double Duration { get; set; }
        public string? Text { get; set; }
        public List<LyricsPlusSyllable>? Syllabus { get; set; }
        public LyricsPlusElement? Element { get; set; }
    }

    private sealed class LyricsPlusSyllable
    {
        public double Time { get; set; }
        public double Duration { get; set; }
        public string? Text { get; set; }
        [JsonPropertyName("isBackground")]
        public bool IsBackground { get; set; }
    }

    private sealed class LyricsPlusElement
    {
        public string? Key { get; set; }
        public string? Singer { get; set; }
    }
}
