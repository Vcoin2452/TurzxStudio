using System.IO.MemoryMappedFiles;
using System.Text;

namespace TurzxStudio.Services;

public sealed class HwInfoSnapshot
{
    public bool IsConnected { get; set; }
    public float? CpuTemp { get; set; }
    public float? CpuLoad { get; set; }
    public float? CpuClockMhz { get; set; }
    public float? CpuPowerW { get; set; }

    public float? GpuTemp { get; set; }
    public float? GpuHotspotTemp { get; set; }
    public float? GpuLoad { get; set; }
    public float? GpuVramUsedGb { get; set; }
    public float? GpuVramTotalGb { get; set; }
    public float? GpuFanRpm { get; set; }
    public float? GpuFanPercent { get; set; }
    public float? GpuPowerW { get; set; }
}

/// <summary>
/// Safe zero-driver reader for HWiNFO64 Shared Memory v2 (Global\HWiNFO_SENS_SM2).
/// Works with zero Avast / Defender warnings whenever HWiNFO64 is running with Shared Memory enabled.
/// </summary>
public sealed class HwInfoReader
{
    private const string SharedMemoryName = @"Global\HWiNFO_SENS_SM2";
    private const string MutexName = @"Global\HWiNFO_SM2_MUTEX";
    private const uint ExpectedSignature = 0x53695748; // "HWiS"

    public HwInfoSnapshot TryRead()
    {
        var result = new HwInfoSnapshot();
        Mutex? mutex = null;
        bool acquired = false;

        try
        {
            if (Mutex.TryOpenExisting(MutexName, out mutex))
            {
                try { acquired = mutex.WaitOne(150); }
                catch (AbandonedMutexException) { acquired = true; }
            }

            using var mmf = MemoryMappedFile.OpenExisting(SharedMemoryName, MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            // Header layout (44 bytes):
            // 0: uint dwSignature
            // 4: uint dwVersion
            // 8: uint dwRevision
            // 12: long poll_time
            // 20: uint dwOffsetOfSensorSection
            // 24: uint dwSizeOfSensorElement
            // 28: uint dwNumSensorElements
            // 32: uint dwOffsetOfReadingSection
            // 36: uint dwSizeOfReadingElement
            // 40: uint dwNumReadingElements
            byte[] hdr = new byte[44];
            accessor.ReadArray(0, hdr, 0, hdr.Length);

            uint sig = BitConverter.ToUInt32(hdr, 0);
            if (sig != ExpectedSignature) return result;

            uint sensorOff = BitConverter.ToUInt32(hdr, 20);
            uint sensorSize = BitConverter.ToUInt32(hdr, 24);
            uint sensorCount = BitConverter.ToUInt32(hdr, 28);
            uint readingOff = BitConverter.ToUInt32(hdr, 32);
            uint readingSize = BitConverter.ToUInt32(hdr, 36);
            uint readingCount = BitConverter.ToUInt32(hdr, 40);

            if (sensorSize < 264 || readingSize < 316 || sensorCount > 512 || readingCount > 8192)
                return result;

            // Read sensor names
            string[] sensorNames = new string[sensorCount];
            byte[] sBuf = new byte[sensorSize];
            for (int i = 0; i < sensorCount; i++)
            {
                accessor.ReadArray(sensorOff + (long)i * sensorSize, sBuf, 0, (int)sensorSize);
                sensorNames[i] = ReadAnsiZ(sBuf, 8, 128);
            }

            result.IsConnected = true;

            float? cpuTctl = null;
            float? cpuAnyTemp = null;
            float? gpuEdge = null;
            float? gpuAnyTemp = null;

            byte[] rBuf = new byte[readingSize];
            for (int i = 0; i < readingCount; i++)
            {
                accessor.ReadArray(readingOff + (long)i * readingSize, rBuf, 0, (int)readingSize);

                int readingType = BitConverter.ToInt32(rBuf, 0);
                uint sensorIdx = BitConverter.ToUInt32(rBuf, 4);
                string label = ReadAnsiZ(rBuf, 12, 128);
                string unit = ReadAnsiZ(rBuf, 268, 16);
                double valDouble = BitConverter.ToDouble(rBuf, 284);
                if (double.IsNaN(valDouble) || double.IsInfinity(valDouble)) continue;

                float val = (float)valDouble;
                string sensorName = sensorIdx < sensorNames.Length ? sensorNames[sensorIdx] : string.Empty;

                bool isCpuSensor = sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                                   || sensorName.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)
                                   || sensorName.Contains("Intel", StringComparison.OrdinalIgnoreCase);

                bool isDiscreteGpu = sensorName.Contains("RX ", StringComparison.OrdinalIgnoreCase)
                                     || sensorName.Contains("RTX", StringComparison.OrdinalIgnoreCase)
                                     || sensorName.Contains("GTX", StringComparison.OrdinalIgnoreCase)
                                     || (sensorName.Contains("GPU", StringComparison.OrdinalIgnoreCase)
                                         && !sensorName.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase));

                // SENSOR_READING_TYPE: 1=Temp, 2=Volt, 3=Fan, 4=Current, 5=Power, 6=Clock, 7=Usage, 8=Other
                if (isCpuSensor)
                {
                    if (readingType == 1 && val > 5f && val < 125f)
                    {
                        if (label.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase)
                            || label.Contains("CPU Package", StringComparison.OrdinalIgnoreCase)
                            || label.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                        {
                            cpuTctl ??= val;
                        }
                        else if (label.Contains("Core", StringComparison.OrdinalIgnoreCase)
                                 || label.Contains("CPU", StringComparison.OrdinalIgnoreCase))
                        {
                            cpuAnyTemp ??= val;
                        }
                    }
                    else if (readingType == 7 && label.Contains("Total CPU Usage", StringComparison.OrdinalIgnoreCase))
                    {
                        result.CpuLoad = Math.Clamp(val, 0f, 100f);
                    }
                    else if (readingType == 5 && label.Contains("CPU Package Power", StringComparison.OrdinalIgnoreCase))
                    {
                        result.CpuPowerW = val;
                    }
                    else if (readingType == 6 && label.Contains("Core", StringComparison.OrdinalIgnoreCase) && val > 500f)
                    {
                        if (result.CpuClockMhz == null || val > result.CpuClockMhz.Value)
                            result.CpuClockMhz = val;
                    }
                }
                else if (isDiscreteGpu)
                {
                    if (readingType == 1 && val > 5f && val < 125f)
                    {
                        if (label.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
                            result.GpuHotspotTemp = val;
                        else if (label.Contains("GPU Temperature", StringComparison.OrdinalIgnoreCase)
                                 || label.Contains("Edge", StringComparison.OrdinalIgnoreCase))
                            gpuEdge ??= val;
                        else
                            gpuAnyTemp ??= val;
                    }
                    else if (readingType == 7 && label.Contains("GPU Core Load", StringComparison.OrdinalIgnoreCase))
                    {
                        result.GpuLoad = Math.Clamp(val, 0f, 100f);
                    }
                    else if (readingType == 3 && val >= 0f)
                    {
                        result.GpuFanRpm ??= val;
                    }
                    else if (readingType == 5 && label.Contains("GPU", StringComparison.OrdinalIgnoreCase) && val > 0f)
                    {
                        result.GpuPowerW ??= val;
                    }
                    else if (readingType == 8 && label.Contains("GPU Memory Allocated", StringComparison.OrdinalIgnoreCase))
                    {
                        result.GpuVramUsedGb = unit.Contains("GB", StringComparison.OrdinalIgnoreCase) ? val : val / 1024f;
                    }
                }
            }

            result.CpuTemp = cpuTctl ?? cpuAnyTemp;
            result.GpuTemp = gpuEdge ?? gpuAnyTemp ?? result.GpuHotspotTemp;
        }
        catch
        {
            // HWiNFO64 not running or Shared Memory disabled — silently ignore
        }
        finally
        {
            if (acquired && mutex != null)
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
            mutex?.Dispose();
        }

        return result;
    }

    private static string ReadAnsiZ(byte[] buf, int offset, int maxLen)
    {
        int len = 0;
        int limit = Math.Min(maxLen, buf.Length - offset);
        while (len < limit && buf[offset + len] != 0) len++;
        return len == 0 ? string.Empty : Encoding.Latin1.GetString(buf, offset, len).Trim();
    }
}
