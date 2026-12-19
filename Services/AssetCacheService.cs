using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mystral.Configuration;
using Mystral.Models;

namespace Mystral.Services;

/// <summary>
/// Unified, thread-safe, bounded disk cache for regenerable Mystral assets
/// (album covers, animated covers, artist photos, lyrics, music metadata, and
/// allowlisted profile pictures). Never stores credentials, settings, scrobble
/// history, queues, or user preferences.
/// </summary>
public sealed class AssetCacheService : IDisposable
{
    public static readonly TimeSpan AlbumCoverTtl = TimeSpan.FromDays(90);
    public static readonly TimeSpan AnimatedCoverTtl = TimeSpan.FromDays(60);
    public static readonly TimeSpan ArtistPhotoTtl = TimeSpan.FromDays(60);
    public static readonly TimeSpan LyricsTtl = TimeSpan.FromDays(30);
    public static readonly TimeSpan MusicInfoTtl = TimeSpan.FromDays(21);
    public static readonly TimeSpan ArtistCatalogTtl = TimeSpan.FromDays(7);
    public static readonly TimeSpan ProfileAvatarTtl = TimeSpan.FromDays(7);

    internal const int MaximumMetadataBytes = 256 * 1024;
    internal const int MaximumSingleBinaryBytes = 25 * 1024 * 1024;
    internal const int MaximumSingleJsonBytes = 4 * 1024 * 1024;

    private const byte BinaryFormatVersion = 1;
    private const int BinaryHeaderSize = 33; // 4 magic + 1 ver + 4 schema + 8 cached + 8 expires + 4 metaLen + 4 payloadLen
    private const double PruneTargetRatio = 0.85;
    private const double AnimatedCoversBudgetShare = 0.50;
    private const int PruneWriteCountThreshold = 20;
    private const long PruneWriteBytesThreshold = 2L * 1024L * 1024L;
    private static readonly TimeSpan TouchThrottleInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan StaleTempFileAge = TimeSpan.FromMinutes(5);
    private static readonly byte[] BinaryMagic = "MYSC"u8.ToArray();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private static readonly AssetCacheCategory[] AllCategories =
    [
        AssetCacheCategory.AlbumCovers,
        AssetCacheCategory.AnimatedCovers,
        AssetCacheCategory.ArtistPhotos,
        AssetCacheCategory.Lyrics,
        AssetCacheCategory.MusicInfo,
        AssetCacheCategory.ProfileAvatars
    ];

    private readonly AppSettingsService? _settingsService;
    private readonly string _cacheDirectory;
    private readonly Func<DateTimeOffset> _clock;
    private readonly IReadOnlyList<string> _legacyAnimatedArtworkDirectories;
    private readonly SemaphoreSlim _maintenanceLock = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly object _stateLock = new();

    private volatile bool _isEnabled;
    private long _maxBytes;
    private long _sessionHitCount;
    private long _sessionMissCount;
    private long _bytesWrittenSincePrune;
    private int _writesSincePrune;
    private int _pruneScheduled;
    private DateTimeOffset? _lastClearedAtUtc;
    private bool _disposed;

    public AssetCacheService(AppSettingsService settingsService)
        : this(
            AppMetadata.CacheDirectory,
            settingsService ?? throw new ArgumentNullException(nameof(settingsService)),
            clock: null,
            legacyAnimatedArtworkDirectories:
            [
                Path.Combine(AppMetadata.LocalApplicationDataDirectory, "animated-artwork"),
                Path.Combine(AppMetadata.TemporaryDirectory, "animated-artwork")
            ])
    {
    }

    internal AssetCacheService(
        string cacheDirectory,
        bool enabled = true,
        long maxBytes = AssetCacheSettings.DefaultMaxSizeMegabytes * 1024L * 1024L,
        Func<DateTimeOffset>? clock = null,
        IReadOnlyList<string>? legacyAnimatedArtworkDirectories = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        _cacheDirectory = Path.GetFullPath(cacheDirectory);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _legacyAnimatedArtworkDirectories = legacyAnimatedArtworkDirectories ?? [];
        _isEnabled = enabled;
        _maxBytes = Math.Max(0, maxBytes);
    }

    private AssetCacheService(
        string cacheDirectory,
        AppSettingsService settingsService,
        Func<DateTimeOffset>? clock,
        IReadOnlyList<string> legacyAnimatedArtworkDirectories)
        : this(
            cacheDirectory,
            enabled: settingsService.Settings.Cache.Enabled,
            maxBytes: settingsService.Settings.Cache.MaxBytes,
            clock: clock,
            legacyAnimatedArtworkDirectories: legacyAnimatedArtworkDirectories)
    {
        _settingsService = settingsService;
        _settingsService.SettingsChanged += SettingsService_SettingsChanged;
    }

    public string CacheDirectory => _cacheDirectory;

    public bool IsEnabled => _isEnabled && !_disposed;

    public long MaxBytes => Interlocked.Read(ref _maxBytes);

    public long SessionHitCount => Interlocked.Read(ref _sessionHitCount);

    public long SessionMissCount => Interlocked.Read(ref _sessionMissCount);

    /// <summary>
    /// Optional async hook invoked right before files are deleted during
    /// <see cref="ClearAsync"/> so the host UI can release open file handles
    /// (such as an active animated-artwork <c>MediaPlayer</c>).
    /// </summary>
    public Func<IReadOnlySet<AssetCacheCategory>, Task>? PrepareForClearAsync { get; set; }

    /// <summary>
    /// Raised after disk cache categories are cleared so services and views can
    /// drop matching in-memory caches.
    /// </summary>
    public event EventHandler<AssetCacheClearedEventArgs>? CacheCleared;

    public static IReadOnlyList<AssetCacheCategory> Categories => AllCategories;

    public static string GetCategoryDisplayName(AssetCacheCategory category) =>
        category switch
        {
            AssetCacheCategory.AlbumCovers => Loc.Get("AlbumCovers"),
            AssetCacheCategory.AnimatedCovers => Loc.Get("AnimatedCovers"),
            AssetCacheCategory.ArtistPhotos => Loc.Get("ArtistPhotos"),
            AssetCacheCategory.Lyrics => Loc.Get("Lyrics"),
            AssetCacheCategory.MusicInfo => Loc.Get("MusicInformation"),
            AssetCacheCategory.ProfileAvatars => Loc.Get("ProfilePictures"),
            _ => category.ToString()
        };

    public static string GetCategoryFolderName(AssetCacheCategory category) =>
        category switch
        {
            AssetCacheCategory.AlbumCovers => "covers",
            AssetCacheCategory.AnimatedCovers => "animated-covers",
            AssetCacheCategory.ArtistPhotos => "artist-photos",
            AssetCacheCategory.Lyrics => "lyrics",
            AssetCacheCategory.MusicInfo => "music-info",
            AssetCacheCategory.ProfileAvatars => "avatars",
            _ => throw new ArgumentOutOfRangeException(nameof(category), category, null)
        };

    public string GetCategoryDirectory(AssetCacheCategory category) =>
        Path.Combine(_cacheDirectory, GetCategoryFolderName(category));

    public void Configure(bool enabled, long maxBytes)
    {
        if (_disposed)
        {
            return;
        }

        var normalizedMaxBytes = Math.Max(0, maxBytes);
        var previousMaxBytes = Interlocked.Exchange(ref _maxBytes, normalizedMaxBytes);
        _isEnabled = enabled;

        if (enabled
            && normalizedMaxBytes > 0
            && (previousMaxBytes == 0 || normalizedMaxBytes < previousMaxBytes))
        {
            ScheduleBackgroundPrune();
        }
    }

    /// <summary>
    /// Starts a one-time delayed background pass that cleans legacy animated
    /// artwork directories, stale temp files, expired items, and enforces the
    /// configured size cap without slowing app startup.
    /// </summary>
    public void StartBackgroundMaintenance(TimeSpan? initialDelay = null)
    {
        if (_disposed)
        {
            return;
        }

        var delay = initialDelay ?? TimeSpan.FromSeconds(5);
        _ = Task.Run(async () =>
        {
            try
            {
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, _lifetimeCts.Token).ConfigureAwait(false);
                }

                CleanUpLegacyAnimatedArtworkDirectories();
                await PruneAsync(_lifetimeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        });
    }

    public Task<T?> TryGetJsonAsync<T>(
        AssetCacheCategory category,
        string key,
        int schemaVersion = 1,
        int maxBytes = MaximumSingleJsonBytes,
        CancellationToken cancellationToken = default)
        where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = TryGetJson<T>(category, key, schemaVersion, maxBytes);
        return Task.FromResult(value);
    }

    public T? TryGetJson<T>(
        AssetCacheCategory category,
        string key,
        int schemaVersion = 1,
        int maxBytes = MaximumSingleJsonBytes)
        where T : class
    {
        return TryGetJsonCore<T>(category, key, ".json", schemaVersion, maxBytes);
    }

    /// <summary>
    /// Reads a lightweight lookup index entry (for example mapping a track key
    /// to a deduplicated image blob key). Index entries count toward storage
    /// bytes and expire/prune/clear alongside their category without inflating
    /// the user-facing asset item count.
    /// </summary>
    public T? TryGetIndexJson<T>(
        AssetCacheCategory category,
        string key,
        int schemaVersion = 1,
        int maxBytes = MaximumMetadataBytes)
        where T : class
    {
        return TryGetJsonCore<T>(category, key, ".idx", schemaVersion, maxBytes);
    }

    private T? TryGetJsonCore<T>(
        AssetCacheCategory category,
        string key,
        string suffix,
        int schemaVersion,
        int maxBytes)
        where T : class
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var path = GetEntryPath(category, key, suffix);
        if (!File.Exists(path))
        {
            Interlocked.Increment(ref _sessionMissCount);
            return null;
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= 0 || info.Length > Math.Min(maxBytes, MaximumSingleJsonBytes))
            {
                TryDeleteFile(path);
                Interlocked.Increment(ref _sessionMissCount);
                return null;
            }

            var bytes = File.ReadAllBytes(path);
            var envelope = JsonSerializer.Deserialize<JsonCacheEnvelope<T>>(bytes, JsonOptions);
            var now = _clock();
            if (envelope is null
                || envelope.SchemaVersion != schemaVersion
                || envelope.Payload is null
                || now >= envelope.ExpiresAtUtc)
            {
                TryDeleteFile(path);
                Interlocked.Increment(ref _sessionMissCount);
                return null;
            }

            TouchFileThrottled(path, info.LastWriteTimeUtc, now);
            Interlocked.Increment(ref _sessionHitCount);
            return envelope.Payload;
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
            TryDeleteFile(path);
            Interlocked.Increment(ref _sessionMissCount);
            return null;
        }
    }

    public Task SetJsonAsync<T>(
        AssetCacheCategory category,
        string key,
        T value,
        TimeSpan ttl,
        int schemaVersion = 1,
        CancellationToken cancellationToken = default)
        where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetJson(category, key, value, ttl, schemaVersion);
        return Task.CompletedTask;
    }

    public void SetJson<T>(
        AssetCacheCategory category,
        string key,
        T value,
        TimeSpan ttl,
        int schemaVersion = 1)
        where T : class
    {
        SetJsonCore(category, key, ".json", value, ttl, schemaVersion, MaximumSingleJsonBytes);
    }

    public void SetIndexJson<T>(
        AssetCacheCategory category,
        string key,
        T value,
        TimeSpan ttl,
        int schemaVersion = 1)
        where T : class
    {
        SetJsonCore(category, key, ".idx", value, ttl, schemaVersion, MaximumMetadataBytes);
    }

    private void SetJsonCore<T>(
        AssetCacheCategory category,
        string key,
        string suffix,
        T value,
        TimeSpan ttl,
        int schemaVersion,
        int maxBytes)
        where T : class
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(key) || value is null || ttl <= TimeSpan.Zero)
        {
            return;
        }

        var now = _clock();
        var envelope = new JsonCacheEnvelope<T>(
            schemaVersion,
            now,
            now.Add(ttl),
            value);

        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
            if (bytes.Length == 0 || bytes.Length > maxBytes)
            {
                return;
            }

            var path = GetEntryPath(category, key, suffix);
            WriteFileAtomically(path, bytes, now);
            NoteBytesWritten(bytes.Length);
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
        }
    }

    public Task<byte[]?> TryGetBytesAsync(
        AssetCacheCategory category,
        string key,
        int maxPayloadBytes = MaximumSingleBinaryBytes,
        int schemaVersion = 1,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = TryGetBytes(category, key, maxPayloadBytes, schemaVersion);
        return Task.FromResult(bytes);
    }

    public byte[]? TryGetBytes(
        AssetCacheCategory category,
        string key,
        int maxPayloadBytes = MaximumSingleBinaryBytes,
        int schemaVersion = 1)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var path = GetEntryPath(category, key, ".cache");
        if (!TryReadBinaryEnvelope(path, schemaVersion, maxPayloadBytes, out _, out var data))
        {
            return null;
        }

        return data;
    }

    public Task SetBytesAsync(
        AssetCacheCategory category,
        string key,
        byte[] data,
        TimeSpan ttl,
        int schemaVersion = 1,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetBytes(category, key, data, ttl, schemaVersion);
        return Task.CompletedTask;
    }

    public void SetBytes(
        AssetCacheCategory category,
        string key,
        byte[] data,
        TimeSpan ttl,
        int schemaVersion = 1)
    {
        if (!IsEnabled
            || string.IsNullOrWhiteSpace(key)
            || data is not { Length: > 0 }
            || data.Length > MaximumSingleBinaryBytes
            || ttl <= TimeSpan.Zero)
        {
            return;
        }

        var now = _clock();
        var path = GetEntryPath(category, key, ".cache");
        WriteBinaryEnvelopeAtomically(path, schemaVersion, now, now.Add(ttl), [], data);
    }

    public Task<AssetCacheBinaryEntry<TMeta>?> TryGetBinaryAsync<TMeta>(
        AssetCacheCategory category,
        string key,
        int maxPayloadBytes = MaximumSingleBinaryBytes,
        int schemaVersion = 1,
        CancellationToken cancellationToken = default)
        where TMeta : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(TryGetBinary<TMeta>(category, key, maxPayloadBytes, schemaVersion));
    }

    public AssetCacheBinaryEntry<TMeta>? TryGetBinary<TMeta>(
        AssetCacheCategory category,
        string key,
        int maxPayloadBytes = MaximumSingleBinaryBytes,
        int schemaVersion = 1)
        where TMeta : class
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var path = GetEntryPath(category, key, ".cache");
        if (!TryReadBinaryEnvelope(path, schemaVersion, maxPayloadBytes, out var metadataBytes, out var data, out var cachedAtUtc))
        {
            return null;
        }

        if (metadataBytes.Length == 0)
        {
            TryDeleteFile(path);
            return null;
        }

        try
        {
            var metadata = JsonSerializer.Deserialize<TMeta>(metadataBytes, JsonOptions);
            if (metadata is null)
            {
                TryDeleteFile(path);
                return null;
            }

            return new AssetCacheBinaryEntry<TMeta>(data, metadata, cachedAtUtc);
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
            TryDeleteFile(path);
            return null;
        }
    }

    public Task SetBinaryAsync<TMeta>(
        AssetCacheCategory category,
        string key,
        byte[] data,
        TMeta metadata,
        TimeSpan ttl,
        int schemaVersion = 1,
        CancellationToken cancellationToken = default)
        where TMeta : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        SetBinary(category, key, data, metadata, ttl, schemaVersion);
        return Task.CompletedTask;
    }

    public void SetBinary<TMeta>(
        AssetCacheCategory category,
        string key,
        byte[] data,
        TMeta metadata,
        TimeSpan ttl,
        int schemaVersion = 1)
        where TMeta : class
    {
        if (!IsEnabled
            || string.IsNullOrWhiteSpace(key)
            || data is not { Length: > 0 }
            || data.Length > MaximumSingleBinaryBytes
            || metadata is null
            || ttl <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            var metadataBytes = JsonSerializer.SerializeToUtf8Bytes(metadata, JsonOptions);
            if (metadataBytes.Length == 0 || metadataBytes.Length > MaximumMetadataBytes)
            {
                return;
            }

            var now = _clock();
            var path = GetEntryPath(category, key, ".cache");
            WriteBinaryEnvelopeAtomically(path, schemaVersion, now, now.Add(ttl), metadataBytes, data);
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
        }
    }

    /// <summary>
    /// Returns the canonical cache file path for an animated cover video.
    /// </summary>
    public string GetAnimatedCoverFilePath(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return GetEntryPath(AssetCacheCategory.AnimatedCovers, key, "-v2.mp4");
    }

    /// <summary>
    /// Checks whether a valid, unexpired animated cover file exists in cache.
    /// </summary>
    public bool TryGetAnimatedCoverFilePath(string key, out string filePath)
    {
        filePath = string.Empty;
        if (!IsEnabled || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var candidate = GetAnimatedCoverFilePath(key);
        try
        {
            var info = new FileInfo(candidate);
            if (!info.Exists || info.Length <= 0)
            {
                if (info.Exists)
                {
                    TryDeleteFile(candidate);
                }

                Interlocked.Increment(ref _sessionMissCount);
                return false;
            }

            var now = _clock();
            if ((now.UtcDateTime - info.LastWriteTimeUtc) >= AnimatedCoverTtl)
            {
                TryDeleteFile(candidate);
                Interlocked.Increment(ref _sessionMissCount);
                return false;
            }

            TouchFileThrottled(candidate, info.LastWriteTimeUtc, now);
            Interlocked.Increment(ref _sessionHitCount);
            filePath = candidate;
            return true;
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
            Interlocked.Increment(ref _sessionMissCount);
            return false;
        }
    }

    /// <summary>
    /// Records that an external writer (such as <see cref="AnimatedArtworkService"/>)
    /// finished writing a cache file so timestamps and storage limits stay in sync.
    /// </summary>
    public void RecordExternalFileWritten(AssetCacheCategory category, string filePath)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length <= 0)
            {
                return;
            }

            var now = _clock();
            try
            {
                File.SetLastWriteTimeUtc(filePath, now.UtcDateTime);
            }
            catch (Exception ex) when (IsRecoverableCacheException(ex))
            {
            }

            NoteBytesWritten(info.Length);
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
        }
    }

    /// <summary>
    /// Scans all cache categories asynchronously and returns storage usage and
    /// item counts.
    /// </summary>
    public Task<AssetCacheStats> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() => GetStats(cancellationToken), cancellationToken);
    }

    public AssetCacheStats GetStats(CancellationToken cancellationToken = default)
    {
        var categoryStats = new List<AssetCacheCategoryStats>(AllCategories.Length);
        var totalItems = 0;
        long totalBytes = 0;

        foreach (var category in AllCategories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = GetCategoryDirectory(category);
            var itemCount = 0;
            long categoryBytes = 0;

            if (Directory.Exists(dir))
            {
                try
                {
                    foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (IsTemporaryFile(file.Name))
                        {
                            continue;
                        }

                        try
                        {
                            categoryBytes += file.Length;
                            if (!IsIndexFile(file.Name))
                            {
                                itemCount++;
                            }
                        }
                        catch (Exception ex) when (IsRecoverableCacheException(ex))
                        {
                        }
                    }
                }
                catch (Exception ex) when (IsRecoverableCacheException(ex))
                {
                }
            }

            totalItems += itemCount;
            totalBytes += categoryBytes;
            categoryStats.Add(new AssetCacheCategoryStats(
                category,
                GetCategoryDisplayName(category),
                itemCount,
                categoryBytes));
        }

        DateTimeOffset? lastCleared;
        lock (_stateLock)
        {
            lastCleared = _lastClearedAtUtc;
        }

        return new AssetCacheStats(
            _cacheDirectory,
            IsEnabled,
            MaxBytes,
            totalItems,
            totalBytes,
            SessionHitCount,
            SessionMissCount,
            lastCleared,
            categoryStats);
    }

    /// <summary>
    /// Clears either the specified categories or the entire asset cache,
    /// invoking <see cref="PrepareForClearAsync"/> beforehand so open media
    /// handles can be released cleanly, then raising <see cref="CacheCleared"/>.
    /// </summary>
    public async Task<AssetCacheClearResult> ClearAsync(
        IReadOnlyCollection<AssetCacheCategory>? categories = null,
        CancellationToken cancellationToken = default)
    {
        var targetSet = categories is { Count: > 0 }
            ? new HashSet<AssetCacheCategory>(categories.Where(Enum.IsDefined))
            : new HashSet<AssetCacheCategory>(AllCategories);
        if (targetSet.Count == 0)
        {
            return new AssetCacheClearResult(0, 0, 0, []);
        }

        var clearedAll = targetSet.Count >= AllCategories.Length;

        if (PrepareForClearAsync is { } prepare)
        {
            try
            {
                await prepare(targetSet).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
        }

        await _maintenanceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        AssetCacheClearResult result;
        try
        {
            result = await Task.Run(() => ClearDirectoriesCore(targetSet, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            lock (_stateLock)
            {
                _lastClearedAtUtc = _clock();
            }

            Interlocked.Exchange(ref _bytesWrittenSincePrune, 0);
            Interlocked.Exchange(ref _writesSincePrune, 0);
        }
        finally
        {
            _maintenanceLock.Release();
        }

        CacheCleared?.Invoke(this, new AssetCacheClearedEventArgs(targetSet, clearedAll));
        return result;
    }

    /// <summary>
    /// Removes stale temporary files, expired entries, and least-recently-used
    /// entries when disk usage exceeds the configured storage cap.
    /// </summary>
    public async Task PruneAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _maintenanceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => PruneCore(cancellationToken), cancellationToken).ConfigureAwait(false);
            Interlocked.Exchange(ref _bytesWrittenSincePrune, 0);
            Interlocked.Exchange(ref _writesSincePrune, 0);
        }
        finally
        {
            _maintenanceLock.Release();
        }
    }

    public static string FormatByteSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        const double kb = 1024.0;
        const double mb = kb * 1024.0;
        const double gb = mb * 1024.0;

        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            var value = bytes / kb;
            return value >= 100
                ? $"{value.ToString("0", CultureInfo.CurrentCulture)} KB"
                : $"{value.ToString("0.#", CultureInfo.CurrentCulture)} KB";
        }

        if (bytes < 1024L * 1024L * 1024L)
        {
            var value = bytes / mb;
            return value >= 100
                ? $"{value.ToString("0", CultureInfo.CurrentCulture)} MB"
                : $"{value.ToString("0.#", CultureInfo.CurrentCulture)} MB";
        }

        return $"{(bytes / gb).ToString("0.##", CultureInfo.CurrentCulture)} GB";
    }

    public static string HashKey(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }

    private string GetEntryPath(AssetCacheCategory category, string key, string suffix)
    {
        return Path.Combine(GetCategoryDirectory(category), HashKey(key) + suffix);
    }

    private bool TryReadBinaryEnvelope(
        string path,
        int expectedSchemaVersion,
        int maxPayloadBytes,
        out byte[] metadataBytes,
        out byte[] payloadBytes)
    {
        return TryReadBinaryEnvelope(
            path,
            expectedSchemaVersion,
            maxPayloadBytes,
            out metadataBytes,
            out payloadBytes,
            out _);
    }

    private bool TryReadBinaryEnvelope(
        string path,
        int expectedSchemaVersion,
        int maxPayloadBytes,
        out byte[] metadataBytes,
        out byte[] payloadBytes,
        out DateTimeOffset cachedAtUtc)
    {
        metadataBytes = [];
        payloadBytes = [];
        cachedAtUtc = DateTimeOffset.MinValue;

        if (!File.Exists(path))
        {
            Interlocked.Increment(ref _sessionMissCount);
            return false;
        }

        var boundedMaxPayload = Math.Min(Math.Max(1, maxPayloadBytes), MaximumSingleBinaryBytes);

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists
                || info.Length < BinaryHeaderSize
                || info.Length > (long)BinaryHeaderSize + MaximumMetadataBytes + boundedMaxPayload)
            {
                TryDeleteFile(path);
                Interlocked.Increment(ref _sessionMissCount);
                return false;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            Span<byte> header = stackalloc byte[BinaryHeaderSize];
            if (!TryReadExact(stream, header))
            {
                stream.Close();
                TryDeleteFile(path);
                Interlocked.Increment(ref _sessionMissCount);
                return false;
            }

            if (!header[..4].SequenceEqual(BinaryMagic)
                || header[4] != BinaryFormatVersion)
            {
                stream.Close();
                TryDeleteFile(path);
                Interlocked.Increment(ref _sessionMissCount);
                return false;
            }

            var schemaVersion = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(5, 4));
            var cachedTicks = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(9, 8));
            var expiresTicks = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(17, 8));
            var metaLength = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(25, 4));
            var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(29, 4));

            if (schemaVersion != expectedSchemaVersion
                || cachedTicks < DateTime.MinValue.Ticks
                || cachedTicks > DateTime.MaxValue.Ticks
                || expiresTicks < DateTime.MinValue.Ticks
                || expiresTicks > DateTime.MaxValue.Ticks
                || metaLength < 0
                || metaLength > MaximumMetadataBytes
                || payloadLength <= 0
                || payloadLength > boundedMaxPayload
                || stream.Length != (long)BinaryHeaderSize + metaLength + payloadLength)
            {
                stream.Close();
                TryDeleteFile(path);
                Interlocked.Increment(ref _sessionMissCount);
                return false;
            }

            var now = _clock();
            var expiresAtUtc = new DateTimeOffset(expiresTicks, TimeSpan.Zero);
            if (now >= expiresAtUtc)
            {
                stream.Close();
                TryDeleteFile(path);
                Interlocked.Increment(ref _sessionMissCount);
                return false;
            }

            var readMeta = metaLength > 0 ? new byte[metaLength] : [];
            var readPayload = new byte[payloadLength];
            if ((metaLength > 0 && !TryReadExact(stream, readMeta))
                || !TryReadExact(stream, readPayload))
            {
                stream.Close();
                TryDeleteFile(path);
                Interlocked.Increment(ref _sessionMissCount);
                return false;
            }

            cachedAtUtc = new DateTimeOffset(cachedTicks, TimeSpan.Zero);
            metadataBytes = readMeta;
            payloadBytes = readPayload;
            stream.Close();

            TouchFileThrottled(path, info.LastWriteTimeUtc, now);
            Interlocked.Increment(ref _sessionHitCount);
            return true;
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
            TryDeleteFile(path);
            Interlocked.Increment(ref _sessionMissCount);
            return false;
        }
    }

    private void WriteBinaryEnvelopeAtomically(
        string targetPath,
        int schemaVersion,
        DateTimeOffset cachedAtUtc,
        DateTimeOffset expiresAtUtc,
        byte[] metadataBytes,
        byte[] payloadBytes)
    {
        try
        {
            var directory = Path.GetDirectoryName(targetPath)!;
            Directory.CreateDirectory(directory);
            var tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Span<byte> header = stackalloc byte[BinaryHeaderSize];
                BinaryMagic.CopyTo(header);
                header[4] = BinaryFormatVersion;
                BinaryPrimitives.WriteInt32LittleEndian(header.Slice(5, 4), schemaVersion);
                BinaryPrimitives.WriteInt64LittleEndian(header.Slice(9, 8), cachedAtUtc.UtcTicks);
                BinaryPrimitives.WriteInt64LittleEndian(header.Slice(17, 8), expiresAtUtc.UtcTicks);
                BinaryPrimitives.WriteInt32LittleEndian(header.Slice(25, 4), metadataBytes.Length);
                BinaryPrimitives.WriteInt32LittleEndian(header.Slice(29, 4), payloadBytes.Length);

                using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(header);
                    if (metadataBytes.Length > 0)
                    {
                        stream.Write(metadataBytes, 0, metadataBytes.Length);
                    }

                    stream.Write(payloadBytes, 0, payloadBytes.Length);
                }

                File.Move(tempPath, targetPath, overwrite: true);
                try
                {
                    File.SetLastWriteTimeUtc(targetPath, cachedAtUtc.UtcDateTime);
                }
                catch (Exception ex) when (IsRecoverableCacheException(ex))
                {
                }

                NoteBytesWritten(BinaryHeaderSize + metadataBytes.Length + payloadBytes.Length);
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
        }
    }

    private void WriteFileAtomically(string targetPath, byte[] bytes, DateTimeOffset timestampUtc)
    {
        var directory = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, targetPath, overwrite: true);
            try
            {
                File.SetLastWriteTimeUtc(targetPath, timestampUtc.UtcDateTime);
            }
            catch (Exception ex) when (IsRecoverableCacheException(ex))
            {
            }
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    private AssetCacheClearResult ClearDirectoriesCore(
        HashSet<AssetCacheCategory> targetSet,
        CancellationToken cancellationToken)
    {
        var deletedCount = 0;
        long freedBytes = 0;
        var skippedLocked = 0;

        foreach (var category in AllCategories)
        {
            if (!targetSet.Contains(category))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var dir = GetCategoryDirectory(category);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            try
            {
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var isTemp = IsTemporaryFile(file.Name);
                    var isIndex = IsIndexFile(file.Name);
                    long length = 0;
                    try
                    {
                        length = file.Length;
                    }
                    catch (Exception ex) when (IsRecoverableCacheException(ex))
                    {
                    }

                    try
                    {
                        file.Delete();
                        if (!isTemp)
                        {
                            if (!isIndex)
                            {
                                deletedCount++;
                            }

                            freedBytes += length;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        if (!isTemp && !isIndex)
                        {
                            skippedLocked++;
                        }
                    }
                }
            }
            catch (Exception ex) when (IsRecoverableCacheException(ex))
            {
            }
        }

        return new AssetCacheClearResult(
            deletedCount,
            freedBytes,
            skippedLocked,
            targetSet.OrderBy(static c => (int)c).ToArray());
    }

    private void PruneCore(CancellationToken cancellationToken)
    {
        var now = _clock();
        var entries = new List<CachedFileRecord>();

        foreach (var category in AllCategories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = GetCategoryDirectory(category);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            try
            {
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        if (IsTemporaryFile(file.Name))
                        {
                            if ((now.UtcDateTime - file.LastWriteTimeUtc) >= StaleTempFileAge)
                            {
                                TryDeleteFile(file.FullName);
                            }

                            continue;
                        }

                        if (IsEntryExpiredOrCorrupt(category, file, now))
                        {
                            TryDeleteFile(file.FullName);
                            continue;
                        }

                        entries.Add(new CachedFileRecord(
                            category,
                            file.FullName,
                            file.Length,
                            file.LastWriteTimeUtc));
                    }
                    catch (Exception ex) when (IsRecoverableCacheException(ex))
                    {
                    }
                }
            }
            catch (Exception ex) when (IsRecoverableCacheException(ex))
            {
            }
        }

        var maxBytes = MaxBytes;
        if (maxBytes <= 0 || entries.Count == 0)
        {
            return;
        }

        // Keep large animated videos within a fair share of the total budget so
        // they cannot evict all lightweight album covers, artist photos, and lyrics.
        var animatedBudget = (long)(maxBytes * AnimatedCoversBudgetShare);
        if (animatedBudget > 0)
        {
            var animatedEntries = entries
                .Where(static e => e.Category == AssetCacheCategory.AnimatedCovers)
                .OrderBy(static e => e.LastWriteTimeUtc)
                .ToList();
            var animatedBytes = animatedEntries.Sum(static e => e.Length);
            if (animatedBytes > animatedBudget)
            {
                var targetAnimatedBytes = (long)(animatedBudget * PruneTargetRatio);
                var evictedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in animatedEntries)
                {
                    if (animatedBytes <= targetAnimatedBytes)
                    {
                        break;
                    }

                    if (TryDeleteFileConfirmed(entry.Path))
                    {
                        animatedBytes -= entry.Length;
                        evictedPaths.Add(entry.Path);
                    }
                }

                if (evictedPaths.Count > 0)
                {
                    entries.RemoveAll(e => evictedPaths.Contains(e.Path));
                }
            }
        }

        var totalBytes = entries.Sum(static e => e.Length);
        if (totalBytes <= maxBytes)
        {
            return;
        }

        var targetTotalBytes = (long)(maxBytes * PruneTargetRatio);
        foreach (var entry in entries.OrderBy(static e => e.LastWriteTimeUtc))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (totalBytes <= targetTotalBytes)
            {
                break;
            }

            if (TryDeleteFileConfirmed(entry.Path))
            {
                totalBytes -= entry.Length;
            }
        }
    }

    private static bool IsEntryExpiredOrCorrupt(
        AssetCacheCategory category,
        FileInfo file,
        DateTimeOffset now)
    {
        if (file.Length <= 0)
        {
            return true;
        }

        if (category == AssetCacheCategory.AnimatedCovers)
        {
            return (now.UtcDateTime - file.LastWriteTimeUtc) >= AnimatedCoverTtl;
        }

        if (file.Name.EndsWith(".cache", StringComparison.OrdinalIgnoreCase))
        {
            return IsBinaryEnvelopeExpiredOrCorrupt(file.FullName, now);
        }

        if (file.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            || IsIndexFile(file.Name))
        {
            return IsJsonEnvelopeExpiredOrCorrupt(file.FullName, file.Length, now);
        }

        return false;
    }

    private static bool IsBinaryEnvelopeExpiredOrCorrupt(string path, DateTimeOffset now)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length < BinaryHeaderSize)
            {
                return true;
            }

            Span<byte> header = stackalloc byte[BinaryHeaderSize];
            if (!TryReadExact(stream, header))
            {
                return true;
            }

            if (!header[..4].SequenceEqual(BinaryMagic) || header[4] != BinaryFormatVersion)
            {
                return true;
            }

            var expiresTicks = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(17, 8));
            var metaLength = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(25, 4));
            var payloadLength = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(29, 4));
            if (expiresTicks < DateTime.MinValue.Ticks
                || expiresTicks > DateTime.MaxValue.Ticks
                || metaLength < 0
                || metaLength > MaximumMetadataBytes
                || payloadLength <= 0
                || payloadLength > MaximumSingleBinaryBytes
                || stream.Length != (long)BinaryHeaderSize + metaLength + payloadLength)
            {
                return true;
            }

            return now >= new DateTimeOffset(expiresTicks, TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsJsonEnvelopeExpiredOrCorrupt(string path, long fileLength, DateTimeOffset now)
    {
        if (fileLength > MaximumSingleJsonBytes)
        {
            return true;
        }

        try
        {
            var headerBytes = ReadPrefixBytes(path, 512);
            var reader = new Utf8JsonReader(headerBytes, isFinalBlock: headerBytes.Length == fileLength, state: default);
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName
                    && reader.ValueTextEquals("ExpiresAtUtc"))
                {
                    if (!reader.Read())
                    {
                        break;
                    }

                    if (reader.TryGetDateTimeOffset(out var expiresAtUtc))
                    {
                        return now >= expiresAtUtc;
                    }

                    return true;
                }
            }

            // Fallback to full parse if header layout differs.
            var fullBytes = File.ReadAllBytes(path);
            using var doc = JsonDocument.Parse(fullBytes);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("ExpiresAtUtc", out var expiresProp)
                || !expiresProp.TryGetDateTimeOffset(out var fullExpires))
            {
                return true;
            }

            return now >= fullExpires;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        catch
        {
            return true;
        }
    }

    private static byte[] ReadPrefixBytes(string path, int maxBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var toRead = (int)Math.Min(stream.Length, maxBytes);
        var buffer = new byte[toRead];
        var offset = 0;
        while (offset < toRead)
        {
            var read = stream.Read(buffer, offset, toRead - offset);
            if (read <= 0)
            {
                break;
            }

            offset += read;
        }

        return offset == toRead ? buffer : buffer[..offset];
    }

    private void NoteBytesWritten(long bytesWritten)
    {
        var totalWritten = Interlocked.Add(ref _bytesWrittenSincePrune, bytesWritten);
        var count = Interlocked.Increment(ref _writesSincePrune);
        var maxBytes = MaxBytes;
        if (count >= PruneWriteCountThreshold
            || totalWritten >= PruneWriteBytesThreshold
            || (maxBytes > 0 && totalWritten >= Math.Max(4096, maxBytes / 4)))
        {
            ScheduleBackgroundPrune();
        }
    }

    private void ScheduleBackgroundPrune()
    {
        if (_disposed || Interlocked.CompareExchange(ref _pruneScheduled, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await PruneAsync(_lifetimeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
            finally
            {
                Interlocked.Exchange(ref _pruneScheduled, 0);
            }
        });
    }

    private void CleanUpLegacyAnimatedArtworkDirectories()
    {
        foreach (var legacyDir in _legacyAnimatedArtworkDirectories)
        {
            if (string.IsNullOrWhiteSpace(legacyDir))
            {
                continue;
            }

            try
            {
                var fullLegacy = Path.GetFullPath(legacyDir);
                if (string.Equals(
                        fullLegacy,
                        Path.GetFullPath(GetCategoryDirectory(AssetCacheCategory.AnimatedCovers)),
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (Directory.Exists(fullLegacy))
                {
                    Directory.Delete(fullLegacy, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private void SettingsService_SettingsChanged(object? sender, EventArgs e)
    {
        var cacheSettings = _settingsService?.Settings.Cache;
        if (cacheSettings is null)
        {
            return;
        }

        Configure(cacheSettings.Enabled, cacheSettings.MaxBytes);
    }

    private static void TouchFileThrottled(string path, DateTime lastWriteTimeUtc, DateTimeOffset now)
    {
        if ((now.UtcDateTime - lastWriteTimeUtc) < TouchThrottleInterval)
        {
            return;
        }

        try
        {
            File.SetLastWriteTimeUtc(path, now.UtcDateTime);
        }
        catch (Exception ex) when (IsRecoverableCacheException(ex))
        {
        }
    }

    private static bool TryReadExact(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer[total..]);
            if (read <= 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }

    private static bool IsTemporaryFile(string fileName) =>
        fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);

    private static bool IsIndexFile(string fileName) =>
        fileName.EndsWith(".idx", StringComparison.OrdinalIgnoreCase);

    private static bool IsRecoverableCacheException(Exception ex) =>
        ex is IOException
            or UnauthorizedAccessException
            or JsonException
            or InvalidDataException
            or FormatException
            or ArgumentException;

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool TryDeleteFileConfirmed(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_settingsService is not null)
        {
            _settingsService.SettingsChanged -= SettingsService_SettingsChanged;
        }

        try
        {
            _lifetimeCts.Cancel();
        }
        catch
        {
        }

        _lifetimeCts.Dispose();
        _maintenanceLock.Dispose();
    }

    private sealed record JsonCacheEnvelope<T>(
        int SchemaVersion,
        DateTimeOffset CachedAtUtc,
        DateTimeOffset ExpiresAtUtc,
        T Payload);

    private readonly record struct CachedFileRecord(
        AssetCacheCategory Category,
        string Path,
        long Length,
        DateTime LastWriteTimeUtc);
}
