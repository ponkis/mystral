using System.Globalization;
using System.Text;
using Mystral.Models;

namespace Mystral.Parsing;

/// <summary>
/// Parses LRC lyrics, including enhanced-LRC word tags (<c>&lt;mm:ss.xx&gt;</c>),
/// background vocals (parenthesized phrases and <c>[bg:...]</c> lines), and multi-singer
/// vocalist markers (<c>v1:</c>/<c>v2:</c>, <c>[v1:]</c>/<c>[v2:]</c>, <c>{1}</c>/<c>{2}</c>/<c>{B}</c>,
/// and multi-voice <c>M:</c>/<c>F:</c>/<c>D:</c>).
/// </summary>
public static class LrcParser
{
    private static readonly TimeSpan MinimumWordDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan EstimatedTimePerCharacter = TimeSpan.FromMilliseconds(80);

    private sealed record ParsedEntry(LyricLine Line, string? Agent);

    public static IReadOnlyList<LyricLine> Parse(string? syncedLyrics)
    {
        if (string.IsNullOrWhiteSpace(syncedLyrics))
        {
            return [];
        }

        var rawLines = syncedLyrics.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var allowSingleLetterMarkers = HasMultiSingerSingleLetterMarkers(rawLines);
        var entries = new List<ParsedEntry>();
        var previousLineStart = -1;
        foreach (var rawLine in rawLines)
        {
            if (TryParseBackgroundLine(rawLine, entries, previousLineStart))
            {
                continue;
            }

            var countBefore = entries.Count;
            ParseLine(rawLine, entries, allowSingleLetterMarkers);
            if (entries.Count > countBefore)
            {
                previousLineStart = countBefore;
            }
        }

        var ordered = entries
            .OrderBy(entry => entry.Line.Time)
            .ThenBy(entry => entry.Line.Text)
            .ToList();

        var alignments = LyricVocalAlignmentResolver.Resolve(
            ordered.Select(entry => entry.Agent).ToList());

        var result = new List<LyricLine>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var line = ordered[i].Line;
            var alignment = alignments[i];
            result.Add(alignment == line.Alignment ? line : line with { Alignment = alignment });
        }

        return result;
    }

    private static void ParseLine(string rawLine, List<ParsedEntry> entries, bool allowSingleLetterMarkers)
    {
        if (string.IsNullOrWhiteSpace(rawLine))
        {
            return;
        }

        var stamps = new List<TimeSpan>();
        var cursor = 0;
        string? bracketAgent = null;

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
            else if (stamps.Count > 0 && TryParseBracketedAgentToken(token, out var parsedAgent))
            {
                bracketAgent = parsedAgent;
            }

            cursor = close + 1;
        }

        if (stamps.Count == 0)
        {
            return;
        }

        var content = rawLine[cursor..];
        var agent = bracketAgent;
        if (TryExtractLeadingAgent(content, allowSingleLetterMarkers, out var inlineAgent, out var strippedContent))
        {
            agent ??= inlineAgent;
            content = strippedContent;
        }

        foreach (var stamp in stamps)
        {
            var line = CreateLine(stamp, content);
            if (line is not null)
            {
                entries.Add(new ParsedEntry(line, agent));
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

    private static bool TryParseBackgroundLine(string rawLine, List<ParsedEntry> entries, int previousLineStart)
    {
        var trimmed = rawLine.Trim();
        if (!trimmed.StartsWith("[bg:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (previousLineStart < 0 || previousLineStart >= entries.Count)
        {
            return true;
        }

        var close = trimmed.LastIndexOf(']');
        var content = close > 4 ? trimmed[4..close] : trimmed[4..];
        for (var i = previousLineStart; i < entries.Count; i++)
        {
            var entry = entries[i];
            var line = entry.Line;
            var segments = StripParentheses(ParseSegments(content, line.Time, out var hasWordTags, out _));
            var text = JoinText(segments);
            if (!HasLetterOrDigit(text))
            {
                continue;
            }

            entries[i] = entry with
            {
                Line = line with
                {
                    BackgroundText = line.HasBackground ? $"{line.BackgroundText} {text}" : text,
                    BackgroundWords = hasWordTags && (!line.HasBackground || line.BackgroundWords.Count > 0)
                        ? [.. AppendSpace(line.BackgroundWords), .. ToWords(segments)]
                        : []
                }
            };
        }

        return true;
    }

    private static bool HasMultiSingerSingleLetterMarkers(string[] rawLines)
    {
        HashSet<char>? markers = null;
        foreach (var rawLine in rawLines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            var cursor = 0;
            var hasTimestamp = false;
            while (cursor < rawLine.Length && rawLine[cursor] == '[')
            {
                var close = rawLine.IndexOf(']', cursor);
                if (close < 0)
                {
                    break;
                }

                if (TryParseTimestamp(rawLine.Substring(cursor + 1, close - cursor - 1), out _))
                {
                    hasTimestamp = true;
                }

                cursor = close + 1;
            }

            if (!hasTimestamp)
            {
                continue;
            }

            if (TryMatchSingleLetterMarker(rawLine.AsSpan(cursor), out var marker, out _))
            {
                markers ??= [];
                markers.Add(marker);
                if (markers.Count >= 2)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryExtractLeadingAgent(
        string content,
        bool allowSingleLetterMarkers,
        out string? agent,
        out string remainder)
    {
        agent = null;
        remainder = content;
        var span = content.AsSpan().TrimStart();
        if (span.IsEmpty)
        {
            return false;
        }

        // Bracketed voice tag with leading whitespace, e.g. "[v1:] Hello" or "[v1 & v2:] Hello"
        if (span[0] == '[')
        {
            var close = span.IndexOf(']');
            if (close > 1 && TryParseBracketedAgentToken(span[1..close].ToString(), out var parsedBracket))
            {
                agent = parsedBracket;
                remainder = span[(close + 1)..].ToString();
                return true;
            }
        }

        // Duet LRC curly-brace tag, e.g. "{1} Hello", "{2} Hello", "{B} Hello"
        if (span[0] == '{')
        {
            var close = span.IndexOf('}');
            if (close > 1 && close <= 4)
            {
                var inner = span[1..close].Trim();
                if (IsDuetBraceAgent(inner))
                {
                    agent = inner.ToString();
                    remainder = span[(close + 1)..].ToString();
                    return true;
                }
            }
        }

        // Unambiguous bare voice prefix, e.g. "v1:", "v2:", "v1000:", "v2000:", "voice1:", "v1 & v2:"
        if (TryMatchVoicePrefix(span, out var voiceAgent, out var consumed))
        {
            agent = voiceAgent;
            remainder = span[consumed..].ToString();
            return true;
        }

        // Guarded classic LRC single-letter marker: "M: ", "F: ", "D: ", "B: "
        if (allowSingleLetterMarkers && TryMatchSingleLetterMarker(span, out var letter, out var letterConsumed))
        {
            agent = letter.ToString();
            remainder = span[letterConsumed..].ToString();
            return true;
        }

        return false;
    }

    private static bool TryParseBracketedAgentToken(string token, out string agent)
    {
        agent = string.Empty;
        var trimmed = token.Trim();
        if (trimmed.EndsWith(':'))
        {
            trimmed = trimmed[..^1].TrimEnd();
        }

        if (!IsVoiceAgentIdentifier(trimmed.AsSpan()))
        {
            return false;
        }

        agent = trimmed;
        return true;
    }

    private static bool TryMatchVoicePrefix(ReadOnlySpan<char> span, out string agent, out int consumed)
    {
        agent = string.Empty;
        consumed = 0;
        var colon = span.IndexOf(':');
        if (colon < 2 || colon > 24)
        {
            return false;
        }

        var candidate = span[..colon].Trim();
        if (!IsVoiceAgentIdentifier(candidate))
        {
            return false;
        }

        var afterColon = colon + 1;
        if (afterColon < span.Length && span[afterColon] == ':')
        {
            return false;
        }

        agent = candidate.ToString();
        consumed = afterColon;
        return true;
    }

    private static bool IsVoiceAgentIdentifier(ReadOnlySpan<char> candidate)
    {
        if (candidate.IsEmpty)
        {
            return false;
        }

        // Combined voice tags like "v1 & v2", "v1+v2", "v1: & v2"
        var separator = candidate.IndexOfAny('&', '+');
        if (separator > 0)
        {
            var left = candidate[..separator].Trim().TrimEnd(':');
            var right = candidate[(separator + 1)..].Trim().TrimEnd(':');
            return IsSingleVoiceIdentifier(left) && IsSingleVoiceIdentifier(right);
        }

        return IsSingleVoiceIdentifier(candidate);
    }

    private static bool IsSingleVoiceIdentifier(ReadOnlySpan<char> token)
    {
        if (token.Length < 2)
        {
            return false;
        }

        if ((token[0] is 'v' or 'V') && AllAsciiDigits(token[1..]))
        {
            return true;
        }

        if (token.StartsWith("voice", StringComparison.OrdinalIgnoreCase)
            && token.Length > 5
            && AllAsciiDigits(token[5..]))
        {
            return true;
        }

        return false;
    }

    private static bool IsDuetBraceAgent(ReadOnlySpan<char> inner)
    {
        if (inner.Length == 1 && (inner[0] is 'b' or 'B' or 'd' or 'D'))
        {
            return true;
        }

        return AllAsciiDigits(inner);
    }

    private static bool TryMatchSingleLetterMarker(ReadOnlySpan<char> raw, out char marker, out int consumed)
    {
        marker = '\0';
        consumed = 0;
        var span = raw.TrimStart();
        if (span.Length < 3 || span[1] != ':')
        {
            return false;
        }

        var letter = char.ToUpperInvariant(span[0]);
        if (letter is not ('M' or 'F' or 'D' or 'B'))
        {
            return false;
        }

        if (!char.IsWhiteSpace(span[2]) && span[2] != '<')
        {
            return false;
        }

        marker = letter;
        consumed = 2;
        return true;
    }

    private static bool AllAsciiDigits(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
        {
            return false;
        }

        foreach (var c in span)
        {
            if (c < '0' || c > '9')
            {
                return false;
            }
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
