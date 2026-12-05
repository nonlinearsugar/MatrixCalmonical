using System.Runtime.InteropServices;

namespace MatrixCanonical;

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
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)GetVtableSlot(factory, 12);

            for (uint adapterIndex = 0; ; adapterIndex++)
            {
                hr = enumAdapters1(factory, adapterIndex, out IntPtr adapter);
                if (hr == DXGI_ERROR_NOT_FOUND || hr < 0 || adapter == IntPtr.Zero)
                {
                    break;
                }

                try
                {
                    // IDXGIAdapter::EnumOutputs is vtable slot 7
                    var enumOutputs = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)GetVtableSlot(adapter, 7);

                    for (uint outputIndex = 0; ; outputIndex++)
                    {
                        hr = enumOutputs(adapter, outputIndex, out IntPtr output);
                        if (hr == DXGI_ERROR_NOT_FOUND || hr < 0 || output == IntPtr.Zero)
                        {
                            break;
                        }

                        try
                        {
                            // IUnknown::QueryInterface is vtable slot 0
                            var queryInterface = (delegate* unmanaged[Stdcall]<IntPtr, ref Guid, out IntPtr, int>)GetVtableSlot(output, 0);
                            Guid iidOutput6 = IID_IDXGIOutput6;
                            hr = queryInterface(output, ref iidOutput6, out IntPtr output6);
                            if (hr == S_OK && output6 != IntPtr.Zero)
                            {
                                try
                                {
                                    // IDXGIOutput6::GetDesc1 is vtable slot 27
                                    var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, DXGI_OUTPUT_DESC1*, int>)GetVtableSlot(output6, 27);
                                    DXGI_OUTPUT_DESC1 desc = default;
                                    hr = getDesc1(output6, &desc);
                                    if (hr == S_OK && desc.AttachedToDesktop != 0)
                                    {
                                        string devName = NativeWin32.ReadFixedUshortString(desc.DeviceName, 32);
                                        results.Add(new DxgiOutputInfo(
                                            desc.Monitor,
                                            devName,
                                            desc.BitsPerColor,
                                            desc.ColorSpace,
                                            desc.MinLuminance,
                                            desc.MaxLuminance,
                                            desc.MaxFullFrameLuminance));
                                    }
                                }
                                finally
                                {
                                    ReleaseCom(output6);
                                }
                            }
                        }
                        finally
                        {
                            ReleaseCom(output);
                        }
                    }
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

        return results;
    }

    private static IntPtr GetVtableSlot(IntPtr comObject, int slotIndex)
    {
        IntPtr vtable = *(IntPtr*)comObject;
        return *((IntPtr*)vtable + slotIndex);
    }

    private static void ReleaseCom(IntPtr comObject)
    {
        if (comObject == IntPtr.Zero)
        {
            return;
        }
        // IUnknown::Release is vtable slot 2
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)GetVtableSlot(comObject, 2);
        release(comObject);
    }
}
