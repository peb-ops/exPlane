using System.Runtime.InteropServices;

namespace ExPlane.Modules.QuickActions;

/// <summary>
/// Master volume and mute of the default playback device (Core Audio). Each call looks the default device up
/// again, so switching outputs (speakers → headphones) is followed without any notification plumbing.
/// </summary>
internal static class SystemVolume
{
    private const int ClsCtxAll = 0x17;
    private const int ERender = 0;
    private const int EMultimedia = 1;

    /// <summary>Level 0–1 and mute state; false when there is no playback device.</summary>
    public static bool TryGet(out float level, out bool muted)
    {
        try
        {
            (level, muted) = Use(e =>
            {
                e.GetMasterVolumeLevelScalar(out var l);
                e.GetMute(out var m);
                return (l, m);
            });
            return true;
        }
        catch (COMException)
        {
            (level, muted) = (0, false);
            return false;
        }
    }

    public static void SetLevel(float level) => TryUse(e => e.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), IntPtr.Zero));

    public static void SetMuted(bool muted) => TryUse(e => e.SetMute(muted, IntPtr.Zero));

    private static void TryUse(Action<IAudioEndpointVolume> action)
    {
        try
        {
            Use(e => { action(e); return 0; });
        }
        catch (COMException)
        {
            // No device, or it went away mid-call: nothing to change.
        }
    }

    private static T Use<T>(Func<IAudioEndpointVolume, T> func)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioEndpointVolume? endpoint = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            device = enumerator.GetDefaultAudioEndpoint(ERender, EMultimedia);
            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var activated);
            endpoint = (IAudioEndpointVolume)activated;
            return func(endpoint);
        }
        finally
        {
            if (endpoint is not null) Marshal.ReleaseComObject(endpoint);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(); // unused; keeps the vtable order
        IMMDevice GetDefaultAudioEndpoint(int dataFlow, int role);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        // Slots before the ones we call are declared only to keep the vtable order.
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar(float level, IntPtr eventContext);
        void GetMasterVolumeLevel();
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr eventContext);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
