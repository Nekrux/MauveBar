using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace MauveBar;

// Only the selected player's own Windows audio sessions, never endpoint/master volume.
// One worker, one replaceable pending write, no persistent COM objects or background polling.
internal sealed class PlayerVolume
{
    internal sealed record Reading(int Pid, float? Level, string Status);
    private sealed record Work(int Pid, PlayerSource Source, AudioRoute Route, float? Value);
    private readonly object _gate = new();
    private readonly Func<MediaState> _current;
    private Work? _pending;
    private bool _busy;
    private volatile Reading _reading = new(0, null, "Nessuna sessione audio");
    public Reading State => _reading;
    public PlayerVolume(Func<MediaState> current) { _current = current; }

    public void Request(MediaState state, float? value = null)
    {
        if (state.AudioPid <= 0 || state.SelectedSource is not { } source || state.SelectedRoute is not { } route) return;
        var work = new Work(state.AudioPid, source, route, value);
        lock (_gate)
        {
            if (_busy)
            {
                if (value.HasValue) _pending = work;
                return;
            }
            _busy = true;
            _ = Task.Run(() => Run(work));
        }
    }

    public void ClearPending(bool discard=false) { if(discard)lock (_gate) _pending = null; }
    private bool StillSelected(Work work)
    {
        var current = _current();
        return current.AudioPid == work.Pid && current.SelectedSource == work.Source && current.SelectedRoute == work.Route;
    }
    private void Run(Work work)
    {
        while (true)
        {
            try
            {
                if (StillSelected(work)) _reading = ReadOrSet(work);
            }
            catch (Exception ex) { _reading = new(work.Pid, null, $"Audio non disponibile (0x{ex.HResult:X8})"); }
            lock (_gate)
            {
                if (_pending is not { } next) { _busy = false; return; }
                _pending = null; work = next;
            }
        }
    }

    private Reading ReadOrSet(Work work)
    {
        var allowed = SourceRules.VolumePids(ProcessSnapshot.Read(), work.Pid, work.Source, work.Route);
        if (allowed.Count == 0) return new(work.Pid, null, "Processo audio non disponibile");
        object? enumerator = null;
        IDevices? devices = null;
        float sum = 0; int count = 0; bool failed = false;
        try
        {
            enumerator = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!);
            if (enumerator is not IDeviceEnumerator e || e.EnumAudioEndpoints(0, 1, out devices) != 0 || devices == null
                || devices.GetCount(out uint endpoints) != 0) return new(work.Pid, null, "Uscite audio non disponibili");
            for (uint i = 0; i < endpoints; i++)
            {
                IDevice? device = null;
                object? manager = null;
                ISessions? sessions = null;
                try
                {
                    if (devices.Item(i, out device) != 0 || device == null) continue;
                    Guid iid = typeof(ISessionManager).GUID;
                    if (device.Activate(ref iid, 23, IntPtr.Zero, out manager) != 0 ||
                        manager is not ISessionManager m || m.GetSessionEnumerator(out sessions) != 0 || sessions == null
                        || sessions.GetCount(out int n) != 0) continue;
                    for (int j = 0; j < n; j++)
                    {
                        object? session = null;
                        try
                        {
                            if (sessions.GetSession(j, out session) != 0 || session is not ISession2 control
                                || control.GetState(out int status) != 0 || status == 2
                                // Nonzero success codes can indicate cross-process sessions: skip them.
                                || control.GetProcessId(out uint pid) != 0 || !allowed.Contains((int)pid)
                                || !ProcessSnapshot.IsOwnSession((int)pid) || session is not IVolume volume) continue;
                            if (work.Value is float requested && StillSelected(work))
                            {
                                Guid context = Guid.Empty;
                                if (volume.SetMasterVolume(Math.Clamp(requested, 0, 1), ref context) != 0) failed = true;
                            }
                            if (volume.GetMasterVolume(out float level) == 0 && float.IsFinite(level)) { sum += level; count++; }
                        }
                        finally { Release(session); }
                    }
                }
                finally { Release(sessions); Release(manager); Release(device); }
            }
        }
        finally { Release(devices); Release(enumerator); }
        return count == 0 ? new(work.Pid, null, "Nessuna sessione audio del player")
            : new(work.Pid, Math.Clamp(sum / count, 0, 1), failed ? "Volume non accettato" : "Volume Windows del player");
    }

    private static void Release(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IDevices? devices);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IDevice? device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsctx, IntPtr activation, [MarshalAs(UnmanagedType.IUnknown)] out object? obj);
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionManager
    {
        [PreserveSig] int GetAudioSessionControl(ref Guid guid, uint flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(ref Guid guid, uint flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out ISessions? sessions);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object? session);
    }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISession2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(ref Guid group, ref Guid context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
    }
}
