using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using TurzxStudio.Models;

namespace TurzxStudio.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private const int HistoryLength = 48;

    private readonly Computer _computer;
    private readonly HwInfoReader _hwInfo = new();
    private readonly GpuVramService _vramService = new();
    private readonly PerformanceCounter? _cpuFallbackCounter;
    private readonly Queue<float> _cpuHistory = new(HistoryLength + 1);
    private readonly Queue<float> _gpuHistory = new(HistoryLength + 1);
    private readonly Queue<float> _cpuTempHistory = new(HistoryLength + 1);
    private readonly Queue<float> _gpuTempHistory = new(HistoryLength + 1);
    private readonly bool _isAdmin;
    private volatile bool _isOpened;

    public bool IsRunningAsAdmin => _isAdmin;

    public HardwareMonitorService()
    {
        _isAdmin = CheckIsAdmin();

        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsNetworkEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = false,
            IsControllerEnabled = false
        };

        try
        {
            _cpuFallbackCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
            _ = _cpuFallbackCounter.NextValue();
        }
        catch { }
    }

    public void EnsureOpened()
    {
        if (_isOpened) return;
        try
        {
            _computer.Open();
            _isOpened = true;
        }
        catch { }
    }

    public static bool CheckIsAdmin()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public HardwareSnapshot Poll()
    {
        var snap = new HardwareSnapshot
        {
            HasAdminSensors = _isAdmin
        };

        IHardware? selectedGpu = null;
        int bestGpuScore = -1;

        try
        {
            foreach (var hw in _computer.Hardware)
            {
                if (hw.HardwareType is HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel)
                {
                    int score = ScoreGpu(hw);
                    if (score > bestGpuScore)
                    {
                        bestGpuScore = score;
                        selectedGpu = hw;
                    }
                }
            }

            foreach (var hw in _computer.Hardware)
            {
                try
                {
                    hw.Update();
                }
                catch { continue; }

                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu:
                        ReadCpu(hw, snap);
                        break;

                    case HardwareType.GpuAmd:
                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuIntel:
                        if (hw == selectedGpu)
                            ReadGpu(hw, snap);
                        break;

                    case HardwareType.Memory:
                        ReadMemory(hw, snap);
                        break;

                    case HardwareType.Network:
                        ReadNetwork(hw, snap);
                        break;

                    case HardwareType.Storage:
                        ReadStorage(hw, snap);
                        break;
                }
            }
        }
        catch { }

        // Fallbacks when running without elevation or if a sensor isn't populated
        if (snap.CpuLoad <= 0.01f && _cpuFallbackCounter != null)
        {
            try
            {
                snap.CpuLoad = Math.Clamp(_cpuFallbackCounter.NextValue(), 0f, 100f);
            }
            catch { }
        }

        if (snap.RamTotalGb <= 0.1f)
        {
            ReadMemoryFallback(snap);
        }

        // Merge HWiNFO64 Shared Memory (clean signed driver source for Ryzen CPU Tctl/Tdie temp & sensors)
        var hwInfo = _hwInfo.TryRead();
        if (hwInfo.IsConnected)
        {
            if (!snap.CpuTemp.HasValue && hwInfo.CpuTemp.HasValue) snap.CpuTemp = hwInfo.CpuTemp;
            if (snap.CpuLoad <= 0.1f && hwInfo.CpuLoad.HasValue) snap.CpuLoad = hwInfo.CpuLoad.Value;
            if (!snap.CpuClockMhz.HasValue && hwInfo.CpuClockMhz.HasValue) snap.CpuClockMhz = hwInfo.CpuClockMhz;
            if (!snap.CpuPowerW.HasValue && hwInfo.CpuPowerW.HasValue) snap.CpuPowerW = hwInfo.CpuPowerW;

            if (!snap.GpuTemp.HasValue && hwInfo.GpuTemp.HasValue) snap.GpuTemp = hwInfo.GpuTemp;
            if (!snap.GpuHotspotTemp.HasValue && hwInfo.GpuHotspotTemp.HasValue) snap.GpuHotspotTemp = hwInfo.GpuHotspotTemp;
            if (snap.GpuLoad <= 0.1f && hwInfo.GpuLoad.HasValue) snap.GpuLoad = hwInfo.GpuLoad.Value;
            if (!snap.GpuVramUsedGb.HasValue && hwInfo.GpuVramUsedGb.HasValue) snap.GpuVramUsedGb = hwInfo.GpuVramUsedGb;
            if (!snap.GpuFanRpm.HasValue && hwInfo.GpuFanRpm.HasValue) snap.GpuFanRpm = hwInfo.GpuFanRpm;
            if (!snap.GpuPowerW.HasValue && hwInfo.GpuPowerW.HasValue) snap.GpuPowerW = hwInfo.GpuPowerW;
        }

        // Merge exact DXGI dedicated GPU VRAM capacity & system-wide GPU Adapter Memory counter
        var (dxUsed, dxTotal) = _vramService.Poll();
        if (dxTotal.HasValue)
            snap.GpuVramTotalGb = dxTotal.Value;
        if (dxUsed.HasValue && (!snap.GpuVramUsedGb.HasValue || snap.GpuVramUsedGb.Value < 0.05f))
            snap.GpuVramUsedGb = dxUsed.Value;

        if (snap.GpuVramUsedGb.HasValue && snap.GpuVramTotalGb.HasValue && snap.GpuVramUsedGb.Value > snap.GpuVramTotalGb.Value)
            snap.GpuVramUsedGb = snap.GpuVramTotalGb.Value;

        // Describe active CPU temperature source for UI diagnostics
        if (hwInfo.IsConnected && hwInfo.CpuTemp.HasValue)
            snap.TempSourceLabel = "HWiNFO64 (Aktivní ✓)";
        else if (snap.CpuTemp.HasValue)
            snap.TempSourceLabel = "PawnIO / LHM (Aktivní ✓)";
        else
            snap.TempSourceLabel = "CPU °C vyžaduje PawnIO nebo HWiNFO64";

        EnqueueBounded(_cpuHistory, snap.CpuLoad);
        EnqueueBounded(_gpuHistory, snap.GpuLoad);
        EnqueueBounded(_cpuTempHistory, snap.CpuTemp ?? 0f);
        EnqueueBounded(_gpuTempHistory, snap.GpuTemp ?? 0f);

        snap.CpuHistory = _cpuHistory.ToArray();
        snap.GpuHistory = _gpuHistory.ToArray();
        snap.CpuTempHistory = _cpuTempHistory.ToArray();
        snap.GpuTempHistory = _gpuTempHistory.ToArray();

        return snap;
    }

    private static int ScoreGpu(IHardware gpu)
    {
        string name = gpu.Name ?? string.Empty;
        // Prefer dedicated GPU (e.g. Radeon RX, RTX, GTX, Arc) over integrated Radeon(TM) Graphics / Intel UHD
        if (name.Contains("RX ", StringComparison.OrdinalIgnoreCase)
            || name.Contains("RTX", StringComparison.OrdinalIgnoreCase)
            || name.Contains("GTX", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Arc ", StringComparison.OrdinalIgnoreCase)
            || name.Contains("XT", StringComparison.OrdinalIgnoreCase))
        {
            return 100;
        }

        if (name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase)
            || name.Contains("UHD", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Iris", StringComparison.OrdinalIgnoreCase))
        {
            return 10;
        }

        return 50;
    }

    private static void ReadCpu(IHardware cpu, HardwareSnapshot snap)
    {
        snap.CpuName = ShortenCpuName(cpu.Name);

        float? pkgTemp = null;
        float? anyTemp = null;
        float? maxClock = null;

        foreach (var s in cpu.Sensors)
        {
            if (s.Value is not float val || float.IsNaN(val)) continue;

            switch (s.SensorType)
            {
                case SensorType.Load when s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase):
                    snap.CpuLoad = Math.Clamp(val, 0f, 100f);
                    break;

                case SensorType.Temperature when val > 5f && val < 125f:
                    if (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase)
                        || s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                        || s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                    {
                        pkgTemp = val;
                    }
                    else
                    {
                        anyTemp ??= val;
                    }
                    break;

                case SensorType.Clock when !s.Name.Contains("Bus", StringComparison.OrdinalIgnoreCase):
                    if (maxClock == null || val > maxClock.Value)
                        maxClock = val;
                    break;

                case SensorType.Power when s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase):
                    snap.CpuPowerW = val;
                    break;
            }
        }

        snap.CpuTemp = pkgTemp ?? anyTemp;
        snap.CpuClockMhz = maxClock;
    }

    private static void ReadGpu(IHardware gpu, HardwareSnapshot snap)
    {
        snap.GpuName = ShortenGpuName(gpu.Name);

        float? coreTemp = null;
        float? hotSpot = null;
        float? anyTemp = null;

        foreach (var s in gpu.Sensors)
        {
            if (s.Value is not float val || float.IsNaN(val)) continue;

            switch (s.SensorType)
            {
                case SensorType.Load when s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase)
                                       || s.Name.Equals("D3D 3D", StringComparison.OrdinalIgnoreCase):
                    if (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) || snap.GpuLoad <= 0.1f)
                        snap.GpuLoad = Math.Clamp(val, 0f, 100f);
                    break;

                case SensorType.Temperature when val > 5f && val < 125f:
                    if (s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
                        hotSpot = val;
                    else if (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase)
                             || s.Name.Contains("Edge", StringComparison.OrdinalIgnoreCase))
                        coreTemp = val;
                    else
                        anyTemp ??= val;
                    break;

                case SensorType.SmallData when !s.Name.Contains("Shared", StringComparison.OrdinalIgnoreCase):
                    if (s.Name.Contains("Memory Used", StringComparison.OrdinalIgnoreCase)
                        || s.Name.Contains("Dedicated Memory Used", StringComparison.OrdinalIgnoreCase))
                        snap.GpuVramUsedGb = val / 1024f;
                    else if (s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase)
                             || s.Name.Contains("Dedicated Memory Total", StringComparison.OrdinalIgnoreCase))
                        snap.GpuVramTotalGb = val / 1024f;
                    break;

                case SensorType.Fan:
                    snap.GpuFanRpm ??= val;
                    break;

                case SensorType.Control when s.Name.Contains("Fan", StringComparison.OrdinalIgnoreCase):
                    snap.GpuFanPercent ??= val;
                    break;

                case SensorType.Power when s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase)
                                        || s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase)
                                        || s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase):
                    snap.GpuPowerW ??= val;
                    break;

                case SensorType.Clock when s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase):
                    snap.GpuClockMhz = val;
                    break;
            }
        }

        snap.GpuTemp = coreTemp ?? anyTemp ?? hotSpot;
        snap.GpuHotspotTemp = hotSpot;
    }

    private static void ReadMemory(IHardware mem, HardwareSnapshot snap)
    {
        // Prefer Physical Memory (not Virtual Memory)
        if (mem.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
            return;

        float used = 0, avail = 0;
        foreach (var s in mem.Sensors)
        {
            if (s.Value is not float val || float.IsNaN(val)) continue;
            if (s.SensorType == SensorType.Load && s.Name.Equals("Memory", StringComparison.OrdinalIgnoreCase))
                snap.RamLoad = Math.Clamp(val, 0f, 100f);
            else if (s.SensorType == SensorType.Data && s.Name.Equals("Memory Used", StringComparison.OrdinalIgnoreCase))
                used = val;
            else if (s.SensorType == SensorType.Data && s.Name.Equals("Memory Available", StringComparison.OrdinalIgnoreCase))
                avail = val;
        }

        if (used + avail > 0.1f)
        {
            snap.RamUsedGb = used;
            snap.RamTotalGb = used + avail;
            if (snap.RamLoad <= 0.1f)
                snap.RamLoad = (used / snap.RamTotalGb) * 100f;
        }
    }

    private static void ReadNetwork(IHardware net, HardwareSnapshot snap)
    {
        foreach (var s in net.Sensors)
        {
            if (s.SensorType != SensorType.Throughput || s.Value is not float val || float.IsNaN(val))
                continue;

            float kbps = val / 1024f;
            if (s.Name.Contains("Download", StringComparison.OrdinalIgnoreCase))
                snap.NetDownKbps += kbps;
            else if (s.Name.Contains("Upload", StringComparison.OrdinalIgnoreCase))
                snap.NetUpKbps += kbps;
        }
    }

    private static void ReadStorage(IHardware storage, HardwareSnapshot snap)
    {
        foreach (var s in storage.Sensors)
        {
            if (s.Value is not float val || float.IsNaN(val)) continue;
            if (s.SensorType == SensorType.Load && s.Name.Contains("Total Activity", StringComparison.OrdinalIgnoreCase))
            {
                if (val > snap.DiskLoad) snap.DiskLoad = Math.Clamp(val, 0f, 100f);
            }
            else if (s.SensorType == SensorType.Temperature && val > 5f && val < 100f)
            {
                if (snap.DiskTemp == null || val > snap.DiskTemp.Value)
                    snap.DiskTemp = val;
            }
        }
    }

    private static void EnqueueBounded(Queue<float> queue, float value)
    {
        if (queue.Count >= HistoryLength)
            queue.Dequeue();
        queue.Enqueue(value);
    }

    private static string ShortenCpuName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "CPU";
        string cleaned = raw
            .Replace("AMD ", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Intel(R) Core(TM) ", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Processor", "", StringComparison.OrdinalIgnoreCase)
            .Replace("with Radeon Graphics", "", StringComparison.OrdinalIgnoreCase)
            .Replace("6-Core", "", StringComparison.OrdinalIgnoreCase)
            .Replace("8-Core", "", StringComparison.OrdinalIgnoreCase)
            .Replace("12-Core", "", StringComparison.OrdinalIgnoreCase)
            .Replace("16-Core", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
        while (cleaned.Contains("  ")) cleaned = cleaned.Replace("  ", " ");
        return cleaned.Length > 20 ? cleaned[..20].Trim() : cleaned;
    }

    private static string ShortenGpuName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "GPU";
        string cleaned = raw
            .Replace("AMD ", "", StringComparison.OrdinalIgnoreCase)
            .Replace("NVIDIA ", "", StringComparison.OrdinalIgnoreCase)
            .Replace("GeForce ", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Radeon ", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
        return cleaned.Length > 20 ? cleaned[..20].Trim() : cleaned;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private static void ReadMemoryFallback(HardwareSnapshot snap)
    {
        try
        {
            var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref status))
            {
                double totalGb = status.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                double availGb = status.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                snap.RamTotalGb = (float)totalGb;
                snap.RamUsedGb = (float)(totalGb - availGb);
                snap.RamLoad = status.dwMemoryLoad;
            }
        }
        catch { }
    }

    public void Dispose()
    {
        try { _cpuFallbackCounter?.Dispose(); } catch { }
        try { _vramService.Dispose(); } catch { }
        try { _computer.Close(); } catch { }
    }
}
