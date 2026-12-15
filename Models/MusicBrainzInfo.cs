namespace Mystral.Models;

public sealed record MusicBrainzArtistCredit(
    string ArtistId,
    string Name,
    string JoinPhrase);

public sealed record MusicBrainzExternalLink(
    string Label,
    string Url,
    string Category);

public sealed record MusicBrainzRating(
    double Value,
    int VotesCount);

public sealed record MusicBrainzCreditEntry(
    string Role,
    string ArtistId,
    string ArtistName,
    IReadOnlyList<string> Attributes);

public sealed record MusicBrainzWorkSummary(
    string WorkId,
    string Title,
    string Type,
    IReadOnlyList<string> Languages,
    IReadOnlyList<string> Iswcs,
    IReadOnlyList<MusicBrainzCreditEntry> Credits,
    string WikipediaUrl = "",
    string WikidataUrl = "");

public sealed record MusicBrainzReleaseReference(
    string ReleaseId,
    string ReleaseGroupId,
    string Title,
    string Date,
    string PrimaryType,
    string Status);

public sealed record MusicBrainzTrackDetails(
    string RecordingId,
    string Annotation,
    MusicBrainzRating? Rating,
    IReadOnlyList<MusicBrainzCreditEntry> Credits,
    IReadOnlyList<MusicBrainzWorkSummary> Works,
    IReadOnlyList<MusicBrainzReleaseReference> Releases,
    IReadOnlyList<MusicBrainzExternalLink> ExternalLinks,
    string WikipediaUrl,
    string WikidataUrl);

public sealed record MusicBrainzArtistRelation(
    string ArtistId,
    string Name,
    string RelationshipType,
    bool IsMemberOfTarget,
    IReadOnlyList<string> Attributes,
    string BeginDate,
    string EndDate,
    bool Ended);

public sealed record MusicBrainzReleaseGroupSummary(
    string ReleaseGroupId,
    string Title,
    string FirstReleaseDate,
    string PrimaryType,
    IReadOnlyList<string> SecondaryTypes);

public enum ArtistAlbumSortOrder
{
    Popular,
    Recent,
    Oldest
}

public sealed record ArtistTopSongItem(
    string Title,
    string Album,
    TimeSpan Duration,
    string Url = "");

public sealed record ArtistAlbumGalleryItem(
    string Title,
    string ReleaseDate,
    string Year,
    string ArtworkUrl,
    string Url,
    int PopularityRank,
    string ReleaseGroupId = "");

public sealed record ArtistCatalogInfo(
    IReadOnlyList<ArtistTopSongItem> TopSongs,
    IReadOnlyList<ArtistAlbumGalleryItem> Albums);

public sealed record WikimediaSummaryInfo(
    string Title,
    string Description,
    string Extract,
    string PageUrl,
    string SourceName,
    string CommonsCategory = "",
    IReadOnlyList<string>? WikidataImagePageUrls = null);

public sealed record MusicBrainzTrackInfo(
    string RecordingId,
    string Title,
    string Artist,
    IReadOnlyList<MusicBrainzArtistCredit> ArtistCredits,
    TimeSpan Duration,
    string FirstReleaseDate,
    IReadOnlyList<string> Isrcs,
    IReadOnlyList<string> Genres,
    string Disambiguation,
    string ReleaseId,
    string ReleaseGroupId,
    string Album,
    string TrackNumber,
    string TrackTotal,
    IReadOnlyList<MusicBrainzReleaseReference>? Releases = null);

public sealed record MusicBrainzArtistInfo(
    string ArtistId,
    string Name,
    string SortName,
    string Type,
    string Gender,
    string Country,
    string Area,
    string BeginArea,
    string EndArea,
    string BeginDate,
    string EndDate,
    bool Ended,
    string Disambiguation,
    string Annotation,
    string ImagePageUrl,
    string WikidataUrl,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string>? AdditionalImagePageUrls = null,
    string WikipediaUrl = "",
    MusicBrainzRating? Rating = null,
    IReadOnlyList<MusicBrainzArtistRelation>? ArtistRelations = null,
    IReadOnlyList<MusicBrainzReleaseGroupSummary>? ReleaseGroups = null,
    IReadOnlyList<MusicBrainzExternalLink>? ExternalLinks = null);

public sealed record ArtistArtworkInfo(
    string ArtistId,
    byte[] Data,
    string SourcePageUrl,
    string Attribution,
    string LicenseName,
    string LicenseUrl,
    string LargeImageUrl = "",
    int PixelWidth = 0,
    int PixelHeight = 0);

public sealed record MusicBrainzLabelInfo(
    string Name,
    string CatalogNumber,
    string LabelId = "");

public sealed record MusicBrainzAlbumTrack(
    string RecordingId,
    int MediumPosition,
    string MediumTitle,
    string MediumFormat,
    int Position,
    string Number,
    string Title,
    string Artist,
    TimeSpan Duration);

public sealed record MusicBrainzAlbumInfo(
    string ReleaseId,
    string ReleaseGroupId,
    string Title,
    string Artist,
    string FirstReleaseDate,
    string ReleaseDate,
    string PrimaryType,
    IReadOnlyList<string> SecondaryTypes,
    string Status,
    string Country,
    string Barcode,
    string Packaging,
    string Disambiguation,
    IReadOnlyList<MusicBrainzLabelInfo> Labels,
    IReadOnlyList<string> Formats,
    int TrackTotal,
    IReadOnlyList<string> Genres,
    IReadOnlyList<MusicBrainzAlbumTrack> Tracks,
    byte[]? CoverArtwork,
    ArtworkFetchOutcome CoverOutcome,
    string Annotation = "",
    string WikipediaUrl = "",
    string WikidataUrl = "",
    IReadOnlyList<MusicBrainzArtistCredit>? ArtistCredits = null,
    IReadOnlyList<MusicBrainzExternalLink>? ExternalLinks = null);
