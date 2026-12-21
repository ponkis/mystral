using System.IO;
using System.Net.Http;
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
            Check.Sequence(new[] { Original with { MatchesRecording = true }, other }, YouTubeSearchService.Rank(Track, [other, Original, Original]));
            Check.Equal(other with { MatchesRecording = true }, YouTubeSearchService.Rank(Track with { Title = other.Title }, [Original, other])[0]);
        }
        var many = Enumerable.Range(1, 24).Select(i => Original with { Id = $"{i:D11}", Views = i });
        var ranked = YouTubeSearchService.Rank(Track, many);
        Check.Equal(15, ranked.Length);
        Check.Equal(24L, ranked[0].Views);
        var song = Track with { Artist = "J Dilla", Title = "Time: The Donut of the Heart" };
        Check.Empty(YouTubeSearchService.Rank(song, [Original with { Title = "Last Donut of the Night", Channel = "J Dilla" }]));
        Check.Empty(YouTubeSearchService.Rank(song, [Original with { Title = song.Title + " (PAL Pitched)", Channel = "J Dilla" }]));
    }

    public static void Album()
    {
        var track = Track with { Artist = "Lady Gaga — The Fame", Title = "Just Dance (feat. Colby O'Donis)" };
        var normalized = AudioDownloadService.NormalizeTrack(track);
        Check.Equal("Lady Gaga", normalized.Artist);
        Check.Equal("The Fame", normalized.Album);
        Check.Equal("Lady Gaga — Just Dance (feat. Colby O'Donis)", AudioDownloadService.FileName(track));
        using var client = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            if (request.RequestUri!.Host == "coverartarchive.org")
            {
                Check.Contains("correct", request.RequestUri.AbsolutePath);
                return Samples.JsonText("""{"images":[]}""");
            }
            return Samples.JsonText("""
                {"recordings":[{"id":"song","title":"Just Dance","length":180000,"score":100,
                 "artist-credit":[{"name":"Lady Gaga"}],"releases":[
                    {"id":"wrong","title":"The Mix","artist-credit":[{"name":"Various Artists"}]},
                    {"id":"correct","title":"The Fame","status":"Official"}]}]}
                """);
        }));
        using var music = new MusicBrainzService(client);
        using var lyrics = new LyricsService();
        var match = new DownloadMetadataService(music, lyrics).LookupAsync(track, default).GetAwaiter().GetResult();
        Check.Equal("The Fame", match?.Album);
        var missing = new DownloadMetadataService(music, lyrics).LookupAsync(
            normalized with { Album = "A different album" }, default).GetAwaiter().GetResult();
        Check.Null(missing);
        using var offline = new HttpClient(new FakeHttpMessageHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)));
        using var unavailable = new MusicBrainzService(offline);
        using var fallback = new HttpClient(new FakeHttpMessageHandler(request =>
        {
            if (request.RequestUri!.Host == "itunes.apple.com")
                return Samples.JsonText("""
                    {"results":[{"wrapperType":"track","kind":"song","trackName":"Just Dance",
                     "artistName":"Lady Gaga","collectionName":"The Fame","artworkUrl100":"https://art.test/100x100bb.jpg"}]}
                    """);
            var image = Samples.Bytes([1, 2, 3]);
            image.Content.Headers.ContentType = new("image/jpeg");
            return image;
        }));
        using var itunes = new ItunesCoverArtService(fallback);
        var backup = new DownloadMetadataService(unavailable, lyrics, itunes);
        var recovered = backup.LookupAsync(track, default).GetAwaiter().GetResult();
        Check.Equal("The Fame", recovered?.Album);
        Check.Equal(3, recovered?.CoverArtwork?.Length);
        Check.Null(backup.LookupAsync(normalized with { Album = "Unrelated" }, default).GetAwaiter().GetResult());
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
        Check.Equal(5, settings.ResultCount);
        Check.False(settings.TurboMode || settings.SaveAsWav);
        service.Save(service.Settings with { Downloads = settings with { ResultCount = 50 } });
        Check.Equal(15, service.Settings.Downloads.ResultCount);
        service.Save(service.Settings with { Downloads = settings with { ResultCount = 0 } });
        Check.Equal(1, service.Settings.Downloads.ResultCount);
        Check.True(settings.IsLibrary);
        var ffmpeg = Path.Combine(temp.Path, "ffmpeg.exe");
        File.WriteAllText(ffmpeg, "");
        var deno = Path.Combine(temp.Path, "deno.exe");
        File.WriteAllText(deno, "");
        Check.False(AudioDownloadService.CanDownload(settings with { TermsAccepted = true }));
        settings = settings with { TermsAccepted = true, FetchMetadata = true, FFmpegPath = ffmpeg,
            UseLibrary = true, Folder = temp.Path, TurboMode = true, ResultCount = 11, DenoPath = deno };
        Check.False(AudioDownloadService.CanDownload(settings with { DenoPath = "" }));
        Check.Equal(Path.Combine(temp.Path, "Mélody"), AudioDownloadService.Folder(settings, Track));
        Check.Equal(temp.Path, AudioDownloadService.Folder(settings with { UseLibrary = false }, Track));
        Check.Equal(temp.Path, AudioDownloadService.Folder(new DownloadSettings { Folder = temp.Path }, Track));
        service.Save(service.Settings with { Downloads = settings });
        Check.Equal(settings, new AppSettingsService(path, store).Settings.Downloads);
        Check.False(AudioDownloadService.CanDownload(settings with { LookupEnabled = false }));
        Check.False(AudioDownloadService.CanDownload(settings with { YtDlpPath = "" }));
        Check.Throws<InvalidOperationException>(() => AudioDownloadService.CreateStartInfo(settings, "-------&bad", temp.Path));
        var info = AudioDownloadService.CreateStartInfo(settings, Original.Id, temp.Path);
        Check.False(info.UseShellExecute);
        Check.True(info.Environment["PATH"]!.StartsWith(temp.Path + ";", StringComparison.OrdinalIgnoreCase));
        Check.True(info.ArgumentList.Contains("--no-playlist") && info.ArgumentList.Contains("--ignore-config"));
        Check.True(info.ArgumentList.Contains("bestaudio[vcodec=none]"));
        var convert = AudioDownloadService.Converter(settings, temp.Path);
        Check.True(convert.ArgumentList.Contains("-vn") && convert.ArgumentList.Contains("320k"));
        Check.Equal("audio.mp3", convert.ArgumentList.Last());
        var wave = AudioDownloadService.Converter(settings with { SaveAsWav = true }, temp.Path);
        Check.True(wave.ArgumentList.Contains("pcm_s16le"));
        Check.Equal("audio.wav", wave.ArgumentList.Last());
        Check.Equal("https://www.youtube.com/watch?v=" + Original.Id, info.ArgumentList.Last());
        service.Save(service.Settings with { Downloads = settings with { TermsAccepted = false } });
        Check.Equal("", service.Settings.Downloads.YtDlpPath);
        Check.False(service.Settings.Downloads.TurboMode);
        var source = Path.Combine(temp.Path, "source.mp3");
        var existing = Path.Combine(temp.Path, "Song.mp3");
        File.WriteAllText(source, "new");
        File.WriteAllText(existing, "old");
        Check.Equal(existing, AudioDownloadService.TargetPath(temp.Path, "Song.wav", ".mp3"));
        var saved = AudioDownloadService.SaveUnique(source, temp.Path, "Song.mp3");
        Check.Equal("Song (2).mp3", Path.GetFileName(saved));
        Check.Equal("old", File.ReadAllText(existing));
        Check.Equal("new", File.ReadAllText(saved));
        var safe = AudioDownloadService.SaveUnique(saved, temp.Path, @"..\evil/track");
        Check.Equal(temp.Path, Path.GetDirectoryName(safe));
    }

    public static void Fetch()
    {
        using var temp = TempDir.Create();
        var lyricsHandler = new FakeHttpMessageHandler(_ => Samples.JsonText("""
            {"id":1,"trackName":"The river","artistName":"Mélody","albumName":"River","duration":180,
             "instrumental":false,"plainLyrics":"A line","syncedLyrics":"[00:01.00]A line"}
            """));
        using var lyrics = new LyricsService(new HttpClient(lyricsHandler));
        using var music = new MusicBrainzService(new HttpClient(new FakeHttpMessageHandler(_ =>
            Samples.JsonText("""{"recordings":[]}"""))));
        var metadata = new DownloadMetadataService(music, lyrics);
        var path = Path.Combine(temp.Path, "test.wav");
        File.WriteAllBytes(path, Samples.PcmWave(TimeSpan.FromSeconds(3)));
        var savedAt = File.GetLastWriteTimeUtc(path);
        Check.False(metadata.FetchMetadataAsync(Track with { Album = "River" }, path, savedAt, default).GetAwaiter().GetResult());
        var tags = new AudioTagService().ReadAsync(path).GetAwaiter().GetResult();
        Check.Contains("A line", tags.UnsynchronizedLyrics);
        Check.Contains("[00:01.00]A line", tags.SynchronizedLyrics);
        var before = File.ReadAllBytes(path);
        var requests = lyricsHandler.Count;
        var preview = tags.Copy();
        preview.Genre = "Soul";
        preview.SynchronizedLyrics = "";
        Check.False(metadata.PopulateAsync(Track with { Album = "River" }, preview, default, refresh: true)
            .GetAwaiter().GetResult());
        Check.True(lyricsHandler.Count > requests);
        Check.Contains("A line", preview.SynchronizedLyrics);
        Check.Equal("Soul", preview.Genre);
        Check.True(before.SequenceEqual(File.ReadAllBytes(path)));
        var editor = new LibraryEditor(DownloadLibrary.Read(new FileInfo(path)), metadata, false);
        editor.EditorTabs.DataContext = preview;
        Check.Equal(2, editor.EditorTabs.Items.Count);
        editor.Close();
        var item = DownloadLibrary.Read(new FileInfo(path));
        var batch = new LibraryEditor(item, metadata, false, [item, item]);
        Check.Equal(Visibility.Collapsed, batch.LyricsTab.Visibility);
        Check.Equal(Visibility.Collapsed, batch.TitleField.Visibility);
        Check.Equal(Visibility.Visible, batch.AlbumArtistField.Visibility);
        Check.True(batch.SaveButton.IsEnabled && !batch.RemoveCover.IsEnabled);
        batch.Close();
        Check.Throws<IOException>(() => metadata.FetchMetadataAsync(Track with { Album = "River" }, path, DateTime.MinValue, default).GetAwaiter().GetResult());

        DownloadOutcome? reported = null;
        var operation = new DownloadOperation(Track, Original, metadata, (outcome, _) => reported = outcome);
        var existing = new DownloadSettings { SaveAsWav = true, FetchMetadata = true };
        operation.RunAsync(existing, temp.Path, "test", true, default).GetAwaiter().GetResult();
        Check.Equal(DownloadOutcome.Existing, reported);
        Check.Equal(path, operation.FilePath);
        Check.False(operation.CanFetch);
        var failure = new DownloadOperation(Track, Original, metadata, (outcome, _) => reported = outcome);
        failure.RunAsync(existing, temp.Path, "missing", false, default).GetAwaiter().GetResult();
        Check.Equal(DownloadOutcome.Failed, reported);
        Check.Null(failure.FilePath);
        Check.Equal(1, Directory.GetFiles(temp.Path).Length);
    }

    public static void Library()
    {
        using var temp = TempDir.Create();
        var settings = new DownloadSettings { Folder = temp.Path, UseLibrary = true };
        var folder = Directory.CreateDirectory(AudioDownloadService.Folder(settings, Track));
        var file = AudioDownloadService.TargetPath(folder.FullName, AudioDownloadService.FileName(Track), ".WAV", 2);
        var audio = Samples.PcmWave(TimeSpan.FromSeconds(3));
        File.WriteAllBytes(file, audio);
        File.WriteAllBytes(Path.Combine(temp.Path, "flat.wav"), audio);
        File.WriteAllBytes(Path.Combine(temp.Path, ".mystral-abc.wav"), audio);
        File.WriteAllBytes(Path.Combine(temp.Path, ".flat.123.mystral.wav"), audio);
        File.WriteAllBytes(Path.Combine(temp.Path, "other.flac"), audio);
        File.WriteAllBytes(Path.Combine(folder.CreateSubdirectory("deeper").FullName, "extra.wav"), audio);
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(temp.Path, ".mystral-abc")).FullName,
            "audio.wav"), audio);
        File.WriteAllText(Path.Combine(temp.Path, "broken.mp3"), "broken");
        var flat = DownloadLibrary.Scan(settings with { UseLibrary = false }, default);
        Check.Equal("flat", flat.Tracks.Single().Title);
        Check.Equal(1, flat.Skipped);
        var result = DownloadLibrary.Scan(settings, default);
        Check.Equal(2, result.Tracks.Count);
        var row = result.Tracks.Single(t => t.SourcePath == file);
        Check.Equal(Track.Artist, row.Artist);
        Check.Equal(Track.Title, row.Title);
        Check.True(row.Matches("RIVER") && row.Matches("(2).wav"));
        Check.False(row.Matches("unrelated"));
        Check.Throws<OperationCanceledException>(() => DownloadLibrary.Scan(settings, new CancellationToken(true)));

        var tags = new AudioTagService();
        var draft = tags.ReadAsync(file).GetAwaiter().GetResult();
        draft.Title = "Edited";
        draft.Artist = "New artist";
        draft.Album = "New album";
        draft.LyricsChanged = true;
        draft.UnsynchronizedLyrics = "Keep these lyrics";
        tags.ReplaceAsync(draft, row.SavedAt, default).GetAwaiter().GetResult();
        var edited = DownloadLibrary.Read(new FileInfo(file));
        Check.Equal("Edited", edited.Title);
        Check.Equal("New artist", edited.Artist);
        Check.True(edited.Matches("ALBUM"));
        Check.Equal("Keep these lyrics", tags.ReadAsync(file).GetAwaiter().GetResult().UnsynchronizedLyrics);
        File.SetLastWriteTimeUtc(file, edited.SavedAt.AddMinutes(-5));
        Check.Throws<IOException>(edited.CheckUnchanged);
        Check.Throws<IOException>(() => tags.ReplaceAsync(draft, edited.SavedAt, default).GetAwaiter().GetResult());
        Check.Equal(1, folder.GetFiles().Length);

        var image = Path.Combine(temp.Path, "new.png");
        File.WriteAllBytes(image, Samples.Png(4, 2, Enumerable.Repeat((byte)255, 32).ToArray()));
        var cover = ArtworkPicker.LoadAsync(new ImageArtworkLoader(), image, default).GetAwaiter().GetResult();
        Check.Equal(2, cover.Preview.PixelWidth);
        Check.Equal(2, cover.Preview.PixelHeight);
        var overrides = new BurnTrackDraft
        {
            SourcePath = "", Album = "New album", Year = "2025", Artist = "  ",
            Title = "Never shared", TrackNumber = "15", CoverArtwork = cover, CoverArtworkChanged = true
        };
        foreach (var entry in DownloadLibrary.Scan(settings, default).Tracks)
        {
            var original = tags.ReadAsync(entry.SourcePath).GetAwaiter().GetResult();
            var updated = original.Copy();
            Check.True(DownloadLibrary.ApplySharedEdits(updated, overrides));
            tags.ReplaceAsync(updated, entry.SavedAt, default).GetAwaiter().GetResult();
            var reread = tags.ReadAsync(entry.SourcePath).GetAwaiter().GetResult();
            Check.Equal(original.Title, reread.Title);
            Check.Equal(original.TrackNumber, reread.TrackNumber);
            Check.Equal(original.Artist, reread.Artist);
            Check.Equal(original.UnsynchronizedLyrics, reread.UnsynchronizedLyrics);
            Check.Equal("2025", reread.Year);
            Check.NotNull(reread.CoverArtwork);
            Check.NotNull(DownloadLibrary.Read(new FileInfo(entry.SourcePath)).Cover);
            reread.CoverArtwork = null;
            reread.CoverArtworkChanged = true;
            tags.ReplaceAsync(reread, File.GetLastWriteTimeUtc(entry.SourcePath), default).GetAwaiter().GetResult();
            Check.Null(tags.ReadAsync(entry.SourcePath).GetAwaiter().GetResult().CoverArtwork);
        }

        var panel = new LibraryPanel();
        var frame = new System.Windows.Threading.DispatcherFrame();
        Task? load = null;
        bool showedWheel = false;
        panel.Dispatcher.InvokeAsync(async () =>
        {
            load = panel.LoadFolderAsync(settings);
            showedWheel = panel.Busy.Visibility == Visibility.Visible;
            try { await load; }
            finally { frame.Continue = false; }
        });
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        load!.GetAwaiter().GetResult();
        Check.True(showedWheel);
        Check.Equal(Visibility.Collapsed, panel.Busy.Visibility);
        panel.Measure(new Size(432, 310));
        panel.Arrange(new Rect(0, 0, 432, 310));
        panel.UpdateLayout();
        Check.Equal(2, panel.Tracks.Items.Count);
        Check.True(panel.Tracks.IsReadOnly && !panel.Actions.IsEnabled);
        Check.True(panel.RefreshButton.IsEnabled && !panel.EditButton.IsEnabled && !panel.DeleteButton.IsEnabled);
        Check.Equal(Loc.Get("Refresh"), panel.RefreshButton.ToolTip);
        var center = panel.RefreshButton.TranslatePoint(new Point(22, 25), panel.PillShell);
        Check.True(Math.Abs(center.X - panel.PillShell.ActualWidth / 2) < 1);
        Check.True(panel.PillShell.Data.FillContains(center));
        Check.Equal(System.Windows.Controls.DataGridSelectionMode.Extended, panel.Tracks.SelectionMode);
        panel.Tracks.SelectAll();
        Check.Equal(2, panel.Tracks.SelectedItems.Count);
        Check.True(panel.Actions.IsEnabled && !panel.RevealButton.IsEnabled);
        Check.True(panel.EditButton.IsEnabled && panel.DeleteButton.IsEnabled && panel.RefreshButton.IsEnabled);
        Check.Equal(Loc.Get("Selected", 2), panel.PathText.Text);
        panel.SearchBox.Text = "Edited";
        Check.Equal(1, panel.Tracks.SelectedItems.Count);
        Check.True(panel.RevealButton.IsEnabled);
        Check.Equal(1, panel.Tracks.Items.Count);
        panel.Tracks.SelectedIndex = 0;
        Check.True(panel.Actions.IsEnabled);
        Check.Equal(file, panel.PathText.Text);
        panel.SearchBox.Text = "nothing here";
        Check.Equal(0, panel.Tracks.Items.Count);
        Check.False(panel.Actions.IsEnabled);
        Check.True(panel.RefreshButton.IsEnabled);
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
        using var lyrics = new LyricsService();
        var metadata = new DownloadMetadataService(music, lyrics);
        DownloadOperation Create(MediaSnapshot track, YouTubeMatch video) => new(track, video, metadata, (_, _) => { });
        var window = new DownloadWindow(Track, [Original], search, Create, store, () => { });
        Check.Equal(DownloadWindow.DownloadRowHeight + 2, window.Results.Height);
        var row = new DownloadRow(Original, null);
        window.Results.Items.Add(row);
        window.Results.SelectedIndex = 0;
        Check.False(window.Download.IsEnabled);
        Check.Equal("Download", window.Title);
        Check.Equal(Visibility.Visible, window.SetupNotice.Visibility);
        var progress = new DownloadProgressWindow(row, store.Settings.Downloads, temp.Path, "sample", Create(Track, Original));
        Check.Equal(22d, progress.Progress.Bar.Height);
        progress.Symbol.Start();
        progress.Symbol.Start(fetching: true);
        progress.Symbol.Finish(true);
        progress.Symbol.Finish(false);
        progress.Close();
        var turbo = new TurboDownloadWindow(System.Windows.Media.Colors.CornflowerBlue, new PlaybackAccentEffect(), Create(Track, Original));
        var floating = (System.Windows.Controls.DockPanel)turbo.Content;
        Check.Null(floating.Background);
        Check.Equal(2, floating.Children.Count);
        Check.True(turbo.Message.Effect is TextOutlineEffect);
        foreach (var tint in new[] { System.Windows.Media.Colors.DarkBlue, System.Windows.Media.Colors.OrangeRed })
        {
            turbo.SetTint(tint);
            var fill = ((System.Windows.Media.SolidColorBrush)turbo.Message.Foreground).Color;
            Check.True(Math.Min(fill.R, Math.Min(fill.G, fill.B)) >= 160);
        }
        turbo.Close();
        window.Close();
        var list = new DownloadWindow(Track, Enumerable.Repeat(Original, 15).ToArray(), search, Create, store, () => { });
        Check.Equal(3 * DownloadWindow.DownloadRowHeight + 2, list.Results.Height);
        list.Close();
    }
}
