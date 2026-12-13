namespace Mystral.Models;

public enum DiscordPresenceConnectionStatus
{
    Disabled,
    InvalidConfiguration,
    WaitingForDiscord,
    Connecting,
    Connected,
    Error
}

public sealed record DiscordPresenceState(
    DiscordPresenceConnectionStatus Status,
    string ConnectedUsername,
    string StatusMessage,
    bool IsActivityActive)
{
    public static DiscordPresenceState Disabled { get; } = new(
        DiscordPresenceConnectionStatus.Disabled,
        string.Empty,
        "Discord Rich Presence is off.",
        IsActivityActive: false);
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
