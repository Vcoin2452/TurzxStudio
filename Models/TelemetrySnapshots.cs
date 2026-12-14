namespace TurzxStudio.Models;

public sealed class HardwareSnapshot
{
    public string CpuName { get; set; } = "CPU";
    public float CpuLoad { get; set; }
    public float? CpuTemp { get; set; }
    public float? CpuClockMhz { get; set; }
    public float? CpuPowerW { get; set; }

    public string GpuName { get; set; } = "GPU";
    public float GpuLoad { get; set; }
    public float? GpuTemp { get; set; }
    public float? GpuHotspotTemp { get; set; }
    public float? GpuVramUsedGb { get; set; }
    public float? GpuVramTotalGb { get; set; }
    public float? GpuFanRpm { get; set; }
    public float? GpuFanPercent { get; set; }
    public float? GpuPowerW { get; set; }
    public float? GpuClockMhz { get; set; }

    public float RamLoad { get; set; }
    public float RamUsedGb { get; set; }
    public float RamTotalGb { get; set; }

    public float NetDownKbps { get; set; }
    public float NetUpKbps { get; set; }

    public float DiskLoad { get; set; }
    public float? DiskTemp { get; set; }

    public bool HasAdminSensors { get; set; }
    public string TempSourceLabel { get; set; } = "Čekám…";

    public float[] CpuHistory { get; set; } = [];
    public float[] GpuHistory { get; set; } = [];
    public float[] CpuTempHistory { get; set; } = [];
    public float[] GpuTempHistory { get; set; } = [];
}

public sealed class MediaSnapshot
{
    public bool HasSession { get; set; }
    public bool IsPlaying { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Album { get; set; } = string.Empty;
    public string AppName { get; set; } = string.Empty;
    public byte[]? ThumbnailBytes { get; set; }
    public string ThumbnailHash { get; set; } = string.Empty;
    public TimeSpan Position { get; set; }
    public TimeSpan Duration { get; set; }
}

public sealed class WeatherSnapshot
{
    public bool IsLoaded { get; set; }
    public string City { get; set; } = "Prague";
    public double TemperatureC { get; set; }
    public double FeelsLikeC { get; set; }
    public double MinTempC { get; set; }
    public double MaxTempC { get; set; }
    public int HumidityPercent { get; set; }
    public double WindKmh { get; set; }
    public int WeatherCode { get; set; }
    public string ConditionCzech { get; set; } = "Načítám…";
    public bool IsDay { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}
