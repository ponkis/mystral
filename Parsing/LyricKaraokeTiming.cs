using Mystral.Models;

namespace Mystral.Parsing;

/// <summary>
/// Word timing for karaoke-style lyric highlighting. Only real word timing (enhanced
/// LRC) drives a word-by-word fill; line-timed lyrics carry no word timing, so they
/// light as a whole line rather than following a guess that drifts off the vocals.
/// </summary>
public static class LyricKaraokeTiming
{
    /// <summary>Timed words for the lead vocal, or empty when the line is only line-timed.</summary>
    public static IReadOnlyList<LyricWord> BuildMain(LyricLine line)
    {
        return SplitMultiWordEntries(line.Words);
    }

    /// <summary>Timed words for background vocals, or empty when they have no word timing.</summary>
    public static IReadOnlyList<LyricWord> BuildBackground(LyricLine line)
    {
        return line.HasBackground ? SplitMultiWordEntries(line.BackgroundWords) : [];
    }

    /// <summary>
    /// Splits text into untimed words (each but the last keeps a trailing space), for
    /// rendering a line that lights as a whole.
    /// </summary>
    public static IReadOnlyList<LyricWord> SplitUntimed(string text)
    {
        var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return tokens
            .Select((token, index) => new LyricWord(
                index < tokens.Length - 1 ? token + " " : token,
                TimeSpan.Zero,
                TimeSpan.Zero))
            .ToList();
    }

    /// <summary>Fill fraction (0..1) of a word at <paramref name="position"/>.</summary>
    public static double GetProgress(LyricWord word, TimeSpan position)
    {
        if (position <= word.Start)
        {
            return 0;
        }

        if (position >= word.End || word.End <= word.Start)
        {
            return 1;
        }

        return (position - word.Start).TotalMilliseconds / (word.End - word.Start).TotalMilliseconds;
    }

    /// <summary>
    /// Splits a timed entry that spans several words (one tag per phrase), dividing its
    /// time across the words by length.
    /// </summary>
    private static IReadOnlyList<LyricWord> SplitMultiWordEntries(IReadOnlyList<LyricWord> words)
    {
        if (!words.Any(word => word.Text.TrimEnd().Contains(' ')))
        {
            return words;
        }

        var result = new List<LyricWord>();
        foreach (var word in words)
        {
            var tokens = word.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length <= 1)
            {
                result.Add(word);
                continue;
            }

            var trailingSpace = word.Text.EndsWith(' ');
            var total = tokens.Sum(token => token.Length + 1.0);
            var duration = (word.End - word.Start).Ticks;
            var cumulative = 0.0;
            for (var i = 0; i < tokens.Length; i++)
            {
                var start = word.Start + TimeSpan.FromTicks((long)(duration * cumulative / total));
                cumulative += tokens[i].Length + 1.0;
                var end = word.Start + TimeSpan.FromTicks((long)(duration * cumulative / total));
                var text = i < tokens.Length - 1 || trailingSpace ? tokens[i] + " " : tokens[i];
                result.Add(new LyricWord(text, start, end));
            }
        }

        return result;
    }
}
