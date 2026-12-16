namespace Mystral.Models;

public enum AssetCacheCategory
{
    AlbumCovers,
    AnimatedCovers,
    ArtistPhotos,
    Lyrics,
    MusicInfo,
    ProfileAvatars
}

public sealed record AssetCacheCategoryStats(
    AssetCacheCategory Category,
    string DisplayName,
    int ItemCount,
    long TotalBytes);

public sealed record AssetCacheStats(
    string CacheDirectory,
    bool IsEnabled,
    long MaxBytes,
    int TotalItemCount,
    long TotalBytes,
    long SessionHitCount,
    long SessionMissCount,
    DateTimeOffset? LastClearedAtUtc,
    IReadOnlyList<AssetCacheCategoryStats> Categories);

public sealed record AssetCacheClearResult(
    int DeletedItemCount,
    long FreedBytes,
    int SkippedLockedCount,
    IReadOnlyList<AssetCacheCategory> ClearedCategories);

public sealed class AssetCacheClearedEventArgs : EventArgs
{
    public AssetCacheClearedEventArgs(
        IReadOnlyCollection<AssetCacheCategory> categories,
        bool clearedAll)
    {
        Categories = new HashSet<AssetCacheCategory>(categories);
        ClearedAll = clearedAll;
    }

    public IReadOnlySet<AssetCacheCategory> Categories { get; }

    public bool ClearedAll { get; }

    public bool Contains(AssetCacheCategory category) =>
        ClearedAll || Categories.Contains(category);
}

public sealed record AssetCacheBinaryEntry<TMeta>(
    byte[] Data,
    TMeta Metadata,
    DateTimeOffset CachedAtUtc);
