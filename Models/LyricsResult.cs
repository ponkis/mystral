namespace Mystral.Models;

/// <summary>
/// Horizontal vocal alignment for a synchronized lyric line, mirroring Apple Music's
/// multi-singer layout: primary/group/untagged vocals align left; secondary/opposing
/// soloists align right.
/// </summary>
public enum LyricVocalAlignment
{
    Primary,
    Secondary
}

/// <summary>
/// A synchronized lyric line. <see cref="Text"/> is the full line as written (with
/// any enhanced-LRC word tags or singer markers removed); <see cref="MainText"/> and
/// <see cref="BackgroundText"/> split lead vocals from background vocals, which are
/// either parenthesized phrases, an enhanced-LRC <c>[bg:...]</c> line, or explicit
/// background-vocal syllables.
/// </summary>
public sealed record LyricLine(TimeSpan Time, string Text)
{
    private readonly string? _mainText;

    public string MainText
    {
        get => _mainText ?? Text;
        init => _mainText = value;
    }

    public string BackgroundText { get; init; } = string.Empty;

    /// <summary>Word timings for <see cref="MainText"/> from enhanced LRC or TTML/LyricsPlus; empty when only line-timed.</summary>
    public IReadOnlyList<LyricWord> Words { get; init; } = [];

    /// <summary>Word timings for <see cref="BackgroundText"/> from enhanced LRC or TTML/LyricsPlus; empty when only line-timed.</summary>
    public IReadOnlyList<LyricWord> BackgroundWords { get; init; } = [];

    /// <summary>The end of the sung phrase when the source states it.</summary>
    public TimeSpan? End { get; init; }

    /// <summary>Vocalist side alignment for multi-singer tracks.</summary>
    public LyricVocalAlignment Alignment { get; init; } = LyricVocalAlignment.Primary;

    public bool HasBackground => !string.IsNullOrWhiteSpace(BackgroundText);

    public bool IsSecondaryVocal => Alignment == LyricVocalAlignment.Secondary;

    public bool HasWordTiming => Words.Count > 0 || BackgroundWords.Count > 0;
}

/// <summary>
/// One timed word or syllable of a lyric line. <see cref="Text"/> carries a trailing
/// space when a word break follows, so concatenating a line's words rebuilds its text.
/// </summary>
public sealed record LyricWord(string Text, TimeSpan Start, TimeSpan End);

public sealed record LyricsTrackInfo(
    string TrackName,
    string ArtistName,
    string AlbumName,
    double Duration,
    string SourceName);

public sealed record LyricsResult(
    LyricsStatus Status,
    IReadOnlyList<LyricLine> SyncedLines,
    IReadOnlyList<string> PlainLines,
    string Message,
    LyricsTrackInfo? TrackInfo = null,
    string? SyncedText = null,
    string? PlainText = null,
    LoadingStatusIcon StatusIcon = LoadingStatusIcon.None)
{
    public static LyricsResult Empty { get; } = new(LyricsStatus.Empty, [], [], Loc.Get("LyricsWillAppearWhenATrackIs"));
    public static LyricsResult Loading { get; } = new(LyricsStatus.Loading, [], [], Loc.Get("LookingForLyrics"));
    public static LyricsResult Instrumental { get; } = new(LyricsStatus.Instrumental, [], [], Loc.Get("InstrumentalTrack"));
    public static LyricsResult NotFound { get; } = new(LyricsStatus.NotFound, [], [], Loc.Get("NoLyricsFound"), StatusIcon: LoadingStatusIcon.Warning);

    public LoadingStatusIcon EffectiveStatusIcon =>
        StatusIcon != LoadingStatusIcon.None
            ? StatusIcon
            : Status switch
            {
                LyricsStatus.NotFound => LoadingStatusIcon.Warning,
                LyricsStatus.Error => LoadingStatusIcon.Error,
                _ => LoadingStatusIcon.None
            };

    public bool HasSecondaryVocals => SyncedLines.Any(line => line.IsSecondaryVocal);

    public bool HasWordTiming => SyncedLines.Any(line => line.HasWordTiming);

    public static LyricsResult Synced(
        IReadOnlyList<LyricLine> lines,
        LyricsTrackInfo? trackInfo = null,
        string? sourceText = null,
        string? plainText = null)
    {
        return new LyricsResult(
            LyricsStatus.Synced,
            lines,
            [],
            Loc.Get("SyncedLyrics"),
            trackInfo,
            SyncedText: sourceText,
            PlainText: plainText);
    }

    public static LyricsResult Plain(
        IReadOnlyList<string> lines,
        LyricsTrackInfo? trackInfo = null,
        string? sourceText = null)
    {
        return new LyricsResult(
            LyricsStatus.Plain,
            [],
            lines,
            Loc.Get("UnsyncedLyrics"),
            trackInfo,
            PlainText: sourceText);
    }

    public static LyricsResult InstrumentalWithInfo(LyricsTrackInfo? trackInfo)
    {
        return new LyricsResult(LyricsStatus.Instrumental, [], [], Loc.Get("InstrumentalTrack"), trackInfo);
    }

    public static LyricsResult TimedOut(string? message = null)
    {
        return new LyricsResult(LyricsStatus.Error, [], [], message ?? Loc.Get("LyricsTimedOut"), StatusIcon: LoadingStatusIcon.Warning);
    }

    public static LyricsResult Error(string message, LoadingStatusIcon statusIcon = LoadingStatusIcon.Error)
    {
        return new LyricsResult(LyricsStatus.Error, [], [], message, StatusIcon: statusIcon);
    }
}
