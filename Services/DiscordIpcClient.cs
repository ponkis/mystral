using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Mystral.Models;

namespace Mystral.Services;

public interface IDiscordIpcTransport : IDisposable
{
    bool IsConnected { get; }
    Task ConnectAsync(CancellationToken cancellationToken);
    Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);
    Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
    void Close();
}

public sealed class DiscordNotRunningException : IOException
{
    public DiscordNotRunningException()
        : base("Discord desktop client is not running.")
    {
    }
}

public sealed class DiscordDisconnectedException : IOException
{
    public DiscordDisconnectedException(string message)
        : base(message)
    {
    }
}

public sealed class DiscordIpcException : Exception
{
    public DiscordIpcException(string message, int? errorCode = null)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    public int? ErrorCode { get; }
}

/// <summary>
/// Connects to Discord's local Windows named pipe (<c>discord-ipc-0</c>..
/// <c>discord-ipc-9</c>).
/// </summary>
public sealed class NamedPipeDiscordIpcTransport : IDiscordIpcTransport
{
    private const int MaxPipeIndex = 9;
    private const int PipeConnectTimeoutMilliseconds = 250;

    private NamedPipeClientStream? _pipe;

    public bool IsConnected => _pipe is { IsConnected: true };

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        Close();

        for (var index = 0; index <= MaxPipeIndex; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pipe = new NamedPipeClientStream(
                ".",
                $"discord-ipc-{index}",
                PipeDirection.InOut,
                PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(PipeConnectTimeoutMilliseconds, cancellationToken);
                _pipe = pipe;
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                pipe.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                pipe.Dispose();
            }
        }

        throw new DiscordNotRunningException();
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        var pipe = _pipe;
        if (pipe is null || !pipe.IsConnected)
        {
            throw new DiscordDisconnectedException("Discord IPC pipe is not connected.");
        }

        await pipe.WriteAsync(buffer, cancellationToken);
        await pipe.FlushAsync(cancellationToken);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var pipe = _pipe;
        if (pipe is null || !pipe.IsConnected)
        {
            throw new DiscordDisconnectedException("Discord IPC pipe is not connected.");
        }

        return await pipe.ReadAsync(buffer, cancellationToken);
    }

    public void Close()
    {
        var pipe = Interlocked.Exchange(ref _pipe, null);
        if (pipe is null)
        {
            return;
        }

        try
        {
            pipe.Dispose();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        Close();
    }
}

/// <summary>
/// Minimal, zero-dependency Discord Rich Presence local IPC client implementing
/// Discord's binary framing (8-byte little-endian header + UTF-8 JSON) for
/// <c>HANDSHAKE</c>, <c>SET_ACTIVITY</c>, <c>PING</c>/<c>PONG</c>, and <c>CLOSE</c>.
/// </summary>
public sealed class DiscordIpcClient : IDisposable
{
    public const uint OpcodeHandshake = 0;
    public const uint OpcodeFrame = 1;
    public const uint OpcodeClose = 2;
    public const uint OpcodePing = 3;
    public const uint OpcodePong = 4;

    private const int MaxIncomingFrameBytes = 1024 * 1024;
    private static readonly TimeSpan IoTimeout = TimeSpan.FromSeconds(5);

    private readonly Func<IDiscordIpcTransport> _transportFactory;
    private readonly int _processId;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private IDiscordIpcTransport? _transport;
    private string _connectedApplicationId = string.Empty;
    private bool _disposed;

    public DiscordIpcClient(
        Func<IDiscordIpcTransport>? transportFactory = null,
        int? processId = null)
    {
        _transportFactory = transportFactory ?? (() => new NamedPipeDiscordIpcTransport());
        _processId = processId ?? Environment.ProcessId;
    }

    public bool IsConnected => _transport is { IsConnected: true };
    public string ConnectedApplicationId => _connectedApplicationId;

    public async Task<string> ConnectAsync(
        string applicationId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var cleanAppId = DiscordRichPresenceSettings.NormalizeApplicationId(applicationId);
        if (!DiscordRichPresenceSettings.IsValidApplicationId(cleanAppId))
        {
            throw new ArgumentException("A valid numeric Discord Application ID is required.", nameof(applicationId));
        }

        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            CloseTransportCore();

            var transport = _transportFactory();
            try
            {
                await transport.ConnectAsync(cancellationToken);
                var handshakePayload = SerializeHandshake(cleanAppId);
                using var handshakeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                handshakeTimeout.CancelAfter(IoTimeout);

                await WriteFrameCoreAsync(transport, OpcodeHandshake, handshakePayload, handshakeTimeout.Token);
                var username = await WaitForReadyCoreAsync(transport, handshakeTimeout.Token);
                _transport = transport;
                _connectedApplicationId = cleanAppId;
                return username;
            }
            catch
            {
                try
                {
                    transport.Dispose();
                }
                catch
                {
                }

                throw;
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SetActivityAsync(
        DiscordActivity? activity,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            var transport = _transport;
            if (transport is null || !transport.IsConnected)
            {
                throw new DiscordDisconnectedException("Discord IPC is not connected.");
            }

            var nonce = Guid.NewGuid().ToString("N");
            var payload = SerializeSetActivity(_processId, activity, nonce);
            using var ioTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            ioTimeout.CancelAfter(IoTimeout);

            try
            {
                await WriteFrameCoreAsync(transport, OpcodeFrame, payload, ioTimeout.Token);
                await WaitForCommandResponseCoreAsync(transport, nonce, ioTimeout.Token);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                CloseTransportCore();
                throw new DiscordDisconnectedException("Connection to Discord was lost.");
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            var transport = _transport;
            if (transport is { IsConnected: true })
            {
                try
                {
                    using var closeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    closeTimeout.CancelAfter(TimeSpan.FromMilliseconds(300));
                    await WriteFrameCoreAsync(transport, OpcodeClose, "{}"u8.ToArray(), closeTimeout.Token);
                }
                catch
                {
                }
            }

            CloseTransportCore();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    internal static byte[] SerializeHandshake(string applicationId)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", 1);
            writer.WriteString("client_id", applicationId);
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    internal static byte[] SerializeSetActivity(int processId, DiscordActivity? activity, string nonce)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("cmd", "SET_ACTIVITY");
            writer.WritePropertyName("args");
            writer.WriteStartObject();
            writer.WriteNumber("pid", processId);
            writer.WritePropertyName("activity");
            if (activity is null)
            {
                writer.WriteNullValue();
            }
            else
            {
                writer.WriteStartObject();
                writer.WriteNumber("type", activity.Type);
                writer.WriteNumber("status_display_type", activity.StatusDisplayType);
                writer.WriteString("details", activity.Details);
                if (!string.IsNullOrEmpty(activity.State))
                {
                    writer.WriteString("state", activity.State);
                }

                if (activity.Timestamps is not null)
                {
                    writer.WritePropertyName("timestamps");
                    writer.WriteStartObject();
                    writer.WriteNumber("start", activity.Timestamps.StartUnixSeconds);
                    if (activity.Timestamps.EndUnixSeconds is { } endUnix)
                    {
                        writer.WriteNumber("end", endUnix);
                    }

                    writer.WriteEndObject();
                }

                if (activity.Assets is not null
                    && (!string.IsNullOrEmpty(activity.Assets.LargeImage)
                        || !string.IsNullOrEmpty(activity.Assets.LargeText)))
                {
                    writer.WritePropertyName("assets");
                    writer.WriteStartObject();
                    if (!string.IsNullOrEmpty(activity.Assets.LargeImage))
                    {
                        writer.WriteString("large_image", activity.Assets.LargeImage);
                    }

                    if (!string.IsNullOrEmpty(activity.Assets.LargeText))
                    {
                        writer.WriteString("large_text", activity.Assets.LargeText);
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteString("nonce", nonce);
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    internal static byte[] EncodeFrame(uint opcode, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(0, 4), opcode);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4, 4), (uint)payload.Length);
        payload.CopyTo(frame.AsSpan(8));
        return frame;
    }

    private async Task<string> WaitForReadyCoreAsync(
        IDiscordIpcTransport transport,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var (opcode, payload) = await ReadFrameCoreAsync(transport, cancellationToken);
            if (opcode == OpcodePing)
            {
                await WriteFrameCoreAsync(transport, OpcodePong, payload, cancellationToken);
                continue;
            }

            if (opcode == OpcodeClose)
            {
                var (code, message) = ParseCloseOrError(payload);
                throw new DiscordIpcException(
                    string.IsNullOrWhiteSpace(message)
                        ? "Discord rejected the Application ID or closed the connection."
                        : message,
                    code);
            }

            if (opcode != OpcodeFrame)
            {
                continue;
            }

            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            var evt = ReadString(root, "evt");
            if (string.Equals(evt, "ERROR", StringComparison.OrdinalIgnoreCase))
            {
                var (code, message) = ParseEventError(root);
                throw new DiscordIpcException(
                    string.IsNullOrWhiteSpace(message) ? "Discord returned an IPC error." : message,
                    code);
            }

            if (string.Equals(evt, "READY", StringComparison.OrdinalIgnoreCase))
            {
                return ExtractReadyUsername(root);
            }
        }
    }

    private async Task WaitForCommandResponseCoreAsync(
        IDiscordIpcTransport transport,
        string expectedNonce,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var (opcode, payload) = await ReadFrameCoreAsync(transport, cancellationToken);
            if (opcode == OpcodePing)
            {
                await WriteFrameCoreAsync(transport, OpcodePong, payload, cancellationToken);
                continue;
            }

            if (opcode == OpcodeClose)
            {
                var (code, message) = ParseCloseOrError(payload);
                CloseTransportCore();
                throw new DiscordDisconnectedException(
                    string.IsNullOrWhiteSpace(message)
                        ? "Discord closed the IPC connection."
                        : $"{message} (code {code}).");
            }

            if (opcode != OpcodeFrame)
            {
                continue;
            }

            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            var nonce = ReadString(root, "nonce");
            if (!string.Equals(nonce, expectedNonce, StringComparison.Ordinal))
            {
                continue;
            }

            var evt = ReadString(root, "evt");
            if (string.Equals(evt, "ERROR", StringComparison.OrdinalIgnoreCase))
            {
                var (code, message) = ParseEventError(root);
                throw new DiscordIpcException(
                    string.IsNullOrWhiteSpace(message)
                        ? "Discord rejected the Rich Presence update."
                        : message,
                    code);
            }

            return;
        }
    }

    private static async Task WriteFrameCoreAsync(
        IDiscordIpcTransport transport,
        uint opcode,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        var frame = EncodeFrame(opcode, payload);
        await transport.WriteAsync(frame, cancellationToken);
    }

    private static async Task<(uint Opcode, byte[] Payload)> ReadFrameCoreAsync(
        IDiscordIpcTransport transport,
        CancellationToken cancellationToken)
    {
        var header = new byte[8];
        await ReadExactCoreAsync(transport, header, cancellationToken);
        var opcode = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0, 4));
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        if (length > MaxIncomingFrameBytes)
        {
            throw new InvalidDataException("Discord IPC frame exceeded the maximum allowed length.");
        }

        var payload = new byte[length];
        if (length > 0)
        {
            await ReadExactCoreAsync(transport, payload, cancellationToken);
        }

        return (opcode, payload);
    }

    private static async Task ReadExactCoreAsync(
        IDiscordIpcTransport transport,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await transport.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), cancellationToken);
            if (read <= 0)
            {
                throw new DiscordDisconnectedException("Discord closed the IPC pipe.");
            }

            offset += read;
        }
    }

    private static string ExtractReadyUsername(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("user", out var user)
            || user.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        var globalName = ReadString(user, "global_name");
        if (!string.IsNullOrWhiteSpace(globalName))
        {
            return globalName;
        }

        return ReadString(user, "username");
    }

    private static (int? Code, string Message) ParseCloseOrError(byte[] payload)
    {
        if (payload.Length == 0)
        {
            return (null, string.Empty);
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            int? code = root.TryGetProperty("code", out var codeEl) && codeEl.TryGetInt32(out var parsedCode)
                ? parsedCode
                : null;
            return (code, ReadString(root, "message"));
        }
        catch
        {
            return (null, Encoding.UTF8.GetString(payload).Trim());
        }
    }

    private static (int? Code, string Message) ParseEventError(JsonElement root)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return (null, string.Empty);
        }

        int? code = data.TryGetProperty("code", out var codeEl) && codeEl.TryGetInt32(out var parsedCode)
            ? parsedCode
            : null;
        return (code, ReadString(data, "message"));
    }

    private static string ReadString(JsonElement parent, string propertyName)
    {
        return parent.TryGetProperty(propertyName, out var property)
               && property.ValueKind == JsonValueKind.String
            ? (property.GetString() ?? string.Empty).Trim()
            : string.Empty;
    }

    private void CloseTransportCore()
    {
        var transport = Interlocked.Exchange(ref _transport, null);
        _connectedApplicationId = string.Empty;
        if (transport is null)
        {
            return;
        }

        try
        {
            transport.Dispose();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseTransportCore();
        _ioLock.Dispose();
    }
}
