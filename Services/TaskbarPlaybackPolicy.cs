using System.Windows;
using Microsoft.Win32;
using Mystral.Models;

namespace Mystral.Services;

public enum TaskbarPlaybackGlyph
{
    Previous,
    Play,
    Pause,
    Next
}

public enum TaskbarPlaybackTheme
{
    Dark,
    Light,
    HighContrast
}

public sealed record TaskbarPlaybackButtonState(
    bool IsVisible,
    bool IsEnabled,
    string Description,
    TaskbarPlaybackGlyph Glyph);

public sealed record TaskbarPlaybackState(
    TaskbarPlaybackButtonState Previous,
    TaskbarPlaybackButtonState PlayPause,
    TaskbarPlaybackButtonState Next);

public static class TaskbarPlaybackPolicy
{
    private const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string SystemUsesLightThemeValue = "SystemUsesLightTheme";

    public static TaskbarPlaybackState FromSnapshot(MediaSnapshot? snapshot)
    {
        var active = snapshot is { HasSession: true };
        var canPrevious = active && snapshot!.CanPrevious;
        var canPlayPause = active && (snapshot!.CanPlay || snapshot.CanPause);
        var canNext = active && snapshot!.CanNext;
        var isPlaying = active && snapshot!.IsPlaying;

        return new TaskbarPlaybackState(
            Previous: new TaskbarPlaybackButtonState(
                IsVisible: active,
                IsEnabled: canPrevious,
                Description: Loc.Get("Previous"),
                Glyph: TaskbarPlaybackGlyph.Previous),
            PlayPause: new TaskbarPlaybackButtonState(
                IsVisible: active,
                IsEnabled: canPlayPause,
                Description: isPlaying ? Loc.Get("Pause") : Loc.Get("Play"),
                Glyph: isPlaying ? TaskbarPlaybackGlyph.Pause : TaskbarPlaybackGlyph.Play),
            Next: new TaskbarPlaybackButtonState(
                IsVisible: active,
                IsEnabled: canNext,
                Description: Loc.Get("Next"),
                Glyph: TaskbarPlaybackGlyph.Next));
    }

    public static TaskbarPlaybackTheme DetectTaskbarTheme()
    {
        if (SystemParameters.HighContrast)
        {
            return TaskbarPlaybackTheme.HighContrast;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeSubKey);
            if (key?.GetValue(SystemUsesLightThemeValue) is int systemUsesLightTheme)
            {
                return ResolveTheme(highContrast: false, systemUsesLightTheme: systemUsesLightTheme != 0);
            }
        }
        catch
        {
        }

        return TaskbarPlaybackTheme.Dark;
    }

    public static TaskbarPlaybackTheme ResolveTheme(bool highContrast, bool? systemUsesLightTheme)
    {
        if (highContrast)
        {
            return TaskbarPlaybackTheme.HighContrast;
        }

        return systemUsesLightTheme == true
            ? TaskbarPlaybackTheme.Light
            : TaskbarPlaybackTheme.Dark;
    }
}
