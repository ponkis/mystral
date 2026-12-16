namespace Mystral.Models;

/// <summary>
/// Severity icon shown in place of a loading buffer wheel when a lookup or asset
/// load settles without normal content.
/// </summary>
public enum LoadingStatusIcon
{
    None,
    Warning,
    Error
}

/// <summary>
/// Optional asset fetch result preserving whether a null value was a normal miss
/// (<see cref="LoadingStatusIcon.None"/>) or a timeout/transient warning vs hard error.
/// </summary>
internal readonly record struct AssetFetchResult<T>(
    T? Value,
    LoadingStatusIcon FailureIcon = LoadingStatusIcon.None)
{
    public static AssetFetchResult<T> Empty { get; } = new(default, LoadingStatusIcon.None);

    public static AssetFetchResult<T> Success(T value) => new(value, LoadingStatusIcon.None);

    public static AssetFetchResult<T> Failure(LoadingStatusIcon failureIcon) => new(default, failureIcon);
}
