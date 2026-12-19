using System.Globalization;
using System.IO;

namespace Mystral.Models;

/// <summary>Track order belongs to the disc. Sorting and filtering only change its view.</summary>
internal sealed class BurnDisc
{
    private readonly Dictionary<BurnTrackDraft, BurnTrackDraft> _originals;
    private readonly HashSet<BurnTrackDraft> _ownArt = [];
    private readonly List<BurnTrackDraft> _tracks;

    public BurnTrackDraft Details { get; }
    public IReadOnlyList<BurnTrackDraft> Tracks => _tracks;

    public BurnDisc(IEnumerable<BurnTrackDraft> tracks)
    {
        _tracks = tracks.OrderBy(t => int.TryParse(t.TrackNumber, out var n) && n > 0 ? n : int.MaxValue)
            .ThenBy(t => Path.GetFileName(t.SourcePath), StringComparer.CurrentCultureIgnoreCase).ToList();
        if (_tracks.Count is < 2 or > GlobeBurnShareRequest.MaximumTrackCount)
            throw new InvalidDataException(Loc.Get("SelectBetween2AndTracks", GlobeBurnShareRequest.MaximumTrackCount));

        _originals = _tracks.ToDictionary(t => t, t => t.Copy());
        string Common(Func<BurnTrackDraft, string> select)
        {
            var values = _tracks.Select(select).Where(v => v.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            return values.Length == 1 ? values[0] : "";
        }

        var albumArtist = Common(t => t.AlbumArtist);
        if (albumArtist.Length == 0) albumArtist = Common(t => t.Artist);
        Details = new BurnTrackDraft
        {
            SourcePath = "",
            Album = Common(t => t.Album),
            Artist = albumArtist.Length > 0 ? albumArtist : "Various Artists",
            Genre = Common(t => t.Genre),
            Year = Common(t => t.Year),
            TrackTotal = _tracks.Count.ToString(CultureInfo.InvariantCulture),
            Duration = TimeSpan.FromSeconds(_tracks.Sum(t => t.Duration.TotalSeconds)),
            CoverArtwork = _tracks.FirstOrDefault(t => t.CoverArtwork != null)?.CoverArtwork,
            DiscArtwork = _tracks.FirstOrDefault(t => t.DiscArtwork != null)?.DiscArtwork
        };
        AdoptRatings();
        var compilation = _tracks.Select(t => t.Album).Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any();
        foreach (var track in _tracks)
        {
            if (track.Album.Length == 0) track.Album = Details.Album;
            if (track.Genre.Length == 0) track.Genre = Details.Genre;
            if (track.Year.Length == 0) track.Year = Details.Year;
            track.AlbumArtist = Details.Artist;
            SetSharedArtwork(track, !compilation || track.CoverArtwork == null && track.DiscArtwork == null);
        }
        Renumber();
    }

    // Generated playlist positions are not evidence of a recording's
    // original release. Use the source numbers during automatic lookup.
    public MusicBrainzTrackQuery ImportQuery(BurnTrackDraft track) =>
        MusicBrainzTrackQuery.FromDraft(_originals[track]);

    public void ReconcileFetchedData(bool overwrite)
    {
        string Resolve(string original, Func<BurnTrackDraft, string> selector)
        {
            if (!overwrite && original.Length > 0) return original;
            var values = _tracks.Select(selector).Where(v => v.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            return values.Length == 1 ? values[0] : original;
        }

        Details.Album = Resolve(Details.Album, t => t.Album);
        Details.Year = Resolve(Details.Year, t => t.Year);
        Details.Genre = Resolve(Details.Genre, t => t.Genre);
        if (Details.Artist == "Various Artists" || overwrite)
            Details.Artist = Resolve(Details.Artist == "Various Artists" ? "" : Details.Artist, t => t.Artist);
        if (Details.Artist.Length == 0) Details.Artist = "Various Artists";
        AdoptRatings(overwrite);
        foreach (var track in _tracks)
        {
            track.AlbumArtist = Details.Artist;
            if (SharesArtwork(track)) SetSharedArtwork(track, true);
        }
    }

    private void AdoptRatings(bool overwrite = false)
    {
        if ((overwrite || Details.AlbumRating == 0) && Details.Album.Length != 0)
            Details.AlbumRating = _tracks.FirstOrDefault(t => t.Album == Details.Album && t.AlbumRating > 0)?.AlbumRating ?? Details.AlbumRating;
        if (overwrite || Details.ArtistRating == 0)
            Details.ArtistRating = _tracks.FirstOrDefault(t => t.Artist == Details.Artist && t.ArtistRating > 0)?.ArtistRating ?? Details.ArtistRating;
    }

    public bool SharesArtwork(BurnTrackDraft track) => !_ownArt.Contains(track);

    public void SetSharedArtwork(BurnTrackDraft track, bool shared)
    {
        if (shared) _ownArt.Remove(track);
        else _ownArt.Add(track);
        var source = shared ? Details : _originals[track];
        track.CoverArtwork = source.CoverArtwork;
        track.DiscArtwork = source.DiscArtwork;
    }

    public void DetachArtwork(BurnTrackDraft track) => _ownArt.Add(track);

    // Propagate only fields actually changed in the CD editor. Different song
    // artists and any per-track edits to unrelated fields survive.
    public void ApplyChanges(BurnTrackDraft before)
    {
        foreach (var t in _tracks)
        {
            if (before.Album != Details.Album) t.Album = Details.Album;
            if (before.Artist != Details.Artist) t.AlbumArtist = Details.Artist;
            if (before.Year != Details.Year) t.Year = Details.Year;
            if (before.Genre != Details.Genre) t.Genre = Details.Genre;
            if (before.AlbumRating != Details.AlbumRating && t.Album == Details.Album)
                t.AlbumRating = Details.AlbumRating;
            if (before.ArtistRating != Details.ArtistRating && t.Artist == Details.Artist)
                t.ArtistRating = Details.ArtistRating;
            if (SharesArtwork(t)) SetSharedArtwork(t, true);
        }
    }

    public bool MoveTo(BurnTrackDraft track, int target)
    {
        var index = _tracks.IndexOf(track);
        if (index < 0 || target < 0 || target >= _tracks.Count || target == index) return false;
        _tracks.RemoveAt(index);
        _tracks.Insert(target, track);
        Renumber();
        return true;
    }

    private void Renumber()
    {
        for (var i = 0; i < _tracks.Count; i++)
        {
            _tracks[i].TrackNumber = (i + 1).ToString(CultureInfo.InvariantCulture);
            _tracks[i].TrackTotal = Details.TrackTotal;
        }
    }

    public void PrepareForSave()
    {
        foreach (var t in _tracks)
        {
            var old = _originals[t];
            t.CoverArtworkChanged = old.CoverArtwork != t.CoverArtwork;
            t.DiscArtworkChanged = old.DiscArtwork != t.DiscArtwork;
            t.LyricsChanged = old.SynchronizedLyrics != t.SynchronizedLyrics
                || old.UnsynchronizedLyrics != t.UnsynchronizedLyrics;
        }
    }
}
