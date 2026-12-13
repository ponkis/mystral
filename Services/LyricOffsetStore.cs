using System.Globalization;
using System.IO;
using System.Text.Json;
using Mystral.Configuration;

namespace Mystral.Services;

/// <summary>
/// Persists per-track synced-lyric timing offsets in local storage and provides
/// normalization, formatting, parsing, and timeline-offset helpers.
/// Positive offsets delay lyrics (for lyrics appearing too early); negative
/// offsets advance lyrics (for lyrics lagging behind the audio).
/// </summary>
public sealed class LyricOffsetStore
{
    public const double MinOffsetSeconds = -60.0;
    public const double MaxOffsetSeconds = 60.0;
    public const double StepSeconds = 0.25;
    public const int MaxEntries = 2000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly object _gate = new();
    private Dictionary<string, OffsetEntry>? _entries;

    public LyricOffsetStore()
        : this(Path.Combine(AppMetadata.LocalApplicationDataDirectory, "lyric-offsets.json"))
    {
    }

    internal LyricOffsetStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public TimeSpan GetOffset(string? trackKey)
    {
        if (string.IsNullOrWhiteSpace(trackKey))
        {
            return TimeSpan.Zero;
        }

        lock (_gate)
        {
            var entries = EnsureLoaded();
            return entries.TryGetValue(trackKey.Trim(), out var entry)
                ? NormalizeOffset(TimeSpan.FromSeconds(entry.OffsetSeconds))
                : TimeSpan.Zero;
        }
    }

    public void SetOffset(string? trackKey, TimeSpan offset)
    {
        if (string.IsNullOrWhiteSpace(trackKey))
        {
            return;
        }

        var normalizedKey = trackKey.Trim();
        var normalizedOffset = NormalizeOffset(offset);
        var seconds = normalizedOffset.TotalSeconds;

        lock (_gate)
        {
            var entries = EnsureLoaded();
            if (Math.Abs(seconds) < 0.0005)
            {
                if (!entries.Remove(normalizedKey))
                {
                    return;
                }
            }
            else
            {
                entries[normalizedKey] = new OffsetEntry
                {
                    Key = normalizedKey,
                    OffsetSeconds = seconds,
                    UpdatedUtc = DateTimeOffset.UtcNow
                };

                TrimOldestEntries(entries);
            }

            SaveEntries(entries);
        }
    }

    public static TimeSpan NormalizeOffset(TimeSpan offset)
    {
        var seconds = Math.Clamp(offset.TotalSeconds, MinOffsetSeconds, MaxOffsetSeconds);
        // Round to millisecond precision to avoid IEEE-754 accumulation artifacts.
        var rounded = Math.Round(seconds * 1000.0, MidpointRounding.AwayFromZero) / 1000.0;
        if (Math.Abs(rounded) < 0.0005)
        {
            return TimeSpan.Zero;
        }

        return TimeSpan.FromSeconds(rounded);
    }

    public static TimeSpan StepOffset(TimeSpan current, int stepCount)
    {
        if (stepCount == 0)
        {
            return NormalizeOffset(current);
        }

        // Snap small floating increments cleanly onto exact 0.25s steps when stepping.
        var nextSeconds = current.TotalSeconds + (stepCount * StepSeconds);
        var snappedQuarter = Math.Round(nextSeconds / StepSeconds, MidpointRounding.AwayFromZero) * StepSeconds;
        if (Math.Abs(nextSeconds - snappedQuarter) < 0.001)
        {
            nextSeconds = snappedQuarter;
        }

        return NormalizeOffset(TimeSpan.FromSeconds(nextSeconds));
    }

    /// <summary>
    /// Translates raw playback position into the lyric-timeline lookup position
    /// for the active offset. Negative values are preserved so delayed early
    /// lines wait until the track reaches their shifted start time.
    /// </summary>
    public static TimeSpan ApplyOffsetToPlaybackPosition(TimeSpan playbackPosition, TimeSpan offset)
    {
        return playbackPosition - offset;
    }

    /// <summary>
    /// Translates a lyric line timestamp into the target playback seek position
    /// for the active offset.
    /// </summary>
    public static TimeSpan GetSeekTarget(TimeSpan lyricTimestamp, TimeSpan offset)
    {
        return lyricTimestamp + offset;
    }

    public static bool TryParseOffsetText(string? text, out TimeSpan offset)
    {
        offset = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.EndsWith("s", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^1].Trim();
        }

        if (trimmed.Length == 0)
        {
            return false;
        }

        // Support either '.' or ',' as a decimal separator if unambiguous.
        var invariantCandidate = trimmed;
        if (invariantCandidate.Contains(',', StringComparison.Ordinal)
            && !invariantCandidate.Contains('.', StringComparison.Ordinal))
        {
            invariantCandidate = invariantCandidate.Replace(',', '.');
        }

        if (!double.TryParse(
                invariantCandidate,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var seconds)
            && !double.TryParse(
                trimmed,
                NumberStyles.Float,
                CultureInfo.CurrentCulture,
                out seconds))
        {
            return false;
        }

        if (double.IsNaN(seconds) || double.IsInfinity(seconds))
        {
            return false;
        }

        offset = NormalizeOffset(TimeSpan.FromSeconds(seconds));
        return true;
    }

    public static string FormatOffsetText(TimeSpan offset, bool includeUnitSuffix = true)
    {
        var normalized = NormalizeOffset(offset);
        var seconds = normalized.TotalSeconds;
        var unit = includeUnitSuffix ? "s" : string.Empty;

        if (Math.Abs(seconds) < 0.0005)
        {
            return $"0.00{unit}";
        }

        var sign = seconds > 0 ? "+" : "-";
        var formattedMagnitude = Math.Abs(seconds).ToString("0.00#", CultureInfo.InvariantCulture);
        return $"{sign}{formattedMagnitude}{unit}";
    }

    private Dictionary<string, OffsetEntry> EnsureLoaded()
    {
        if (_entries is not null)
        {
            return _entries;
        }

        var loaded = new Dictionary<string, OffsetEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                var items = JsonSerializer.Deserialize<List<OffsetEntry>>(json);
                if (items is not null)
                {
                    foreach (var item in items)
                    {
                        if (item is null || string.IsNullOrWhiteSpace(item.Key))
                        {
                            continue;
                        }

                        var normalized = NormalizeOffset(TimeSpan.FromSeconds(item.OffsetSeconds));
                        if (normalized == TimeSpan.Zero)
                        {
                            continue;
                        }

                        var key = item.Key.Trim();
                        loaded[key] = new OffsetEntry
                        {
                            Key = key,
                            OffsetSeconds = normalized.TotalSeconds,
                            UpdatedUtc = item.UpdatedUtc == default
                                ? DateTimeOffset.UtcNow
                                : item.UpdatedUtc
                        };
                    }

                    TrimOldestEntries(loaded);
                }
            }
        }
        catch
        {
            loaded.Clear();
        }

        _entries = loaded;
        return _entries;
    }

    private static void TrimOldestEntries(Dictionary<string, OffsetEntry> entries)
    {
        if (entries.Count <= MaxEntries)
        {
            return;
        }

        var toRemove = entries.Values
            .OrderBy(static entry => entry.UpdatedUtc)
            .ThenBy(static entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Take(entries.Count - MaxEntries)
            .Select(static entry => entry.Key)
            .ToList();

        foreach (var key in toRemove)
        {
            entries.Remove(key);
        }
    }

    private void SaveEntries(Dictionary<string, OffsetEntry> entries)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath)!;
            Directory.CreateDirectory(directory);
            var ordered = entries.Values
                .OrderByDescending(static entry => entry.UpdatedUtc)
                .ToList();
            var temporaryPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, JsonSerializer.Serialize(ordered, JsonOptions));
                File.Move(temporaryPath, _filePath, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(temporaryPath))
                    {
                        File.Delete(temporaryPath);
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
            // Keep playback uninterrupted if disk writes fail.
        }
    }

    private sealed class OffsetEntry
    {
        public string Key { get; set; } = string.Empty;
        public double OffsetSeconds { get; set; }
        public DateTimeOffset UpdatedUtc { get; set; }
    }
}
