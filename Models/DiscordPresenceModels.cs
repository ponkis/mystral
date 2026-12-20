namespace Mystral.Models;

public enum DiscordPresenceConnectionStatus
{
    Disabled,
    InvalidConfiguration,
    Validating,
    Unavailable,
    InvalidApplicationId,
    WaitingForDiscord,
    Connecting,
    Connected,
    Error
}

public sealed record DiscordPresenceState(
    DiscordPresenceConnectionStatus Status,
    string ConnectedUsername,
    string StatusMessage,
    bool IsActivityActive,
    string ApplicationName = "")
{
    public bool IsPausedByHealthCheck => Status is DiscordPresenceConnectionStatus.Unavailable
        or DiscordPresenceConnectionStatus.InvalidApplicationId;

    public static DiscordPresenceState Disabled { get; } = new(
        DiscordPresenceConnectionStatus.Disabled,
        string.Empty,
        Loc.Get("DiscordRichPresenceIsOff"),
        IsActivityActive: false);
}

public enum DiscordApplicationValidationStatus
{
    Valid,
    Invalid,
    Unavailable
}

public sealed record DiscordApplicationValidationResult(
    DiscordApplicationValidationStatus Status,
    string ApplicationName = "",
    string Message = "")
{
    public static DiscordApplicationValidationResult Valid(string applicationName = "") =>
        new(DiscordApplicationValidationStatus.Valid, applicationName, string.Empty);

    public static DiscordApplicationValidationResult Invalid(string message) =>
        new(DiscordApplicationValidationStatus.Invalid, string.Empty, message);

    public static DiscordApplicationValidationResult Unavailable(string message) =>
        new(DiscordApplicationValidationStatus.Unavailable, string.Empty, message);
}

public sealed class DiscordPresenceUnavailableEventArgs(
    string title,
    string message,
    bool isInvalidApplicationId) : EventArgs
{
    public string Title { get; } = title;

    public string Message { get; } = message;

    public bool IsInvalidApplicationId { get; } = isInvalidApplicationId;
}

public sealed record DiscordActivityTimestamps(
    long StartUnixSeconds,
    long? EndUnixSeconds = null);

public sealed record DiscordActivityAssets(
    string? LargeImage = null,
    string? LargeText = null);

public sealed record DiscordActivity(
    int Type,
    int StatusDisplayType,
    string Details,
    string? State,
    DiscordActivityTimestamps? Timestamps,
    DiscordActivityAssets? Assets);
