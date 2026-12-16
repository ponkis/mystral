namespace Mystral.Models;

/// <summary>
/// Distinguishes artwork that was retrieved, genuinely absent on Cover Art Archive,
/// or that failed to download (transport/decode error) — so the UI can tell the user
/// "there is no cover" apart from "the cover couldn't be fetched right now".
/// </summary>
public enum ArtworkFetchOutcome
{
    Retrieved,
    NotAvailable,
    Failed
}

/// <summary>
/// Structured track lookup criteria used by the Burn Editor. Supplying more fields
/// narrows MusicBrainz recording queries, scores candidate releases more accurately,
/// and enables titleless lookups when strong clues (such as Album + Track #) exist.
/// </summary>
public sealed record MusicBrainzTrackQuery(
    string Title = "",
    string Artist = "",
    string Album = "",
    string Genre = "",
    string Year = "",
    string TrackNumber = "",
    string TrackTotal = "",
    string Isrc = "",
    TimeSpan Duration = default)
{
    public static MusicBrainzTrackQuery FromDraft(BurnTrackDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return new MusicBrainzTrackQuery(
            draft.Title,
            draft.Artist,
            draft.Album,
            draft.Genre,
            draft.Year,
            draft.TrackNumber,
            draft.TrackTotal,
            draft.Isrc,
            draft.Duration);
    }
}

public sealed record MusicBrainzTrackData(
    string Title,
    string Artist,
    string Genre,
    string Year,
    string Album,
    string TrackNumber,
    string TrackTotal,
    byte[]? CoverArtwork,
    byte[]? DiscArtwork,
    ArtworkFetchOutcome CoverOutcome = ArtworkFetchOutcome.NotAvailable,
    ArtworkFetchOutcome DiscOutcome = ArtworkFetchOutcome.NotAvailable);
