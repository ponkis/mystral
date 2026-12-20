using System.IO;
using System.Windows;
using Mystral.Controls;
using Mystral.Models;
using Mystral.Services;
using Mystral.Views;

namespace Mystral.Tests;

internal static class DownloadTests
{
    private static readonly MediaSnapshot Track = MediaSnapshot.Empty with
    {
        HasSession = true, Artist = "Mélody", Title = "The river", Duration = TimeSpan.FromMinutes(3)
    };
    private static readonly YouTubeMatch Original = new("abcdefg-123", "The river", "Melody", 1234,
        Track.Duration, true);

    public static void Matches()
    {
        var parsed = YouTubeSearchService.Parse("""
            <script>var ytInitialData = {"contents":[
              {"videoRenderer":{"videoId":"abcdefg-123","title":{"runs":[{"text":"The river"}]},
              "ownerText":{"runs":[{"text":"Melody"}]},"viewCountText":{"simpleText":"1,234 views"},
              "lengthText":{"simpleText":"3:00"},"ownerBadges":[{"style":"BADGE_STYLE_TYPE_VERIFIED_ARTIST"}]}},
              {"videoRenderer":{"videoId":"bad&id=1234"}},{"playlistRenderer":{}}
            ]};</script>
            """);
        Check.Equal(Original, parsed.Single());
        Check.Empty(YouTubeSearchService.Rank(Track, [Original with { Verified = false }]));
        Check.Empty(YouTubeSearchService.Rank(Track, [Original with { Channel = "Another" }]));
        Check.Empty(YouTubeSearchService.Rank(Track, [Original with { Duration = TimeSpan.FromHours(1) }]));
        foreach (var variant in new[] { "live", "cover", "remix", "slowed", "sped-up", "lyric video" })
        {
            var other = Original with { Id = "abcdfgh_123", Title = "The river (" + variant + ")", Views = 10000000 };
            Check.Empty(YouTubeSearchService.Rank(Track, [other]));
            Check.Sequence(new[] { Original, other }, YouTubeSearchService.Rank(Track, [other, Original, Original]));
            Check.Equal(other, YouTubeSearchService.Rank(Track with { Title = other.Title }, [Original, other])[0]);
        }
        var many = Enumerable.Range(1, 24).Select(i => Original with { Id = $"{i:D11}", Views = i });
        var ranked = YouTubeSearchService.Rank(Track, many);
        Check.Equal(15, ranked.Length);
        Check.Equal(24L, ranked[0].Views);
    }

    public static void Audio()
    {
        using var temp = TempDir.Create();
        var store = new MemorySecureCredentialStore();
        var path = Path.Combine(temp.Path, "settings.json");
        var service = new AppSettingsService(path, store);
        Check.False(service.Settings.Downloads.LookupEnabled);
        var settings = new DownloadSettings { LookupEnabled = true, YtDlpPath = Environment.ProcessPath! };
        Check.False(AudioDownloadService.CanDownload(settings));
        Check.Throws<InvalidOperationException>(() => AudioDownloadService.CreateStartInfo(settings, Original.Id, temp.Path));
        settings = settings with { TermsAccepted = true, FetchMetadata = true };
        service.Save(service.Settings with { Downloads = settings });
        Check.Equal(settings, new AppSettingsService(path, store).Settings.Downloads);
        Check.False(AudioDownloadService.CanDownload(settings with { LookupEnabled = false }));
        Check.False(AudioDownloadService.CanDownload(settings with { YtDlpPath = "" }));
        Check.Throws<InvalidOperationException>(() => AudioDownloadService.CreateStartInfo(settings, "-------&bad", temp.Path));
        var info = AudioDownloadService.CreateStartInfo(settings, Original.Id, temp.Path);
        Check.False(info.UseShellExecute);
        Check.True(info.ArgumentList.Contains("--no-playlist") && info.ArgumentList.Contains("--ignore-config"));
        Check.True(info.ArgumentList.Contains("bestaudio[ext=m4a][acodec^=mp4a][vcodec=none]"));
        Check.Equal("https://www.youtube.com/watch?v=" + Original.Id, info.ArgumentList.Last());
        service.Save(service.Settings with { Downloads = settings with { TermsAccepted = false } });
        Check.Equal("", service.Settings.Downloads.YtDlpPath);
        var source = Path.Combine(temp.Path, "source.m4a");
        var existing = Path.Combine(temp.Path, "Song.m4a");
        File.WriteAllText(source, "new");
        File.WriteAllText(existing, "old");
        var saved = AudioDownloadService.SaveUnique(source, temp.Path, "Song.m4a");
        Check.Equal("Song (2).m4a", Path.GetFileName(saved));
        Check.Equal("old", File.ReadAllText(existing));
        Check.Equal("new", File.ReadAllText(saved));
        var safe = AudioDownloadService.SaveUnique(saved, temp.Path, @"..\evil/track");
        Check.Equal(temp.Path, Path.GetDirectoryName(safe));
    }

    public static void Windows()
    {
        var pill = new PlaybackPill();
        Check.Equal(Visibility.Collapsed, pill.DownloadButton.Visibility);
        pill.LyricsButton.Visibility = Visibility.Visible;
        pill.ShowDownload(true);
        pill.Measure(new Size(328, 51));
        pill.Arrange(new Rect(0, 0, 328, 51));
        pill.UpdateLayout();
        Check.True(pill.DownloadButton.ActualWidth >= 20);
        Check.Equal(164d, pill.PlayPauseButton.TranslatePoint(new Point(22, 25), pill).X);
        pill.ShowDownload(false);
        Check.Equal(25d, pill.InfoButton.Width);

        using var temp = TempDir.Create();
        using var search = new YouTubeSearchService();
        using var music = new MusicBrainzService();
        var store = new AppSettingsService(Path.Combine(temp.Path, "settings.json"), new MemorySecureCredentialStore());
        var window = new DownloadWindow(Track, [Original], search, music, store, () => { });
        var row = new DownloadRow(Original, null);
        window.Results.Items.Add(row);
        window.Results.SelectedIndex = 0;
        Check.False(window.Download.IsEnabled);
        Check.Equal(Visibility.Visible, window.SetupNotice.Visibility);
        var progress = new DownloadProgressWindow(row, Track, store.Settings.Downloads, temp.Path, "sample", music);
        progress.Close();
        window.Close();
    }
}
