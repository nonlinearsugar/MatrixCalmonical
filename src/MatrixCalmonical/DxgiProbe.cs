using System.Runtime.InteropServices;

namespace MatrixCalmonical;

public sealed record DxgiOutputInfo(
    IntPtr MonitorHandle,
    string DeviceName,
    uint BitsPerColor,
    int ColorSpace,
    float MinLuminance,
    float MaxLuminance,
    float MaxFullFrameLuminance);

internal static unsafe class DxgiProbe
{
    public const int DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 = 12;

#if WINDOWS
    private const int S_OK = 0;
    private const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);

    private static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IID_IDXGIOutput6 = new("068346e8-aaec-4b84-add7-137f513f77a1");

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_OUTPUT_DESC1
    {
        public fixed ushort DeviceName[32];
        public NativeWin32.RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
        public uint BitsPerColor;
        public int ColorSpace;
        public fixed float RedPrimary[2];
        public fixed float GreenPrimary[2];
        public fixed float BluePrimary[2];
        public fixed float WhitePoint[2];
        public float MinLuminance;
        public float MaxLuminance;
        public float MaxFullFrameLuminance;
    }

    public static IReadOnlyList<DxgiOutputInfo> ProbeAllOutputs()
    {
        var results = new List<DxgiOutputInfo>();
        IntPtr factory = IntPtr.Zero;

        try
        {
            Guid iidFactory = IID_IDXGIFactory1;
            int hr = CreateDXGIFactory1(ref iidFactory, out factory);
            if (hr != S_OK || factory == IntPtr.Zero)
            {
                return results;
            }

            // IDXGIFactory1::EnumAdapters1 is vtable slot 12
            IntPtr enumAdaptersSlot = GetVtableSlot(factory, 12);
            if (enumAdaptersSlot == IntPtr.Zero)
            {
                return results;
            }
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)enumAdaptersSlot;

            for (uint adapterIndex = 0; adapterIndex < 64; adapterIndex++)
            {
                hr = enumAdapters1(factory, adapterIndex, out IntPtr adapter);
                if (hr == DXGI_ERROR_NOT_FOUND || hr != S_OK || adapter == IntPtr.Zero)
                {
                    break;
                }

                try
                {
                    // IDXGIAdapter::EnumOutputs is vtable slot 7
                    IntPtr enumOutputsSlot = GetVtableSlot(adapter, 7);
                    if (enumOutputsSlot == IntPtr.Zero)
                    {
                        continue;
                    }
                    var enumOutputs = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)enumOutputsSlot;

                    for (uint outputIndex = 0; outputIndex < 64; outputIndex++)
                    {
                        hr = enumOutputs(adapter, outputIndex, out IntPtr output);
                        if (hr == DXGI_ERROR_NOT_FOUND || hr != S_OK || output == IntPtr.Zero)
                        {
                            break;
                        }

                        try
                        {
                            // IUnknown::QueryInterface is vtable slot 0
                            IntPtr qiSlot = GetVtableSlot(output, 0);
                            if (qiSlot == IntPtr.Zero)
                            {
                                continue;
                            }
                            var queryInterface = (delegate* unmanaged[Stdcall]<IntPtr, ref Guid, out IntPtr, int>)qiSlot;
                            Guid iidOutput6 = IID_IDXGIOutput6;
                            hr = queryInterface(output, ref iidOutput6, out IntPtr output6);
                            if (hr == S_OK && output6 != IntPtr.Zero)
                            {
                                try
                                {
                                    // IDXGIOutput6::GetDesc1 is vtable slot 27
                                    IntPtr getDesc1Slot = GetVtableSlot(output6, 27);
                                    if (getDesc1Slot == IntPtr.Zero)
                                    {
                                        continue;
                                    }
                                    var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, DXGI_OUTPUT_DESC1*, int>)getDesc1Slot;
                                    DXGI_OUTPUT_DESC1 desc = default;
                                    hr = getDesc1(output6, &desc);
                                    if (hr == S_OK && desc.AttachedToDesktop != 0)
                                    {
                                        string devName = NativeWin32.ReadFixedUshortString(desc.DeviceName, 32);
                                        results.Add(SanitizeOutput(new DxgiOutputInfo(
                                            desc.Monitor,
                                            devName,
                                            desc.BitsPerColor,
                                            desc.ColorSpace,
                                            desc.MinLuminance,
                                            desc.MaxLuminance,
                                            desc.MaxFullFrameLuminance)));
                                    }
                                }
                                finally
                                {
                                    ReleaseCom(output6);
                                }
                            }
                        }
                        catch
                        {
                            // Continue enumerating remaining outputs if one driver output fails
                        }
                        finally
                        {
                            ReleaseCom(output);
                        }
                    }
                }
                catch
                {
                    // Continue enumerating remaining adapters if one adapter driver fails
                }
                finally
                {
                    ReleaseCom(adapter);
                }
            }
        }
        catch
        {
            // Gracefully return partial or empty DXGI telemetry if unavailable
        }
        finally
        {
            if (factory != IntPtr.Zero)
            {
                ReleaseCom(factory);
            }
        }

        return NormalizeOutputs(results);
    }
#else
    public static IReadOnlyList<DxgiOutputInfo> ProbeAllOutputs() => [];
#endif

    internal static DxgiOutputInfo SanitizeOutput(DxgiOutputInfo info)
    {
        uint bpc = info.BitsPerColor is >= 6 and <= 16 ? info.BitsPerColor : 8u;
        float maxLum = SanitizeLuminance(info.MaxLuminance);
        float maxFfLum = SanitizeLuminance(info.MaxFullFrameLuminance);
        float minLum = SanitizeLuminance(info.MinLuminance);

        if (maxLum > 0f)
        {
            if (maxFfLum > maxLum)
            {
                maxFfLum = maxLum;
            }
            if (minLum > maxLum)
            {
                minLum = maxLum;
            }
        }

        return info with
        {
            DeviceName = info.DeviceName ?? string.Empty,
            BitsPerColor = bpc,
            MinLuminance = minLum,
            MaxLuminance = maxLum,
            MaxFullFrameLuminance = maxFfLum
        };
    }

    internal static IReadOnlyList<DxgiOutputInfo> NormalizeOutputs(IEnumerable<DxgiOutputInfo>? outputs)
    {
        if (outputs is null)
        {
            return [];
        }

        var byHandle = new Dictionary<IntPtr, int>();
        var byDeviceName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var deduped = new List<DxgiOutputInfo>();

        foreach (var raw in outputs)
        {
            if (raw is null)
            {
                continue;
            }

            var sanitized = SanitizeOutput(raw);
            if (sanitized.MonitorHandle != IntPtr.Zero)
            {
                if (byHandle.TryGetValue(sanitized.MonitorHandle, out int existingIdx))
                {
                    if (ScoreOutput(sanitized) > ScoreOutput(deduped[existingIdx]))
                    {
                        deduped[existingIdx] = sanitized;
                    }
                }
                else
                {
                    byHandle[sanitized.MonitorHandle] = deduped.Count;
                    deduped.Add(sanitized);
                }
            }
            else if (!string.IsNullOrWhiteSpace(sanitized.DeviceName))
            {
                if (byDeviceName.TryGetValue(sanitized.DeviceName, out int existingIdx))
                {
                    if (ScoreOutput(sanitized) > ScoreOutput(deduped[existingIdx]))
                    {
                        deduped[existingIdx] = sanitized;
                    }
                }
                else
                {
                    byDeviceName[sanitized.DeviceName] = deduped.Count;
                    deduped.Add(sanitized);
                }
            }
            else
            {
                deduped.Add(sanitized);
            }
        }

        return deduped;
    }

    private static float SanitizeLuminance(float value)
    {
        const float maxReasonableNits = 10_000f;
        if (!float.IsFinite(value) || value < 0f || value > maxReasonableNits)
        {
            return 0f;
        }
        return value;
    }

    private static double ScoreOutput(DxgiOutputInfo info)
    {
        double score = 0.0;
        if (info.ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020)
        {
            score += 100_000.0;
        }
        if (info.MaxLuminance > 0f && info.MaxFullFrameLuminance > 0f)
        {
            score += 10_000.0;
        }
        else if (info.MaxLuminance > 0f)
        {
            score += 5_000.0;
        }
        if (!string.IsNullOrWhiteSpace(info.DeviceName))
        {
            score += 100.0;
        }
        score += info.BitsPerColor;
        score += Math.Min(info.MaxLuminance, 10_000f) * 0.001;
        return score;
    }

#if WINDOWS
    private static IntPtr GetVtableSlot(IntPtr comObject, int slotIndex)
    {
        if (comObject == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }
        IntPtr vtable = *(IntPtr*)comObject;
        if (vtable == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }
        return *((IntPtr*)vtable + slotIndex);
    }

    private static void ReleaseCom(IntPtr comObject)
    {
        if (comObject == IntPtr.Zero)
        {
            return;
        }
        try
        {
            // IUnknown::Release is vtable slot 2
            IntPtr releaseSlot = GetVtableSlot(comObject, 2);
            if (releaseSlot != IntPtr.Zero)
            {
                var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)releaseSlot;
                release(comObject);
            }
        }
        catch
        {
            // Ignore driver COM Release faults during cleanup
        }
    }
#endif
}
