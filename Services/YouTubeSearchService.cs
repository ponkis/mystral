using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

internal sealed record YouTubeMatch(string Id, string Title, string Channel, long Views, TimeSpan Duration, bool Verified)
{
    public bool MatchesRecording { get; init; }
    public string ViewLabel => Loc.Get("YouTubeViews", Views);
    public string Length => Duration.ToString(Duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
}

internal sealed class YouTubeSearchService : IDisposable
{
    private readonly HttpClient _client = new(new HttpClientHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(12),
        MaxResponseContentBufferSize = 6 * 1024 * 1024
    };

    public void Dispose() => _client.Dispose();

    public async Task<YouTubeMatch[]> SearchAsync(MediaSnapshot track, CancellationToken token)
    {
        var query = Uri.EscapeDataString($"{track.Artist} {track.Title}".Trim());
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://www.youtube.com/results?hl=en&sp=EgIQAQ%253D%253D&search_query={query}");
        request.Headers.UserAgent.ParseAdd(AppMetadata.UserAgent);
        using var response = await _client.SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var page = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return Rank(track, Parse(page));
    }

    public async Task<BitmapSource?> ThumbnailAsync(string id, CancellationToken token)
    {
        if (!ValidId(id)) return null;
        try
        {
            var bytes = await _client.GetByteArrayAsync($"https://i.ytimg.com/vi/{id}/mqdefault.jpg", token)
                .ConfigureAwait(false);
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 320;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; } // A missing thumbnail needn't hide a result.
    }

    internal static bool ValidId(string id) => Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z");

    internal static List<YouTubeMatch> Parse(string page)
    {
        var marker = Regex.Match(page, @"(?:var\s+ytInitialData|window\[""ytInitialData""\])\s*=\s*(?=\{)");
        if (!marker.Success) throw new InvalidDataException();
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(page[(marker.Index + marker.Length)..]));
        using var json = JsonDocument.ParseValue(ref reader);
        var videos = new List<YouTubeMatch>();
        Visit(json.RootElement);
        return videos;

        void Visit(JsonElement node)
        {
            if (node.ValueKind == JsonValueKind.Array)
                foreach (var item in node.EnumerateArray()) Visit(item);
            if (node.ValueKind != JsonValueKind.Object) return;
            if (!node.TryGetProperty("videoRenderer", out var video))
            {
                foreach (var property in node.EnumerateObject()) Visit(property.Value);
                return;
            }

            var id = Text(video, "videoId");
            var title = Text(video, "title");
            var channel = Text(video, "ownerText");
            if (channel.Length == 0) channel = Text(video, "longBylineText");
            var views = Text(video, "viewCountText");
            var digits = string.Concat(views.TakeWhile(c => char.IsAsciiDigit(c) || c == ',')).Replace(",", "");
            if (!ValidId(id) || title.Length == 0 || channel.Length == 0
                || !long.TryParse(digits, out var count)
                || !TimeSpan.TryParseExact(Text(video, "lengthText"), [@"m\:ss", @"h\:mm\:ss"],
                    CultureInfo.InvariantCulture, out var duration) || duration <= TimeSpan.Zero) return;
            var verified = video.TryGetProperty("ownerBadges", out var badges)
                && badges.GetRawText().Contains("BADGE_STYLE_TYPE_VERIFIED", StringComparison.Ordinal);
            videos.Add(new(id, title, channel, count, duration, verified));
        }

        static string Text(JsonElement video, string name)
        {
            if (!video.TryGetProperty(name, out var value)) return "";
            if (value.ValueKind == JsonValueKind.String) return value.GetString()!.Trim();
            if (value.ValueKind != JsonValueKind.Object) return "";
            if (value.TryGetProperty("simpleText", out var simple)) return simple.ToString().Trim();
            return value.TryGetProperty("runs", out var runs) && runs.ValueKind == JsonValueKind.Array
                ? string.Concat(runs.EnumerateArray().Select(run =>
                    run.TryGetProperty("text", out var text) ? text.ToString() : "")).Trim() : "";
        }
    }

    private static readonly string[] Variants =
    [
        @"\blive\b", @"\bcover\b", @"\bremix(?:ed)?\b", @"\bslowed\b",
        @"\bsped\s*up\b", @"\blyrics?\b", @"\b(?:pitched|tribute|karaoke|reaction|breakdown|instrumental)\b"
    ];

    internal static YouTubeMatch[] Rank(MediaSnapshot track, IEnumerable<YouTubeMatch> videos)
    {
        static string Normalize(string value)
        {
            var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            return Regex.Replace(Regex.Replace(decomposed, @"\p{Mn}", ""), @"[^\p{L}\p{N}]+", " ").Trim();
        }

        static double Coverage(string expected, string actual)
        {
            var words = expected.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var found = actual.Split(' ').ToHashSet();
            return words.Length == 0 ? 0 : (double)words.Count(found.Contains) / words.Length;
        }

        var title = Normalize(MusicBrainzService.StripFeaturingQualifier(track.Title));
        var artist = Normalize(LastFmMetadataCleaner.CleanArtistName(track.Artist, track.Album));
        if (title.Length == 0) return [];
        var ranked = videos.DistinctBy(v => v.Id).Select(video =>
        {
            var name = Normalize(video.Title);
            var uploader = Normalize(video.Channel);
            var knownArtist = artist.Length > 0;
            var titleFit = Coverage(title, name);
            var artistFit = Coverage(artist, name + " " + uploader);
            var channelFit = Coverage(artist, uploader);
            var delta = Math.Abs((track.Duration - video.Duration).TotalSeconds);
            var timed = track.Duration > TimeSpan.Zero;
            var unexpected = Variants.Count(pattern => Regex.IsMatch(name, pattern) && !Regex.IsMatch(title, pattern));
            var missing = Variants.Count(pattern => Regex.IsMatch(title, pattern) && !Regex.IsMatch(name, pattern));
            var score = 45 * titleFit + 20 * artistFit + 12 * channelFit
                + (timed ? 15 - Math.Min(35, delta * 0.75) : 0)
                + (video.Verified ? 9 : 0) + Math.Min(10, Math.Log10(1 + (double)video.Views) * 1.4)
                + (uploader.EndsWith(" topic") || name.Contains("official audio") ? 5 : 0)
                - 40 * (unexpected + missing);
            var relevant = titleFit >= 0.8 && (!knownArtist || artistFit >= 0.5)
                && (!timed || delta <= Math.Max(60, track.Duration.TotalSeconds * 0.4));
            var exact = relevant && titleFit == 1 && unexpected == 0 && missing == 0
                && (knownArtist ? artistFit >= 0.75 : timed && delta <= 5 && video.Verified)
                && (!timed || delta <= Math.Max(15, track.Duration.TotalSeconds * 0.1));
            var trusted = exact && (video.Verified || video.Views >= 10_000 || channelFit == 1 && uploader.EndsWith(" topic"));
            return (video: video with { MatchesRecording = exact }, score, relevant, trusted);
        }).Where(item => item.relevant).OrderByDescending(item => item.trusted)
          .ThenByDescending(item => item.score).Take(15).ToArray();
        return ranked.Length > 0 && ranked[0].trusted ? ranked.Select(item => item.video).ToArray() : [];
    }
}
