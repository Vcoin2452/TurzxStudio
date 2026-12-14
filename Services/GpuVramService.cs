using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TurzxStudio.Services;

/// <summary>
/// Reads exact dedicated GPU VRAM capacity (via native Windows DXGI) and live system-wide VRAM usage
/// (via Windows GPU Adapter Memory performance counters). Works on AMD/NVIDIA/Intel with zero admin rights.
/// </summary>
public sealed class GpuVramService : IDisposable
{
    private readonly List<PerformanceCounter> _vramCounters = [];
    private float? _totalVramGb;
    private string _primaryAdapterName = string.Empty;
    private bool _countersInitialized;

    public float? TotalVramGb => _totalVramGb;
    public string PrimaryAdapterName => _primaryAdapterName;

    public GpuVramService()
    {
        DetectAdapterViaDxgi();
    }

    public (float? UsedGb, float? TotalGb) Poll()
    {
        if (!_countersInitialized)
        {
            _countersInitialized = true;
            InitPerfCounters();
        }

        float maxUsedBytes = 0f;
        foreach (var counter in _vramCounters)
        {
            try
            {
                float v = counter.NextValue();
                if (v > maxUsedBytes) maxUsedBytes = v;
            }
            catch { }
        }

        float? usedGb = maxUsedBytes > 1024 * 1024 ? maxUsedBytes / (1024f * 1024f * 1024f) : null;
        return (usedGb, _totalVramGb);
    }

    private void InitPerfCounters()
    {
        try
        {
            var cat = new PerformanceCounterCategory("GPU Adapter Memory");
            foreach (var inst in cat.GetInstanceNames())
            {
                try
                {
                    var c = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", inst, readOnly: true);
                    _ = c.NextValue();
                    _vramCounters.Add(c);
                }
                catch { }
            }
        }
        catch { }
    }

    private void DetectAdapterViaDxgi()
    {
        try
        {
            Guid iidFactory = new("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            int hr = CreateDXGIFactory1(ref iidFactory, out IntPtr factoryPtr);
            if (hr != 0 || factoryPtr == IntPtr.Zero) return;

            try
            {
                // IDXGIFactory1::EnumAdapters1 is vtable slot 12 (IUnknown 3 + IDXGIObject 4 + IDXGIFactory 5 = 12)
                var vtable = Marshal.ReadIntPtr(factoryPtr);
                var enumAdaptersPtr = Marshal.ReadIntPtr(vtable, 12 * IntPtr.Size);
                var enumAdapters = Marshal.GetDelegateForFunctionPointer<EnumAdapters1Delegate>(enumAdaptersPtr);

                ulong bestMem = 0;
                string bestName = string.Empty;

                for (uint idx = 0; idx < 16; idx++)
                {
                    int hrEnum = enumAdapters(factoryPtr, idx, out IntPtr adapterPtr);
                    if (hrEnum != 0 || adapterPtr == IntPtr.Zero) break;

                    try
                    {
                        // IDXGIAdapter1::GetDesc1 is vtable slot 10 (IUnknown 3 + IDXGIObject 4 + IDXGIAdapter 3 = 10)
                        var aVtable = Marshal.ReadIntPtr(adapterPtr);
                        var getDescPtr = Marshal.ReadIntPtr(aVtable, 10 * IntPtr.Size);
                        var getDesc = Marshal.GetDelegateForFunctionPointer<GetDesc1Delegate>(getDescPtr);

                        if (getDesc(adapterPtr, out DXGI_ADAPTER_DESC1 desc) == 0)
                        {
                            // Skip Microsoft Basic Render Driver (software flag = 2)
                            if ((desc.Flags & 2) != 0) continue;

                            ulong dedBytes = (ulong)desc.DedicatedVideoMemory.ToInt64();
                            if (dedBytes > bestMem)
                            {
                                bestMem = dedBytes;
                                bestName = desc.Description?.Trim() ?? string.Empty;
                            }
                        }
                    }
                    finally
                    {
                        Marshal.Release(adapterPtr);
                    }
                }

                if (bestMem >= 512UL * 1024 * 1024)
                {
                    // Round cleanly to nearest 0.5 GB (e.g. 7.98 GB -> 8.0 GB)
                    double rawGb = bestMem / (1024.0 * 1024.0 * 1024.0);
                    _totalVramGb = (float)(Math.Round(rawGb * 2.0) / 2.0);
                    _primaryAdapterName = bestName;
                }
            }
            finally
            {
                Marshal.Release(factoryPtr);
            }
        }
        catch { }
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr factory, uint adapter, out IntPtr ppAdapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Delegate(IntPtr adapter, out DXGI_ADAPTER_DESC1 pDesc);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public IntPtr DedicatedVideoMemory;
        public IntPtr DedicatedSystemMemory;
        public IntPtr SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    public void Dispose()
    {
        foreach (var c in _vramCounters)
        {
            try { c.Dispose(); } catch { }
        }
        _vramCounters.Clear();
    }
}
