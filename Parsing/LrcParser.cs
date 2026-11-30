using System.Globalization;
using System.Text;
using Mystral.Models;

namespace Mystral.Parsing;

/// <summary>
/// Parses LRC lyrics, including enhanced-LRC word tags (<c>&lt;mm:ss.xx&gt;</c>) and
/// background vocals: parenthesized phrases and <c>[bg:...]</c> lines that follow a
/// timed line become that line's <see cref="LyricLine.BackgroundText"/>.
/// </summary>
public static class LrcParser
{
    private static readonly TimeSpan MinimumWordDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan EstimatedTimePerCharacter = TimeSpan.FromMilliseconds(80);

    public static IReadOnlyList<LyricLine> Parse(string? syncedLyrics)
    {
        if (string.IsNullOrWhiteSpace(syncedLyrics))
        {
            return [];
        }

        var lines = new List<LyricLine>();
        var previousLineStart = -1;
        foreach (var rawLine in syncedLyrics.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (TryParseBackgroundLine(rawLine, lines, previousLineStart))
            {
                continue;
            }

            var countBefore = lines.Count;
            ParseLine(rawLine, lines);
            if (lines.Count > countBefore)
            {
                previousLineStart = countBefore;
            }
        }

        return lines
            .OrderBy(line => line.Time)
            .ThenBy(line => line.Text)
            .ToList();
    }

    private static void ParseLine(string rawLine, List<LyricLine> lines)
    {
        if (string.IsNullOrWhiteSpace(rawLine))
        {
            return;
        }

        var stamps = new List<TimeSpan>();
        var cursor = 0;

        while (cursor < rawLine.Length && rawLine[cursor] == '[')
        {
            var close = rawLine.IndexOf(']', cursor);
            if (close < 0)
            {
                break;
            }

            var token = rawLine.Substring(cursor + 1, close - cursor - 1);
            if (TryParseTimestamp(token, out var time))
            {
                stamps.Add(time);
            }

            cursor = close + 1;
        }

        if (stamps.Count == 0)
        {
            return;
        }

        var content = rawLine[cursor..];
        foreach (var stamp in stamps)
        {
            var line = CreateLine(stamp, content);
            if (line is not null)
            {
                lines.Add(line);
            }
        }
    }

    private static LyricLine? CreateLine(TimeSpan stamp, string content)
    {
        var segments = ParseSegments(content, stamp, out var hasWordTags, out var end);
        var fullText = JoinText(segments);
        if (string.IsNullOrWhiteSpace(fullText))
        {
            return null;
        }

        var (main, background) = SplitBackground(segments);
        var mainText = JoinText(main);
        var backgroundText = JoinText(background);
        if (!HasLetterOrDigit(mainText) || !HasLetterOrDigit(backgroundText))
        {
            // A line that is entirely parenthetical (or has empty parentheses) stays a lead line.
            main = segments;
            mainText = fullText;
            background = [];
            backgroundText = string.Empty;
        }

        return new LyricLine(stamp, fullText)
        {
            MainText = mainText,
            BackgroundText = backgroundText,
            Words = hasWordTags ? ToWords(main) : [],
            BackgroundWords = hasWordTags ? ToWords(background) : [],
            End = end
        };
    }

    private static bool TryParseBackgroundLine(string rawLine, List<LyricLine> lines, int previousLineStart)
    {
        var trimmed = rawLine.Trim();
        if (!trimmed.StartsWith("[bg:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (previousLineStart < 0 || previousLineStart >= lines.Count)
        {
            return true;
        }

        var close = trimmed.LastIndexOf(']');
        var content = close > 4 ? trimmed[4..close] : trimmed[4..];
        for (var i = previousLineStart; i < lines.Count; i++)
        {
            var line = lines[i];
            var segments = StripParentheses(ParseSegments(content, line.Time, out var hasWordTags, out _));
            var text = JoinText(segments);
            if (!HasLetterOrDigit(text))
            {
                continue;
            }

            lines[i] = line with
            {
                BackgroundText = line.HasBackground ? $"{line.BackgroundText} {text}" : text,
                BackgroundWords = hasWordTags && (!line.HasBackground || line.BackgroundWords.Count > 0)
                    ? [.. AppendSpace(line.BackgroundWords), .. ToWords(segments)]
                    : []
            };
        }

        return true;
    }

    private sealed record Segment(string Text, TimeSpan Start, TimeSpan? End);

    /// <summary>
    /// Splits line content at enhanced-LRC <c>&lt;mm:ss.xx&gt;</c> tags. Text before the first
    /// tag starts at the line timestamp; a trailing tag with no text marks the line end.
    /// </summary>
    private static List<Segment> ParseSegments(
        string content,
        TimeSpan lineStart,
        out bool hasWordTags,
        out TimeSpan? lineEnd)
    {
        var pieces = new List<(string Text, TimeSpan Start)>();
        var current = new StringBuilder();
        var currentStart = lineStart;
        hasWordTags = false;
        lineEnd = null;

        var index = 0;
        while (index < content.Length)
        {
            if (content[index] == '<')
            {
                var close = content.IndexOf('>', index + 1);
                if (close > index
                    && TryParseTimestamp(content.Substring(index + 1, close - index - 1), out var tagTime))
                {
                    pieces.Add((current.ToString(), currentStart));
                    current.Clear();
                    currentStart = tagTime;
                    hasWordTags = true;
                    index = close + 1;
                    continue;
                }
            }

            current.Append(content[index]);
            index++;
        }

        pieces.Add((current.ToString(), currentStart));

        var segments = new List<Segment>();
        for (var i = 0; i < pieces.Count; i++)
        {
            var (text, start) = pieces[i];
            if (text.Length == 0)
            {
                continue;
            }

            TimeSpan? end = i + 1 < pieces.Count ? pieces[i + 1].Start : null;
            if (hasWordTags && end is null && !string.IsNullOrWhiteSpace(text))
            {
                var estimate = TimeSpan.FromTicks(EstimatedTimePerCharacter.Ticks * text.Trim().Length);
                end = start + (estimate < MinimumWordDuration ? MinimumWordDuration : estimate);
            }

            segments.Add(new Segment(text, start, end));
        }

        if (hasWordTags && string.IsNullOrWhiteSpace(pieces[^1].Text))
        {
            lineEnd = pieces[^1].Start;
        }

        return segments;
    }

    /// <summary>Moves parenthesized text into background segments, dividing timing by length.</summary>
    private static (List<Segment> Main, List<Segment> Background) SplitBackground(List<Segment> segments)
    {
        var main = new List<Segment>();
        var background = new List<Segment>();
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
                        // Background phrases are separate words from each other and from the lead.
                        background.Add(new Segment(" ", segment.Start, segment.End));
                    }

                    depth = c == '(' ? depth + 1 : depth - 1;
                    if (depth == 0)
                    {
                        main.Add(new Segment(" ", segment.Start, segment.End));
                    }
                }

                pieceStart = i + 1;
            }
        }

        return (main, background);
    }

    private static List<Segment> StripParentheses(List<Segment> segments)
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

    private static Segment Slice(Segment segment, int startOffset, int endOffset)
    {
        var text = segment.Text[startOffset..endOffset];
        if (segment.End is not { } end)
        {
            return segment with { Text = text };
        }

        var length = segment.Text.Length;
        var duration = end - segment.Start;
        return new Segment(
            text,
            segment.Start + TimeSpan.FromTicks(duration.Ticks * startOffset / length),
            segment.Start + TimeSpan.FromTicks(duration.Ticks * endOffset / length));
    }

    /// <summary>Concatenates segments, collapsing runs of whitespace into single spaces.</summary>
    private static string JoinText(IEnumerable<Segment> segments)
    {
        return CollapseWhitespace(string.Concat(segments.Select(segment => segment.Text)));
    }

    private static string CollapseWhitespace(string value)
    {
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

    /// <summary>
    /// Converts timed segments to words whose concatenated text equals the collapsed
    /// segment text. Untimed (whitespace-only) segments contribute only word breaks.
    /// </summary>
    private static IReadOnlyList<LyricWord> ToWords(List<Segment> segments)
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

            if (text.Length > 0 && segment.End is { } end)
            {
                words.Add(new LyricWord(text.ToString(), segment.Start, end));
            }
        }

        return words;
    }

    private static IEnumerable<LyricWord> AppendSpace(IReadOnlyList<LyricWord> words)
    {
        for (var i = 0; i < words.Count; i++)
        {
            var word = words[i];
            yield return i == words.Count - 1 && !word.Text.EndsWith(' ')
                ? word with { Text = word.Text + " " }
                : word;
        }
    }

    private static bool HasLetterOrDigit(string value)
    {
        return value.Any(char.IsLetterOrDigit);
    }

    private static bool TryParseTimestamp(string token, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        var colon = token.IndexOf(':');
        if (colon <= 0 || colon >= token.Length - 1)
        {
            return false;
        }

        if (!int.TryParse(token[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
        {
            return false;
        }

        if (!double.TryParse(token[(colon + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
        {
            return false;
        }

        time = TimeSpan.FromSeconds(minutes * 60 + seconds);
        return true;
    }
}
