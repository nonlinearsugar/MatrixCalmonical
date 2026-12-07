using System.Runtime.InteropServices;

namespace MatrixCalmonical;

/// <summary>
/// Lightweight Win32 Core Audio (mmdevapi.dll) controller providing:
/// 1. Active-audio endpoint detection via IAudioMeterInformation::GetPeakValue so MatrixCalmonical never blasts over
///    music, calls, or videos already playing on the workstation.
/// 2. Real-time WASAPI Loopback 3-band energy/onset envelope analysis in volatile memory for audio-reactive rain.
/// </summary>
internal static class CoreAudioController
{
    private static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioMeterInformation = new("C02216F6-8C67-4B5B-9D00-D008E73E0064");
    private static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IidIAudioCaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    private static readonly Guid KsDataFormatSubtypeIeeeFloat = new("00000003-0000-0010-8000-00AA00389B71");

    private const int ERender = 0;
    private const int EMultimedia = 1;
    private const uint ClsctxInprocServer = 0x1;
    private const int AudclntSharemodeShared = 0;
    private const uint AudclntStreamflagsLoopback = 0x00020000;
    private const ushort WaveFormatIeeeFloat = 0x0003;
    private const ushort WaveFormatPcm = 0x0001;
    private const ushort WaveFormatExtensible = 0xFFFE;

    public static bool TryGetDefaultRenderPeak(out float peakValue)
    {
        peakValue = 0f;
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        object? meterObj = null;
        try
        {
            Type? comType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator, throwOnError: false);
            if (comType is null)
            {
                return false;
            }

            enumerator = Activator.CreateInstance(comType) as IMMDeviceEnumerator;
            if (enumerator is null || enumerator.GetDefaultAudioEndpoint(ERender, EMultimedia, out device) != 0 || device is null)
            {
                return false;
            }

            Guid iid = IidIAudioMeterInformation;
            if (device.Activate(ref iid, ClsctxInprocServer, IntPtr.Zero, out meterObj) != 0 ||
                meterObj is not IAudioMeterInformation meter)
            {
                return false;
            }

            if (meter.GetPeakValue(out float p) == 0 && float.IsFinite(p))
            {
                peakValue = Math.Clamp(p, 0f, 1f);
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            ReleaseComBestEffort(meterObj);
            ReleaseComBestEffort(device);
            ReleaseComBestEffort(enumerator);
        }
    }

    public static bool IsExternalAudioPlaying(float threshold = 0.0025f, int samples = 3, int sampleIntervalMs = 25)
    {
        try
        {
            float maxPeak = 0f;
            int count = Math.Clamp(samples, 1, 6);
            for (int i = 0; i < count; i++)
            {
                if (TryGetDefaultRenderPeak(out float p) && p > maxPeak)
                {
                    maxPeak = p;
                    if (maxPeak >= threshold)
                    {
                        return true;
                    }
                }
                if (i + 1 < count && sampleIntervalMs > 0)
                {
                    Thread.Sleep(sampleIntervalMs);
                }
            }
            return maxPeak >= threshold;
        }
        catch
        {
            return false;
        }
    }

    internal static void ReleaseComBestEffort(object? comObj)
    {
        if (comObj is not null && Marshal.IsComObject(comObj))
        {
            try { Marshal.ReleaseComObject(comObj); } catch { }
        }
    }

    public readonly record struct AudioEnvelopeSnapshot(double Bass, double Mid, double Onset, bool Active);

    public sealed class WasapiLoopbackAnalyzer : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly Thread _worker;
        private double _bass;
        private double _mid;
        private double _onset;
        private volatile bool _active;
        private int _disposed;

        public WasapiLoopbackAnalyzer()
        {
            _worker = new Thread(CaptureLoop)
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "MatrixCalmonical_WasapiLoopback"
            };
            _worker.Start();
        }

        public AudioEnvelopeSnapshot ReadSnapshot() => new(
            Volatile.Read(ref _bass),
            Volatile.Read(ref _mid),
            Volatile.Read(ref _onset),
            _active);

        private unsafe void CaptureLoop()
        {
            IMMDeviceEnumerator? enumerator = null;
            IMMDevice? device = null;
            object? clientObj = null;
            object? captureObj = null;
            IntPtr waveFormatPtr = IntPtr.Zero;
            bool started = false;

            try
            {
                Type? comType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator, throwOnError: false);
                if (comType is null)
                {
                    return;
                }

                enumerator = Activator.CreateInstance(comType) as IMMDeviceEnumerator;
                if (enumerator is null || enumerator.GetDefaultAudioEndpoint(ERender, EMultimedia, out device) != 0 || device is null)
                {
                    return;
                }

                Guid iidClient = IidIAudioClient;
                if (device.Activate(ref iidClient, ClsctxInprocServer, IntPtr.Zero, out clientObj) != 0 ||
                    clientObj is not IAudioClient audioClient)
                {
                    return;
                }

                if (audioClient.GetMixFormat(out waveFormatPtr) != 0 || waveFormatPtr == IntPtr.Zero)
                {
                    return;
                }

                var wf = Marshal.PtrToStructure<WAVEFORMATEX>(waveFormatPtr);
                int channels = Math.Max(1, (int)wf.nChannels);
                int sampleRate = Math.Clamp((int)wf.nSamplesPerSec, 8000, 384000);
                int bytesPerSample = Math.Max(2, wf.wBitsPerSample / 8);
                bool isFloat = wf.wFormatTag == WaveFormatIeeeFloat;
                if (wf.wFormatTag == WaveFormatExtensible && wf.cbSize >= 22)
                {
                    Guid subFormat = Marshal.PtrToStructure<Guid>(waveFormatPtr + Marshal.SizeOf<WAVEFORMATEX>() + 6);
                    isFloat = subFormat == KsDataFormatSubtypeIeeeFloat;
                }
                bool isPcm16 = !isFloat && (wf.wFormatTag == WaveFormatPcm || wf.wBitsPerSample == 16);
                if (!isFloat && !isPcm16)
                {
                    return;
                }

                // 50 ms shared-mode loopback buffer (500,000 * 100-ns units)
                if (audioClient.Initialize(
                        AudclntSharemodeShared,
                        AudclntStreamflagsLoopback,
                        500_000,
                        0,
                        waveFormatPtr,
                        IntPtr.Zero) != 0)
                {
                    return;
                }

                Guid iidCap = IidIAudioCaptureClient;
                if (audioClient.GetService(ref iidCap, out captureObj) != 0 ||
                    captureObj is not IAudioCaptureClient captureClient)
                {
                    return;
                }

                if (audioClient.Start() != 0)
                {
                    return;
                }
                started = true;
                _active = true;

                // One-pole low-pass state @ 150 Hz (Bass) and @ 2200 Hz (Bass+Mid)
                double alphaBass = 1.0 - Math.Exp(-2.0 * Math.PI * 150.0 / sampleRate);
                double alphaMidTop = 1.0 - Math.Exp(-2.0 * Math.PI * 2200.0 / sampleRate);
                double lp150 = 0.0;
                double lp2200 = 0.0;
                double smoothBass = 0.0;
                double smoothMid = 0.0;
                double prevBass = 0.0;
                double smoothOnset = 0.0;

                while (!_cts.IsCancellationRequested)
                {
                    bool hadPackets = false;
                    while (!_cts.IsCancellationRequested &&
                           captureClient.GetNextPacketSize(out uint packetFrames) == 0 &&
                           packetFrames > 0)
                    {
                        hadPackets = true;
                        if (captureClient.GetBuffer(out IntPtr dataPtr, out uint numFrames, out uint flags, out _, out _) != 0)
                        {
                            break;
                        }

                        double sumBassSq = 0.0;
                        double sumMidSq = 0.0;
                        bool silentFlag = (flags & 0x2) != 0; // AUDCLNT_BUFFERFLAGS_SILENT

                        if (!silentFlag && dataPtr != IntPtr.Zero && numFrames > 0)
                        {
                            byte* raw = (byte*)dataPtr;
                            int frameStride = channels * bytesPerSample;
                            for (uint f = 0; f < numFrames; f++)
                            {
                                byte* framePtr = raw + (f * frameStride);
                                double mono;
                                if (isFloat)
                                {
                                    float* fp = (float*)framePtr;
                                    mono = channels >= 2 ? 0.5 * (fp[0] + fp[1]) : fp[0];
                                }
                                else
                                {
                                    short* sp = (short*)framePtr;
                                    mono = (channels >= 2 ? 0.5 * (sp[0] + sp[1]) : sp[0]) / 32768.0;
                                }

                                if (!double.IsFinite(mono))
                                {
                                    mono = 0.0;
                                }

                                lp150 += alphaBass * (mono - lp150);
                                lp2200 += alphaMidTop * (mono - lp2200);
                                double midBand = lp2200 - lp150;
                                sumBassSq += lp150 * lp150;
                                sumMidSq += midBand * midBand;
                            }
                        }

                        captureClient.ReleaseBuffer(numFrames);

                        if (numFrames > 0)
                        {
                            double rmsBass = Math.Sqrt(sumBassSq / numFrames);
                            double rmsMid = Math.Sqrt(sumMidSq / numFrames);

                            // Perceptual scaling to 0..1
                            double normBass = Math.Clamp(rmsBass * 5.2, 0.0, 1.0);
                            double normMid = Math.Clamp(rmsMid * 6.0, 0.0, 1.0);
                            double delta = Math.Max(0.0, normBass - prevBass);
                            prevBass = normBass;

                            smoothBass = normBass > smoothBass
                                ? smoothBass * 0.45 + normBass * 0.55
                                : smoothBass * 0.88 + normBass * 0.12;
                            smoothMid = normMid > smoothMid
                                ? smoothMid * 0.50 + normMid * 0.50
                                : smoothMid * 0.86 + normMid * 0.14;
                            smoothOnset = Math.Max(smoothOnset * 0.82, Math.Clamp(delta * 2.4, 0.0, 1.0));

                            Volatile.Write(ref _bass, smoothBass);
                            Volatile.Write(ref _mid, smoothMid);
                            Volatile.Write(ref _onset, smoothOnset);
                        }
                    }

                    if (!hadPackets)
                    {
                        smoothBass *= 0.90;
                        smoothMid *= 0.90;
                        smoothOnset *= 0.85;
                        Volatile.Write(ref _bass, smoothBass);
                        Volatile.Write(ref _mid, smoothMid);
                        Volatile.Write(ref _onset, smoothOnset);
                    }

                    _cts.Token.WaitHandle.WaitOne(28);
                }

                if (started && clientObj is IAudioClient acStop)
                {
                    try { acStop.Stop(); } catch { }
                }
            }
            catch
            {
                // Fail silently on audio endpoint unplug or headless virtualized audio devices
            }
            finally
            {
                _active = false;
                if (waveFormatPtr != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(waveFormatPtr);
                }
                ReleaseComBestEffort(captureObj);
                ReleaseComBestEffort(clientObj);
                ReleaseComBestEffort(device);
                ReleaseComBestEffort(enumerator);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }
            try { _cts.Cancel(); } catch { }
            try { _worker.Join(350); } catch { }
            _cts.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? ppEndpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? ppInterface);
    }

    [ComImport]
    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float pfPeak);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig] int GetStreamLatency(out long phnsLatency);
        [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        [PreserveSig] int ReleaseBuffer(uint numFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }
}
