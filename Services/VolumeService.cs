using System.Runtime.InteropServices;
using Mystral.Infrastructure.Audio;

namespace Mystral.Services;

/// <summary>
/// Controls the volume and mute of the app the current media session comes from,
/// through its own Core Audio sessions on the default output device (the per-app
/// level in the Windows volume mixer), never the system output volume. An app can
/// own several sessions (browser helper processes, multiple streams); all of them
/// are set together. When the app has no audio session, <see cref="IsAvailable"/>
/// is false and there is nothing to control.
/// </summary>
public sealed class VolumeService : IDisposable
{
    private const int ClsctxAll = 23;

    private readonly Guid _eventContext = Guid.NewGuid();
    private readonly object _gate = new();
    private readonly Dictionary<string, TrackedSession> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AudioSessionOwner> _ownerCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _resolvedTargetPaths = new(StringComparer.OrdinalIgnoreCase);
    private IMMDeviceEnumerator? _deviceEnumerator;
    private IAudioSessionManager2? _sessionManager;
    private string _deviceId = string.Empty;
    private string _targetApp = string.Empty;
    private AppAudioIdentity _identity = AppAudioSessionMatcher.Describe(null);
    private volatile bool _isStale;
    private bool _disposed;

    /// <summary>
    /// Raised, possibly on a Core Audio thread, when the app's level or mute changes
    /// outside Mystral or when its sessions come and go. Call <see cref="RefreshIfStale"/>
    /// on the UI thread before reading the new state.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>The media session's SourceAppUserModelId being controlled.</summary>
    public string TargetApp => _targetApp;

    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                return _sessions.Count > 0;
            }
        }
    }

    /// <summary>Number of audio sessions currently matched to the target app.</summary>
    public int SessionCount
    {
        get
        {
            lock (_gate)
            {
                return _sessions.Count;
            }
        }
    }

    public float Volume
    {
        get => ReadState().Volume;
        set
        {
            var level = Math.Clamp(value, 0f, 1f);
            ForEachSession(volume =>
            {
                var context = _eventContext;
                volume.SetMasterVolume(level, ref context);
            });
        }
    }

    public bool IsMuted
    {
        get => ReadState().IsMuted;
        set
        {
            ForEachSession(volume =>
            {
                var context = _eventContext;
                volume.SetMute(value, ref context);
            });
        }
    }

    public void ToggleMute()
    {
        IsMuted = !IsMuted;
    }

    /// <summary>Points the control at another media app and finds its sessions.</summary>
    public void SetTargetApp(string? sourceAppUserModelId)
    {
        var target = (sourceAppUserModelId ?? string.Empty).Trim();
        if (string.Equals(target, _targetApp, StringComparison.Ordinal) && !_isStale)
        {
            return;
        }

        if (!string.Equals(target, _targetApp, StringComparison.Ordinal))
        {
            _targetApp = target;
            _identity = DescribeTarget(target);
            ReleaseAllSessions();
        }

        Refresh();
    }

    public void RefreshIfStale()
    {
        if (_isStale)
        {
            Refresh();
        }
    }

    /// <summary>
    /// Re-enumerates the default device's sessions, picking up sessions the app
    /// opened since the last call and dropping expired ones. Returns true when the
    /// set of matched sessions changed.
    /// </summary>
    public bool Refresh()
    {
        if (_disposed)
        {
            return false;
        }

        _isStale = false;
        if (_identity.IsEmpty)
        {
            return ReleaseAllSessions();
        }

        var manager = GetSessionManager();
        if (manager is null || manager.GetSessionEnumerator(out var enumerator) != 0 || enumerator is null)
        {
            return ReleaseAllSessions();
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var added = new List<TrackedSession>();
        try
        {
            enumerator.GetCount(out var count);
            for (var index = 0; index < count; index++)
            {
                if (enumerator.GetSession(index, out var control) != 0 || control is null)
                {
                    continue;
                }

                var keep = false;
                try
                {
                    if (control.IsSystemSoundsSession() == 0
                        || control.GetState(out var state) != 0
                        || state == AudioSessionState.Expired
                        // A session shared by several processes reports AUDCLNT_S_NO_SINGLE_PROCESS, a success code.
                        || control.GetProcessId(out var processId) < 0
                        || processId == 0)
                    {
                        continue;
                    }

                    var instanceId = ReadString(control.GetSessionInstanceIdentifier(out var instancePointer), instancePointer);
                    if (instanceId.Length == 0)
                    {
                        continue;
                    }

                    var owner = GetOwner(instanceId, processId);
                    if (!AppAudioSessionMatcher.Matches(_identity, owner))
                    {
                        continue;
                    }

                    seen.Add(instanceId);
                    lock (_gate)
                    {
                        if (_sessions.ContainsKey(instanceId))
                        {
                            continue;
                        }
                    }

                    if (control is not ISimpleAudioVolume volume)
                    {
                        continue;
                    }

                    var tracked = new TrackedSession(instanceId, control, volume, new SessionEvents(this, instanceId));
                    if (control.RegisterAudioSessionNotification(tracked.Events) == 0)
                    {
                        tracked.IsRegistered = true;
                    }

                    added.Add(tracked);
                    keep = true;
                }
                catch (Exception exception) when (exception is COMException or InvalidCastException)
                {
                }
                finally
                {
                    if (!keep)
                    {
                        Marshal.ReleaseComObject(control);
                    }
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }

        List<TrackedSession> removed;
        lock (_gate)
        {
            removed = _sessions.Values.Where(session => !seen.Contains(session.InstanceId)).ToList();
            foreach (var session in removed)
            {
                _sessions.Remove(session.InstanceId);
            }

            foreach (var session in added)
            {
                _sessions[session.InstanceId] = session;
            }
        }

        foreach (var session in removed)
        {
            Release(session);
        }

        TrimOwnerCache(seen);
        return removed.Count > 0 || added.Count > 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseAllSessions();
        ReleaseSessionManager();
        if (_deviceEnumerator is not null)
        {
            Marshal.ReleaseComObject(_deviceEnumerator);
            _deviceEnumerator = null;
        }
    }

    private (float Volume, bool IsMuted) ReadState()
    {
        var states = new List<(float, bool)>();
        ForEachSession(volume =>
        {
            if (volume.GetMasterVolume(out var level) == 0 && volume.GetMute(out var muted) == 0)
            {
                states.Add((level, muted));
            }
        });
        return AppAudioSessionMatcher.Combine(states);
    }

    private void ForEachSession(Action<ISimpleAudioVolume> action)
    {
        TrackedSession[] sessions;
        lock (_gate)
        {
            sessions = _sessions.Values.ToArray();
        }

        foreach (var session in sessions)
        {
            try
            {
                action(session.Volume);
            }
            catch (Exception exception) when (exception is COMException or InvalidComObjectException)
            {
                _isStale = true;
            }
        }
    }

    private AppAudioIdentity DescribeTarget(string target)
    {
        var identity = AppAudioSessionMatcher.Describe(target);
        if (target.Length == 0 || !string.IsNullOrEmpty(identity.PackageFamilyName)
            || target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return identity;
        }

        // IDs such as Firefox's hash name no executable; ask the Start menu entry.
        if (!_resolvedTargetPaths.TryGetValue(target, out var path))
        {
            path = AppUserModelInterop.TryGetTargetPath(target);
            _resolvedTargetPaths[target] = path;
        }

        return AppAudioSessionMatcher.Describe(target, path);
    }

    private AudioSessionOwner GetOwner(string instanceId, uint processId)
    {
        // Instance identifiers usually embed the process ID; a shared session's does not.
        var key = $"{processId}|{instanceId}";
        if (_ownerCache.TryGetValue(key, out var owner))
        {
            return owner;
        }

        var (path, family) = ProcessIdentityInterop.Describe(processId);
        owner = new AudioSessionOwner(path, family);
        _ownerCache[key] = owner;
        return owner;
    }

    private void TrimOwnerCache(HashSet<string> seen)
    {
        if (_ownerCache.Count <= 256)
        {
            return;
        }

        foreach (var key in _ownerCache.Keys.Where(key => !seen.Contains(key[(key.IndexOf('|') + 1)..])).ToArray())
        {
            _ownerCache.Remove(key);
        }
    }

    private IAudioSessionManager2? GetSessionManager()
    {
        try
        {
            _deviceEnumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumerator();
            _deviceEnumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var device);
            if (device is null)
            {
                ReleaseSessionManager();
                return null;
            }

            try
            {
                var deviceId = device.GetId(out var id) == 0 ? id ?? string.Empty : string.Empty;
                if (_sessionManager is not null && string.Equals(deviceId, _deviceId, StringComparison.Ordinal))
                {
                    return _sessionManager;
                }

                // The default output changed: sessions belong to a device, so start over.
                ReleaseAllSessions();
                ReleaseSessionManager();
                var iid = typeof(IAudioSessionManager2).GUID;
                device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out var activated);
                _sessionManager = activated as IAudioSessionManager2;
                _deviceId = deviceId;
                return _sessionManager;
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException)
        {
            ReleaseSessionManager();
            return null;
        }
    }

    private void ReleaseSessionManager()
    {
        if (_sessionManager is not null)
        {
            Marshal.ReleaseComObject(_sessionManager);
            _sessionManager = null;
        }

        _deviceId = string.Empty;
    }

    private bool ReleaseAllSessions()
    {
        TrackedSession[] sessions;
        lock (_gate)
        {
            sessions = _sessions.Values.ToArray();
            _sessions.Clear();
        }

        foreach (var session in sessions)
        {
            Release(session);
        }

        return sessions.Length > 0;
    }

    private static void Release(TrackedSession session)
    {
        try
        {
            if (session.IsRegistered)
            {
                session.Control.UnregisterAudioSessionNotification(session.Events);
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidComObjectException)
        {
        }

        try
        {
            Marshal.ReleaseComObject(session.Control);
        }
        catch (InvalidComObjectException)
        {
        }
    }

    private static string ReadString(int result, IntPtr pointer)
    {
        if (pointer == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            return result == 0 ? Marshal.PtrToStringUni(pointer) ?? string.Empty : string.Empty;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    private void OnSessionEvent(Guid eventContext, bool sessionSetChanged)
    {
        if (_disposed || (!sessionSetChanged && eventContext == _eventContext))
        {
            return;
        }

        if (sessionSetChanged)
        {
            _isStale = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class TrackedSession(
        string instanceId,
        IAudioSessionControl2 control,
        ISimpleAudioVolume volume,
        SessionEvents events)
    {
        public string InstanceId { get; } = instanceId;
        public IAudioSessionControl2 Control { get; } = control;
        public ISimpleAudioVolume Volume { get; } = volume;
        public SessionEvents Events { get; } = events;
        public bool IsRegistered { get; set; }
    }

    /// <summary>Core Audio calls these on its own threads.</summary>
    [ComVisible(true)]
    private sealed class SessionEvents(VolumeService owner, string instanceId) : IAudioSessionEvents
    {
        public string InstanceId { get; } = instanceId;

        public int OnDisplayNameChanged(string newDisplayName, ref Guid eventContext) => 0;

        public int OnIconPathChanged(string newIconPath, ref Guid eventContext) => 0;

        public int OnSimpleVolumeChanged(float newVolume, bool newMute, ref Guid eventContext)
        {
            owner.OnSessionEvent(eventContext, sessionSetChanged: false);
            return 0;
        }

        public int OnChannelVolumeChanged(uint channelCount, IntPtr newChannelVolumeArray, uint changedChannel, ref Guid eventContext) => 0;

        public int OnGroupingParamChanged(ref Guid newGroupingParam, ref Guid eventContext) => 0;

        public int OnStateChanged(AudioSessionState newState)
        {
            if (newState == AudioSessionState.Expired)
            {
                owner.OnSessionEvent(Guid.Empty, sessionSetChanged: true);
            }

            return 0;
        }

        public int OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason)
        {
            owner.OnSessionEvent(Guid.Empty, sessionSetChanged: true);
            return 0;
        }
    }
}
