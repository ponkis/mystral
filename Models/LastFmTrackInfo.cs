namespace Mystral.Models;

public sealed record LastFmTrackInfo(
    string TrackName,
    string ArtistName,
    string Url,
    string AlbumName,
    TimeSpan Duration);

public sealed record LastFmTrackQuery(
    string TrackName,
    string ArtistName,
    string AlbumName);

public sealed record LastFmRelatedArtist(
    string Name,
    string Url);

public sealed record LastFmTrackEnrichment(
    string TrackName,
    string ArtistName,
    string Url,
    long Listeners,
    long PlayCount,
    long? UserPlayCount,
    string Summary,
    IReadOnlyList<string> Tags);

public sealed record LastFmArtistEnrichment(
    string ArtistName,
    string Url,
    long Listeners,
    long PlayCount,
    long? UserPlayCount,
    string Summary,
    IReadOnlyList<string> Tags,
    IReadOnlyList<LastFmRelatedArtist> SimilarArtists);

public sealed record LastFmAlbumEnrichment(
    string AlbumName,
    string ArtistName,
    string Url,
    long Listeners,
    long PlayCount,
    long? UserPlayCount,
    string Summary,
    IReadOnlyList<string> Tags);

public sealed record LastFmSubmitResult(bool IsSuccess, string Message)
{
    public static LastFmSubmitResult Success(string message) => new(true, message);
    public static LastFmSubmitResult Failure(string message) => new(false, message);
}

public sealed record LastFmValidationResult(bool IsSuccess, string Message)
{
    public static LastFmValidationResult Success { get; } = new(true, Loc.Get("LastFmAPIKeyAndUsernameVerified"));
}
