using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mystral.Infrastructure.Audio;

// Core Audio per-application session interop: IAudioSessionManager2 →
// IAudioSessionEnumerator → IAudioSessionControl2 → ISimpleAudioVolume.

[ComImport]
[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    // IAudioSessionManager
    [PreserveSig]
    int GetAudioSessionControl(IntPtr audioSessionGuid, int streamFlags, out IntPtr sessionControl);

    [PreserveSig]
    int GetSimpleAudioVolume(IntPtr audioSessionGuid, int streamFlags, out IntPtr audioVolume);

    // IAudioSessionManager2
    [PreserveSig]
    int GetSessionEnumerator([MarshalAs(UnmanagedType.Interface)] out IAudioSessionEnumerator sessionEnum);

    [PreserveSig]
    int RegisterSessionNotification(IntPtr sessionNotification);

    [PreserveSig]
    int UnregisterSessionNotification(IntPtr sessionNotification);

    [PreserveSig]
    int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);

    [PreserveSig]
    int UnregisterDuckNotification(IntPtr duckNotification);
}

[ComImport]
[Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig]
    int GetCount(out int sessionCount);

    [PreserveSig]
    int GetSession(int sessionIndex, [MarshalAs(UnmanagedType.Interface)] out IAudioSessionControl2 session);
}

/// <summary>IAudioSessionControl followed by the IAudioSessionControl2 additions.</summary>
[ComImport]
[Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    // IAudioSessionControl
    [PreserveSig]
    int GetState(out AudioSessionState state);

    [PreserveSig]
    int GetDisplayName(out IntPtr displayName);

    [PreserveSig]
    int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);

    [PreserveSig]
    int GetIconPath(out IntPtr iconPath);

    [PreserveSig]
    int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);

    [PreserveSig]
    int GetGroupingParam(out Guid groupingParam);

    [PreserveSig]
    int SetGroupingParam(ref Guid groupingParam, ref Guid eventContext);

    [PreserveSig]
    int RegisterAudioSessionNotification(IAudioSessionEvents client);

    [PreserveSig]
    int UnregisterAudioSessionNotification(IAudioSessionEvents client);

    // IAudioSessionControl2
    [PreserveSig]
    int GetSessionIdentifier(out IntPtr sessionId);

    [PreserveSig]
    int GetSessionInstanceIdentifier(out IntPtr sessionInstanceId);

    [PreserveSig]
    int GetProcessId(out uint processId);

    /// <summary>Returns S_OK (0) for the system sounds session, S_FALSE (1) otherwise.</summary>
    [PreserveSig]
    int IsSystemSoundsSession();

    [PreserveSig]
    int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
}

[ComImport]
[Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig]
    int SetMasterVolume(float level, ref Guid eventContext);

    [PreserveSig]
    int GetMasterVolume(out float level);

    [PreserveSig]
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);

    [PreserveSig]
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport]
[Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEvents
{
    [PreserveSig]
    int OnDisplayNameChanged([MarshalAs(UnmanagedType.LPWStr)] string newDisplayName, ref Guid eventContext);

    [PreserveSig]
    int OnIconPathChanged([MarshalAs(UnmanagedType.LPWStr)] string newIconPath, ref Guid eventContext);

    [PreserveSig]
    int OnSimpleVolumeChanged(float newVolume, [MarshalAs(UnmanagedType.Bool)] bool newMute, ref Guid eventContext);

    [PreserveSig]
    int OnChannelVolumeChanged(uint channelCount, IntPtr newChannelVolumeArray, uint changedChannel, ref Guid eventContext);

    [PreserveSig]
    int OnGroupingParamChanged(ref Guid newGroupingParam, ref Guid eventContext);

    [PreserveSig]
    int OnStateChanged(AudioSessionState newState);

    [PreserveSig]
    int OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason);
}

internal enum AudioSessionState
{
    Inactive = 0,
    Active = 1,
    Expired = 2
}

internal enum AudioSessionDisconnectReason
{
    DeviceRemoval = 0,
    ServerShutdown = 1,
    FormatChanged = 2,
    SessionLogoff = 3,
    SessionDisconnected = 4,
    ExclusiveModeOverride = 5
}

/// <summary>Reads a running process's executable path and package identity.</summary>
internal static class ProcessIdentityInterop
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackageFamilyName(IntPtr process, ref uint packageFamilyNameLength, StringBuilder? packageFamilyName);

    public static (string ExecutablePath, string PackageFamilyName) Describe(uint processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return (string.Empty, string.Empty);
        }

        try
        {
            var path = string.Empty;
            var size = 1024u;
            var buffer = new StringBuilder((int)size);
            if (QueryFullProcessImageName(handle, 0, buffer, ref size))
            {
                path = buffer.ToString();
            }

            var family = string.Empty;
            var familyLength = 0u;
            if (GetPackageFamilyName(handle, ref familyLength, null) == ErrorInsufficientBuffer && familyLength > 0)
            {
                var familyBuffer = new StringBuilder((int)familyLength);
                if (GetPackageFamilyName(handle, ref familyLength, familyBuffer) == 0)
                {
                    family = familyBuffer.ToString();
                }
            }

            return (path, family);
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}

/// <summary>Resolves an AppUserModelID through the shell's Applications folder.</summary>
internal static class AppUserModelInterop
{
    private const int SigdnNormalDisplay = 0;
    private const int SiigbfBiggerSizeOk = 0x00000001;
    private const int SiigbfIconOnly = 0x00000004;

    private static readonly Guid ShellItem2Id = new("7E9FB0D3-919F-4307-AB2E-9B1860310C93");

    // PKEY_Link_TargetParsingPath {B9B4B3FC-2B51-4A42-B5D8-324146AFCF25}, 2
    private static readonly PropertyKey LinkTargetParsingPath = new(new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), 2);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid formatId, int propertyId)
    {
        public readonly Guid FormatId = formatId;
        public readonly int PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeSize(int width, int height)
    {
        public readonly int Width = width;
        public readonly int Height = height;
    }

    [ComImport]
    [Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        // IShellItem
        [PreserveSig] int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, out IntPtr result);
        [PreserveSig] int GetParent(out IntPtr parent);
        [PreserveSig] int GetDisplayName(int nameType, out IntPtr name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(IntPtr item, uint hint, out int order);

        // IShellItem2
        [PreserveSig] int GetPropertyStore(int flags, ref Guid riid, out IntPtr store);
        [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, IntPtr createObject, ref Guid riid, out IntPtr store);
        [PreserveSig] int GetPropertyStoreForKeys(IntPtr keys, uint keyCount, int flags, ref Guid riid, out IntPtr store);
        [PreserveSig] int GetPropertyDescriptionList(ref PropertyKey key, ref Guid riid, out IntPtr list);
        [PreserveSig] int Update(IntPtr bindContext);
        [PreserveSig] int GetProperty(ref PropertyKey key, IntPtr value);
        [PreserveSig] int GetCLSID(ref PropertyKey key, out Guid clsid);
        [PreserveSig] int GetFileTime(ref PropertyKey key, out long fileTime);
        [PreserveSig] int GetInt32(ref PropertyKey key, out int value);
        [PreserveSig] int GetString(ref PropertyKey key, out IntPtr value);
    }

    [ComImport]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out IntPtr hBitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        string path,
        IntPtr bindContext,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem2 item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    /// <summary>The executable a desktop app's Start menu entry points to, or empty.</summary>
    public static string TryGetTargetPath(string appUserModelId)
    {
        return TryGetAppInfo(appUserModelId).TargetPath;
    }

    /// <summary>
    /// Reads the shell display name and desktop target executable path for an AppUserModelID.
    /// </summary>
    public static (string DisplayName, string TargetPath) TryGetAppInfo(string appUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId))
        {
            return (string.Empty, string.Empty);
        }

        IShellItem2? item = null;
        try
        {
            var riid = ShellItem2Id;
            if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + appUserModelId.Trim(), IntPtr.Zero, ref riid, out item) != 0
                || item is null)
            {
                return (string.Empty, string.Empty);
            }

            var displayName = ReadCoTaskString(item.GetDisplayName(SigdnNormalDisplay, out var namePtr), namePtr);
            var key = LinkTargetParsingPath;
            var targetPath = ReadCoTaskString(item.GetString(ref key, out var pathPtr), pathPtr);
            return (displayName, targetPath);
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException or ArgumentException)
        {
            return (string.Empty, string.Empty);
        }
        finally
        {
            if (item is not null)
            {
                Marshal.ReleaseComObject(item);
            }
        }
    }

    /// <summary>Extracts a small frozen icon for an AppUserModelID from the shell Applications folder.</summary>
    public static ImageSource? TryGetIcon(string appUserModelId, int pixelSize = 16)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId) || pixelSize <= 0)
        {
            return null;
        }

        IShellItem2? item = null;
        var hBitmap = IntPtr.Zero;
        try
        {
            var riid = ShellItem2Id;
            if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + appUserModelId.Trim(), IntPtr.Zero, ref riid, out item) != 0
                || item is not IShellItemImageFactory imageFactory)
            {
                return null;
            }

            if (imageFactory.GetImage(
                    new NativeSize(pixelSize, pixelSize),
                    SiigbfIconOnly | SiigbfBiggerSizeOk,
                    out hBitmap) != 0
                || hBitmap == IntPtr.Zero)
            {
                return null;
            }

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(pixelSize, pixelSize));
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
            {
                DeleteObject(hBitmap);
            }

            if (item is not null)
            {
                Marshal.ReleaseComObject(item);
            }
        }
    }

    /// <summary>Extracts a small frozen icon from an executable file on disk.</summary>
    public static ImageSource? TryExtractExecutableIcon(string executablePath, int pixelSize = 16)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || pixelSize <= 0 || !File.Exists(executablePath))
        {
            return null;
        }

        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(executablePath);
            if (icon is null)
            {
                return null;
            }

            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(pixelSize, pixelSize));
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }

    private static string ReadCoTaskString(int hresult, IntPtr pointer)
    {
        if (pointer == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            return hresult == 0 ? (Marshal.PtrToStringUni(pointer) ?? string.Empty).Trim() : string.Empty;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }
}
