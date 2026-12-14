namespace TurzxStudio.Models;

public enum DisplayOrientation
{
    Portrait = 0,
    ReversePortrait = 1,
    Landscape = 2,
    ReverseLandscape = 3
}

public enum ScreenMode
{
    SystemDashboard = 0,
    PerformanceDetail = 1,
    NowPlaying = 2,
    ClockWeather = 3,
    CustomStudio = 4,
    MinimalClock = 5,
    GamingHud = 6
}

public enum MediaFitMode
{
    Cover = 0,
    Contain = 1
}

public enum ClockFontStyle
{
    TechMono = 0,
    CleanBold = 1,
    UltraLight = 2
}

public enum ClockAlignment
{
    Center = 0,
    BottomLeft = 1,
    TopLeft = 2
}

public class CustomWidgetConfig
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    /// <summary>Normalized X coordinate (0.0 to 1.0)</summary>
    public float X { get; set; }
    /// <summary>Normalized Y coordinate (0.0 to 1.0)</summary>
    public float Y { get; set; }
    public float Scale { get; set; } = 1.0f;
}

public class AppSettings
{
    public string ComPort { get; set; } = "AUTO";
    public bool AutoConnect { get; set; } = true;
    public DisplayOrientation Orientation { get; set; } = DisplayOrientation.Landscape;
    public int Brightness { get; set; } = 45;
    public ScreenMode ActiveScreen { get; set; } = ScreenMode.SystemDashboard;
    public string ThemeId { get; set; } = "midnight-cyber";
    public string CustomAccentHex { get; set; } = string.Empty;

    // Auto-cycle / slideshow
    public bool AutoCycleEnabled { get; set; } = false;
    public int AutoCycleSeconds { get; set; } = 15;
    public List<ScreenMode> CycleScreens { get; set; } =
    [
        ScreenMode.SystemDashboard,
        ScreenMode.NowPlaying,
        ScreenMode.ClockWeather
    ];

    // Weather
    public string WeatherCity { get; set; } = "Prague";
    public double WeatherLat { get; set; } = 50.0755;
    public double WeatherLon { get; set; } = 14.4378;

    // Minimal Clock (Extreme Simple Hodiny + vlastní pozadí / GIF)
    public string ClockBgPath { get; set; } = string.Empty;
    public MediaFitMode ClockBgFit { get; set; } = MediaFitMode.Cover;
    public int ClockBgDim { get; set; } = 35; // 0..85 %
    public bool ClockShowSeconds { get; set; } = true;
    public bool ClockShowDate { get; set; } = true;
    public bool ClockTextShadow { get; set; } = true;
    public ClockFontStyle ClockFontStyle { get; set; } = ClockFontStyle.TechMono;
    public ClockAlignment ClockAlignment { get; set; } = ClockAlignment.Center;

    // Custom Studio (Image / GIF + Widgets)
    public string CustomMediaPath { get; set; } = string.Empty;
    public MediaFitMode CustomMediaFit { get; set; } = MediaFitMode.Cover;
    public int CustomOverlayDim { get; set; } = 35; // 0..85 %
    public bool CustomShowGlassCard { get; set; } = true;
    public List<CustomWidgetConfig> CustomWidgets { get; set; } = CreateDefaultWidgets();

    // Behavior
    public int RefreshIntervalMs { get; set; } = 1000;
    public bool TurnOffOnLock { get; set; } = true;
    public bool TurnOffOnExit { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool StartMinimized { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool SwitchToMediaWhenPlaying { get; set; } = false;
    public int MediaPeekSeconds { get; set; } = 5;

    public static List<CustomWidgetConfig> CreateDefaultWidgets() =>
    [
        new() { Id = "clock", Label = "Hodiny", Enabled = true, X = 0.05f, Y = 0.07f, Scale = 1.0f },
        new() { Id = "date", Label = "Datum", Enabled = true, X = 0.05f, Y = 0.27f, Scale = 1.0f },
        new() { Id = "cpu", Label = "CPU", Enabled = true, X = 0.04f, Y = 0.72f, Scale = 0.95f },
        new() { Id = "gpu", Label = "GPU", Enabled = true, X = 0.36f, Y = 0.72f, Scale = 0.95f },
        new() { Id = "vram", Label = "VRAM", Enabled = false, X = 0.68f, Y = 0.45f, Scale = 0.95f },
        new() { Id = "ram", Label = "RAM", Enabled = true, X = 0.68f, Y = 0.72f, Scale = 0.95f },
        new() { Id = "weather", Label = "Počasí", Enabled = true, X = 0.66f, Y = 0.07f, Scale = 1.0f },
        new() { Id = "media", Label = "Právě hraje", Enabled = false, X = 0.04f, Y = 0.46f, Scale = 1.0f }
    ];
}
