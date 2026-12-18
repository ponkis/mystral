namespace Mystral.Models;

public sealed class BurnTrackDraft
{
    public const int MaxTitleLength = 256;
    public const int MaxArtistLength = 256;
    public const int MaxAlbumLength = 256;
    public const int MaxGenreLength = 128;
    public const int MaxYearLength = 4;
    public const int MaxTrackNumberLength = 4;
    public const int MaxTrackTotalLength = 4;
    public const int MaxTrackValue = 9999;
    public const int MaxLyricsLength = 1_000_000;

    public required string SourcePath { get; init; }
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string AlbumArtist { get; set; } = string.Empty;
    public int Rating { get; set; }
    public int ArtistRating { get; set; }
    public int AlbumRating { get; set; }
    internal int OriginalRating { get; init; }
    internal BurnTrackDraft Copy() => (BurnTrackDraft)MemberwiseClone();

    public string Genre { get; set; } = string.Empty;
    public string Year { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public string TrackNumber { get; set; } = string.Empty;
    public string TrackTotal { get; set; } = string.Empty;
    public string UnsynchronizedLyrics { get; set; } = string.Empty;
    public string SynchronizedLyrics { get; set; } = string.Empty;
    public string Isrc { get; init; } = string.Empty;
    public TimeSpan Duration { get; init; }
    public ArtworkAsset? CoverArtwork { get; set; }
    public ArtworkAsset? DiscArtwork { get; set; }
    internal bool CoverArtworkWasCropped { get; init; }
    internal bool CoverArtworkChanged { get; set; }
    internal bool DiscArtworkChanged { get; set; }
    internal bool LyricsChanged { get; set; }
    internal ATL.PictureInfo.PIC_TYPE? CoverArtworkOriginalType { get; init; }
    internal byte[]? CoverArtworkOriginalData { get; set; }
}
