using SkiaSharp;

namespace TurzxStudio.Models;

public sealed record ThemePalette(
    string Id,
    string Name,
    string BackgroundHex,
    string SurfaceHex,
    string SurfaceBorderHex,
    string AccentPrimaryHex,
    string AccentSecondaryHex,
    string TextPrimaryHex,
    string TextSecondaryHex,
    string GoodHex,
    string WarnHex,
    string DangerHex)
{
    public SKColor Background => SKColor.Parse(BackgroundHex);
    public SKColor Surface => SKColor.Parse(SurfaceHex);
    public SKColor SurfaceBorder => SKColor.Parse(SurfaceBorderHex);
    public SKColor AccentPrimary => SKColor.Parse(AccentPrimaryHex);
    public SKColor AccentSecondary => SKColor.Parse(AccentSecondaryHex);
    public SKColor TextPrimary => SKColor.Parse(TextPrimaryHex);
    public SKColor TextSecondary => SKColor.Parse(TextSecondaryHex);
    public SKColor Good => SKColor.Parse(GoodHex);
    public SKColor Warn => SKColor.Parse(WarnHex);
    public SKColor Danger => SKColor.Parse(DangerHex);

    // 10 high-contrast themes tuned specifically for physical 3.5" 16-bit RGB565 LCD panels
    public static IReadOnlyList<ThemePalette> Presets { get; } =
    [
        new("midnight-cyber", "Midnight Cyber", "#000000", "#101828", "#283C58", "#00F0FF", "#FF2E93", "#FFFFFF", "#B8CBE0", "#00E676", "#FFB300", "#FF3D57"),
        new("crimson-radeon", "Crimson Radeon", "#000000", "#181018", "#402430", "#FF2A4B", "#FF9100", "#FFFFFF", "#D8B8C0", "#00E676", "#FFB300", "#FF3D57"),
        new("emerald-pulse", "Emerald Pulse", "#000000", "#081C18", "#184438", "#00F59B", "#38C8FF", "#FFFFFF", "#B0D4C8", "#00E676", "#FFD600", "#FF4057"),
        new("amber-forge", "Amber Forge", "#000000", "#181408", "#483820", "#FFB300", "#FF5722", "#FFFFFF", "#DDD0B8", "#00E676", "#FFD600", "#FF3D57"),
        new("nordic-frost", "Nordic Frost", "#080C10", "#182030", "#384C68", "#78E0F0", "#D098E0", "#FFFFFF", "#C0D0E0", "#78E090", "#FFD060", "#FF6070"),
        new("oled-mono", "High-Contrast Mono", "#000000", "#101010", "#383838", "#FFFFFF", "#00E5FF", "#FFFFFF", "#C8C8C8", "#00E676", "#FFD600", "#FF3D57"),
        new("sakura-neon", "Sakura Neon", "#000000", "#1A1020", "#462652", "#FF66C4", "#5CE1E6", "#FFFFFF", "#E0C4DC", "#00E676", "#FFD600", "#FF3D57"),
        new("matrix-green", "Matrix Terminal", "#000000", "#081808", "#184818", "#00FF41", "#A8FF00", "#E8FFE8", "#88CC94", "#00FF41", "#FFD600", "#FF3D57"),
        new("vapor-sunset", "Vaporwave Sunset", "#000000", "#181028", "#3C2860", "#B366FF", "#FF8C42", "#FFFFFF", "#D0C0E8", "#00E676", "#FFB300", "#FF3D57"),
        new("arctic-cobalt", "Arctic Cobalt", "#000000", "#0C182C", "#244478", "#3B82F6", "#38BDF8", "#FFFFFF", "#BED4F0", "#00E676", "#FFB300", "#FF3D57")
    ];

    public static ThemePalette GetById(string id, string? customAccentHex = null)
    {
        var baseTheme = Presets.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Presets[0];
        if (!string.IsNullOrWhiteSpace(customAccentHex) && SKColor.TryParse(customAccentHex, out _))
        {
            return baseTheme with { AccentPrimaryHex = customAccentHex };
        }
        return baseTheme;
    }
}
