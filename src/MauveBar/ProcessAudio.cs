using System;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;

namespace MauveBar;

// Windows process-loopback (NOT endpoint/system loopback). A single MTA thread owns all
// audio interfaces. No audio files, microphone, hooks, injected DLLs or network access.
internal sealed class ProcessAudio : IDisposable
{
    private readonly Spectrum _spectrum;
    private readonly AutoResetEvent _changed = new(false);
    private readonly Thread _thread;
    private volatile int _desiredPid, _capturedPid;
    private volatile bool _stopping;
    private volatile bool _analysisEnabled = true;
    private volatile string _status = "Inattivo";

    public ProcessAudio(Spectrum spectrum)
    {
        _spectrum = spectrum;
        _thread = new Thread(Worker) { IsBackground = true, Name = "MauveBar audio", Priority = ThreadPriority.BelowNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }
    public string Status => _status;
    public int CapturedPid => _capturedPid;
    public int DesiredPid => _desiredPid;
    public bool AnalysisEnabled => _analysisEnabled;
    public void SetAnalysisEnabled(bool enabled) => _analysisEnabled = enabled;
    public void SetTarget(int pid)
    {
        if (_stopping || _desiredPid == pid) return;
        _desiredPid = pid;
        _changed.Set();
    }

    private void Worker()
    {
        int hr = CoInitializeEx(IntPtr.Zero, 0); // COINIT_MULTITHREADED
        if (hr < 0) { _status = $"COM non disponibile (0x{hr:X8})"; return; }
        try
        {
            while (!_stopping)
            {
                int pid = _desiredPid;
                if (pid == 0)
                {
                    _status = "Inattivo"; _changed.WaitOne(); continue;
                }
                if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
                {
                    _status = "Acquisizione per processo non supportata da questa versione di Windows";
                    _changed.WaitOne(); continue;
                }
                try { Capture(pid); }
                catch (Exception ex)
                {
                    _status = $"Acquisizione non disponibile (0x{ex.HResult:X8})";
                    _capturedPid = 0; _spectrum.Reset();
                    // Rate-limit retries; never fall back to recording the system mix.
                    if (!_stopping && _desiredPid == pid) _changed.WaitOne(5000);
                }
                finally
                {
                    _capturedPid = 0;
                    _spectrum.Reset();
                }
            }
        }
        finally { CoUninitialize(); }
    }

    private unsafe void Capture(int pid)
    {
        // Revalidate the PID and Windows logon session before calling WASAPI.
        if (!IsPermittedProcess(pid)) throw new InvalidOperationException("Processo musicale non più disponibile");
        _status = $"Connessione audio PID {pid}";
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        bool started = false;
        using var audioReady = new AutoResetEvent(false);
        try
        {
            client = Activate(pid);
            if (client == null || _stopping || _desiredPid != pid || !IsPermittedProcess(pid)) return;
            WaveFormat format = new()
            {
                FormatTag = 1, Channels = 2, SamplesPerSec = 44100,
                AvgBytesPerSec = 176400, BlockAlign = 4, BitsPerSample = 16, ExtraSize = 0
            };
            Check(client.Initialize(0, 0x80060000u, 0, 0, ref format, IntPtr.Zero));

            Guid iidCapture = typeof(IAudioCaptureClient).GUID;
            Check(client.GetService(ref iidCapture, out IntPtr ptr));
            try { capture = (IAudioCaptureClient)Marshal.GetObjectForIUnknown(ptr); }
            finally { if (ptr != IntPtr.Zero) Marshal.Release(ptr); }
            Check(client.SetEventHandle(audioReady.SafeWaitHandle.DangerousGetHandle()));
            Check(client.Start()); started = true;
            _capturedPid = pid;
            _status = $"Audio per processo · PID {pid}";
            _spectrum.Reset();

            WaitHandle[] handles = { _changed, audioReady };
            long lastData = Environment.TickCount64;
            long lastFrame = 0;
            bool cleared = false, analysisWasEnabled = true;
            while (!_stopping && _desiredPid == pid)
            {
                int signal = WaitHandle.WaitAny(handles, 250);
                long now = Environment.TickCount64;
                if (_stopping || _desiredPid != pid) break;
                bool analyze = _analysisEnabled;
                if (analyze != analysisWasEnabled) { _spectrum.Reset(); analysisWasEnabled = analyze; }
                if (signal == WaitHandle.WaitTimeout || signal == 0)
                {
                    if (!cleared && now - lastData >= 250)
                    { _spectrum.Reset(); cleared = true; }
                    continue;
                }

                bool received = false;
                // Drain each capture packet. ReleaseBuffer always pairs with GetBuffer.
                // Bound the loop in case the producer outruns us.
                for (int packet = 0; packet < 128 && !_stopping && _desiredPid == pid; packet++)
                {
                    Check(capture.GetNextPacketSize(out uint frames));
                    if (frames == 0) break;
                    int result = capture.GetBuffer(out IntPtr data, out frames, out uint flags, out _, out _);
                    Check(result);
                    if (frames == 0) break; // AUDCLNT_S_BUFFER_EMPTY
                    try
                    {
                        if (!analyze) continue; // release packet in finally without copying samples or doing FFT
                        if ((flags & 1) != 0) _spectrum.Reset(); // discontinuity
                        int count = (int)Math.Min(frames, (uint)Spectrum.Size);
                        if ((flags & 2) != 0 || data == IntPtr.Zero)
                            for (int i = 0; i < count; i++) _spectrum.Push(0);
                        else
                        {
                            short* pcm = (short*)data;
                            int start = checked((int)frames - count);
                            for (int i = start; i < (int)frames; i++)
                                _spectrum.Push((pcm[i * 2] + pcm[i * 2 + 1]) / 65536.0);
                        }
                        received = true;
                    }
                    finally { Check(capture.ReleaseBuffer(frames)); }
                }
                if (received && analyze)
                {
                    lastData = now; cleared = false;
                    if (now - lastFrame >= 50) { _spectrum.Calculate(); lastFrame = now; }
                }
                else if (!cleared && now - lastData >= 250)
                { _spectrum.Reset(); cleared = true; }
            }
        }
        finally
        {
            try { if (started && client != null) client.Stop(); } catch { }
            ReleaseCom(capture); ReleaseCom(client);
        }
    }

    private static bool IsPermittedProcess(int pid)
    {
        if (!ProcessSnapshot.IsOwnSession(pid)) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            string file = process.ProcessName + ".exe";
            return SourceRules.IsFastProcess(file) || SourceRules.IsSpotifyProcess(file) || SourceRules.IsSoloProcess(file);
        }
        catch { return false; }
    }

    // Only one activation can be in flight. If a provider stalls, the UI stays responsive
    // and no new activation starts until it finishes. On shutdown, late results are discarded.
    private IAudioClient? Activate(int pid)
    {
        var request = new ActivationRequest((uint)pid);
        IActivateAudioInterfaceAsyncOperation? operation = null;
        try
        {
            Guid iid = typeof(IAudioClient).GUID;
            int hr = ActivateAudioInterfaceAsync("VAD\\Process_Loopback", ref iid, request.Variant, request, out operation);
            request.CallReturned(hr >= 0);
            Check(hr);
            long start = Environment.TickCount64;
            while (!request.Ready.WaitOne(250))
            {
                if (_stopping) { request.Abandon(); return null; }
                if (Environment.TickCount64 - start > 10000)
                    _status = "Attesa risposta audio di Windows (nessuna nuova richiesta accodata)";
            }

            var result = request.Take();
            try
            {
                Check(result.Hr);
                if (result.Pointer == IntPtr.Zero) throw new COMException("Audio client assente");
                return (IAudioClient)Marshal.GetObjectForIUnknown(result.Pointer);
            }
            finally { if (result.Pointer != IntPtr.Zero) Marshal.Release(result.Pointer); }
        }
        finally
        {
            // CallReturned is also necessary if P/Invoke itself failed before invoking Windows.
            request.CallReturned(false);
            request.Abandon();
            ReleaseCom(operation);
        }
    }

    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    private static void ReleaseCom(object? obj)
    {
        try { if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj); }
        catch { }
    }

    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true; _changed.Set();
        // Normally exits immediately; don't let shutdown hang on an OS activation.
        if (_thread.Join(700)) _changed.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormat
    {
        public ushort FormatTag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("Mmdevapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath, ref Guid riid,
        IntPtr activationParams, IActivateAudioInterfaceCompletionHandler handler,
        out IActivateAudioInterfaceAsyncOperation operation);

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, ref WaveFormat format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, ref WaveFormat format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid riid, out IntPtr service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}

// Explicit COM-visible handler, agile because Windows may complete the call from another MTA thread.
[ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IActivateAudioInterfaceAsyncOperation
{
    [PreserveSig] int GetActivateResult(out int activationResult, out IntPtr activatedInterface);
}

[ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IActivateAudioInterfaceCompletionHandler
{
    [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
}

[ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAgileObject { }

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class ActivationRequest : IActivateAudioInterfaceCompletionHandler, IAgileObject
{
    private readonly object _gate = new();
    private IntPtr _params, _variant, _result;
    private int _hr;
    private bool _returned, _completed, _abandoned;
    internal readonly ManualResetEvent Ready = new(false);
    internal IntPtr Variant => _variant;

    [StructLayout(LayoutKind.Sequential)]
    private struct Parameters { public int Type; public uint TargetPid; public int Mode; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public uint Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Explicit)]
    private struct VariantBlob
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public Blob Blob;
    }

    internal ActivationRequest(uint pid)
    {
        try
        {
            _params = Marshal.AllocCoTaskMem(Marshal.SizeOf<Parameters>());
            Marshal.StructureToPtr(new Parameters { Type = 1, TargetPid = pid, Mode = 0 }, _params, false);
            _variant = Marshal.AllocCoTaskMem(Marshal.SizeOf<VariantBlob>());
            Marshal.StructureToPtr(new VariantBlob
            {
                Type = 65, // VT_BLOB
                Blob = new Blob { Size = (uint)Marshal.SizeOf<Parameters>(), Data = _params }
            }, _variant, false);
        }
        catch { Free(); Ready.Dispose(); throw; }
    }

    public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
    {
        int hr;
        IntPtr ptr = IntPtr.Zero;
        try
        {
            int callResult = operation.GetActivateResult(out int activation, out ptr);
            hr = callResult < 0 ? callResult : activation;
        }
        catch (Exception ex) { hr = ex.HResult; }
        lock (_gate)
        {
            _hr = hr; _completed = true;
            if (_abandoned)
            {
                if (ptr != IntPtr.Zero) Marshal.Release(ptr);
            }
            else
            {
                _result = ptr; Ready.Set();
            }
            if (_returned) Free();
        }
        return 0;
    }

    internal void CallReturned(bool success)
    {
        lock (_gate)
        {
            if (_returned) return;
            _returned = true;
            if (!success || _completed) Free();
        }
    }

    internal (int Hr, IntPtr Pointer) Take()
    {
        lock (_gate)
        {
            IntPtr ptr = _result; _result = IntPtr.Zero;
            return (_hr, ptr);
        }
    }

    internal void Abandon()
    {
        lock (_gate)
        {
            if (_abandoned) return;
            _abandoned = true;
            if (_result != IntPtr.Zero) { Marshal.Release(_result); _result = IntPtr.Zero; }
            Ready.Dispose();
        }
    }

    private void Free()
    {
        if (_variant != IntPtr.Zero) { Marshal.FreeCoTaskMem(_variant); _variant = IntPtr.Zero; }
        if (_params != IntPtr.Zero) { Marshal.FreeCoTaskMem(_params); _params = IntPtr.Zero; }
    }
}
