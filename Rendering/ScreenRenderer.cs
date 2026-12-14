using System.Globalization;
using SkiaSharp;
using TurzxStudio.Models;
using TurzxStudio.Services;

namespace TurzxStudio.Rendering;

public sealed class ScreenRenderer : IDisposable
{
    private static readonly CultureInfo CzechCulture = new("cs-CZ");

    private readonly SKTypeface _fontRegular;
    private readonly SKTypeface _fontLight;
    private readonly SKTypeface _fontBold;
    private readonly SKTypeface _fontMono;

    private string _cachedArtHash = string.Empty;
    private SKBitmap? _cachedArtBitmap;
    private SKBitmap? _cachedBlurredArt;
    private int _animTick;

    public ScreenRenderer()
    {
        _fontRegular = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal) ?? SKTypeface.Default;
        _fontLight = SKTypeface.FromFamilyName("Segoe UI Light", SKFontStyle.Normal) ?? _fontRegular;
        _fontBold = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;
        _fontMono = SKTypeface.FromFamilyName("Cascadia Mono", SKFontStyle.Bold)
                    ?? SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
                    ?? _fontBold;
    }

    public SKBitmap RenderFrame(
        int width,
        int height,
        AppSettings settings,
        HardwareSnapshot hw,
        MediaSnapshot media,
        WeatherSnapshot weather,
        GifPlayer gifPlayer,
        GifPlayer? clockGifPlayer = null)
    {
        _animTick++;

        var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        var theme = ThemePalette.GetById(settings.ThemeId, settings.CustomAccentHex);
        bool isLandscape = width >= height;

        switch (settings.ActiveScreen)
        {
            case ScreenMode.SystemDashboard:
                RenderSystemDashboard(canvas, width, height, isLandscape, theme, hw);
                break;

            case ScreenMode.PerformanceDetail:
                RenderPerformanceDetail(canvas, width, height, isLandscape, theme, hw);
                break;

            case ScreenMode.NowPlaying:
                RenderNowPlaying(canvas, width, height, isLandscape, theme, media);
                break;

            case ScreenMode.ClockWeather:
                RenderClockWeather(canvas, width, height, isLandscape, theme, weather);
                break;

            case ScreenMode.CustomStudio:
                RenderCustomStudio(canvas, width, height, theme, settings, hw, media, weather, gifPlayer);
                break;

            case ScreenMode.MinimalClock:
                RenderMinimalClock(canvas, width, height, isLandscape, theme, settings, clockGifPlayer);
                break;

            case ScreenMode.GamingHud:
                RenderGamingHud(canvas, width, height, isLandscape, theme, hw);
                break;
        }

        canvas.Flush();
        return bitmap;
    }

    #region 1. System Dashboard (High-Contrast 3.5" LCD Optimized)
    private void RenderSystemDashboard(SKCanvas c, int w, int h, bool landscape, ThemePalette t, HardwareSnapshot hw)
    {
        c.Clear(t.Background);
        DrawTopHeader(c, w, t, "SYSTÉM", DateTime.Now.ToString("HH:mm:ss"));

        if (landscape)
        {
            const float pad = 10;
            const float topY = 42;
            float colW = (w - pad * 3) / 2f; // 225
            float topCardH = 168;
            float botY = topY + topCardH + 8;
            float botCardH = h - botY - pad; // 92

            // CPU Card
            var cpuRect = new SKRect(pad, topY, pad + colW, topY + topCardH);
            DrawCard(c, cpuRect, t, t.AccentPrimary);
            DrawMetricGaugeCard(c, cpuRect, t, "CPU", hw.CpuName, hw.CpuLoad, hw.CpuTemp,
                hw.CpuClockMhz.HasValue ? $"{hw.CpuClockMhz.Value / 1000f:F2} GHz" : (hw.CpuPowerW.HasValue ? $"{hw.CpuPowerW.Value:F0} W" : ""),
                t.AccentPrimary);

            // GPU Card
            var gpuRect = new SKRect(pad * 2 + colW, topY, w - pad, topY + topCardH);
            DrawCard(c, gpuRect, t, t.AccentSecondary);
            string gpuSub = hw.GpuVramUsedGb.HasValue && hw.GpuVramTotalGb.HasValue
                ? $"VRAM {hw.GpuVramUsedGb.Value:F1}/{hw.GpuVramTotalGb.Value:F0}G"
                : (hw.GpuPowerW.HasValue ? $"{hw.GpuPowerW.Value:F0} W" : "");
            DrawMetricGaugeCard(c, gpuRect, t, "GPU", hw.GpuName, hw.GpuLoad, hw.GpuTemp, gpuSub, t.AccentSecondary);

            // RAM + Disk Card
            var ramRect = new SKRect(pad, botY, pad + colW, botY + botCardH);
            DrawCard(c, ramRect, t);
            DrawRamAndDiskCard(c, ramRect, t, hw);

            // Sparkline + Net Card
            var netRect = new SKRect(pad * 2 + colW, botY, w - pad, botY + botCardH);
            DrawCard(c, netRect, t);
            DrawMiniHistoryAndNetCard(c, netRect, t, hw);
        }
        else
        {
            const float pad = 10;
            const float topY = 42;
            float colW = (w - pad * 3) / 2f; // 145
            float gaugeH = 186;

            var cpuRect = new SKRect(pad, topY, pad + colW, topY + gaugeH);
            DrawCard(c, cpuRect, t, t.AccentPrimary);
            DrawMetricGaugeCard(c, cpuRect, t, "CPU", hw.CpuName, hw.CpuLoad, hw.CpuTemp,
                hw.CpuClockMhz.HasValue ? $"{hw.CpuClockMhz.Value / 1000f:F1} GHz" : "", t.AccentPrimary);

            var gpuRect = new SKRect(pad * 2 + colW, topY, w - pad, topY + gaugeH);
            DrawCard(c, gpuRect, t, t.AccentSecondary);
            DrawMetricGaugeCard(c, gpuRect, t, "GPU", hw.GpuName, hw.GpuLoad, hw.GpuTemp,
                hw.GpuVramUsedGb.HasValue ? $"{hw.GpuVramUsedGb.Value:F1}G VRAM" : "", t.AccentSecondary);

            float ramY = topY + gaugeH + 10;
            var ramRect = new SKRect(pad, ramY, w - pad, ramY + 96);
            DrawCard(c, ramRect, t);
            DrawRamAndDiskCard(c, ramRect, t, hw);

            float netY = ramY + 106;
            var netRect = new SKRect(pad, netY, w - pad, h - pad);
            DrawCard(c, netRect, t);
            DrawMiniHistoryAndNetCard(c, netRect, t, hw);
        }
    }

    private void DrawMetricGaugeCard(
        SKCanvas c, SKRect r, ThemePalette t,
        string tag, string subtitle, float loadPercent, float? tempC, string footer, SKColor accent)
    {
        bool compact = r.Width < 170;

        // Bold tag + high-contrast temperature pill
        DrawText(c, tag, r.Left + 12, r.Top + 26, 15, accent, _fontBold);
        string tempText = tempC.HasValue ? $"{tempC.Value:F0}°C" : "—°C";
        SKColor tempColor = tempC.HasValue ? GetTempColor(tempC.Value, t) : t.TextSecondary;
        float pillW = compact ? 52 : 60;
        DrawPill(c, r.Right - pillW - 10, r.Top + 9, pillW, 24,
            tempC.HasValue ? tempColor.WithAlpha(55) : t.SurfaceBorder,
            tempC.HasValue ? tempColor : t.TextSecondary,
            tempText, 13.5f, borderColor: tempC.HasValue ? tempColor.WithAlpha(160) : null);

        // Bold Thick Radial Gauge
        float cx = r.MidX;
        float cy = r.Top + (compact ? 98 : 94);
        float radius = compact ? 42 : 47;
        float stroke = compact ? 10.5f : 12f;

        var oval = new SKRect(cx - radius, cy - radius, cx + radius, cy + radius);

        using (var bgArc = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = stroke,
            StrokeCap = SKStrokeCap.Round,
            Color = t.SurfaceBorder
        })
        {
            c.DrawArc(oval, 135, 270, false, bgArc);
        }

        float sweep = Math.Clamp(loadPercent, 0f, 100f) / 100f * 270f;
        if (sweep > 0.5f)
        {
            using var fgArc = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = stroke,
                StrokeCap = SKStrokeCap.Round,
                Color = accent
            };
            c.DrawArc(oval, 135, sweep, false, fgArc);
        }

        // Big crisp desk-readable percentage
        string pct = $"{loadPercent:F0}";
        DrawTextCentered(c, pct, cx - 4, cy + 10, compact ? 28 : 33, t.TextPrimary, _fontMono);
        DrawText(c, "%", cx + (pct.Length >= 3 ? 26 : pct.Length == 2 ? 18 : 10), cy + 8, 13, t.TextSecondary, _fontBold);

        // Model name & sub-stat (crisp 12.5px-13px, easy to read from desk)
        DrawTextCentered(c, Truncate(subtitle, compact ? 14 : 20), cx, r.Bottom - 24, 12.5f, t.TextPrimary, _fontBold);
        if (!string.IsNullOrEmpty(footer))
            DrawTextCentered(c, Truncate(footer, compact ? 15 : 22), cx, r.Bottom - 8, 11.5f, t.TextSecondary, _fontMono);
    }

    private void DrawRamAndDiskCard(SKCanvas c, SKRect r, ThemePalette t, HardwareSnapshot hw)
    {
        DrawText(c, "RAM", r.Left + 12, r.Top + 23, 14, t.AccentPrimary, _fontBold);
        string ramRight = hw.RamTotalGb > 0.1f
            ? $"{hw.RamUsedGb:F1}/{hw.RamTotalGb:F0} GB"
            : $"{hw.RamLoad:F0}%";
        DrawTextRight(c, ramRight, r.Right - 12, r.Top + 23, 13.5f, t.TextPrimary, _fontMono);

        // Thick high-contrast progress bar
        var barBg = new SKRect(r.Left + 12, r.Top + 34, r.Right - 12, r.Top + 50);
        using (var p = new SKPaint { IsAntialias = true, Color = t.SurfaceBorder })
            c.DrawRoundRect(barBg, 7, 7, p);

        float fillW = Math.Clamp(hw.RamLoad / 100f, 0f, 1f) * barBg.Width;
        if (fillW > 3)
        {
            var barFg = new SKRect(barBg.Left, barBg.Top, barBg.Left + fillW, barBg.Bottom);
            using var p = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateLinearGradient(
                    new SKPoint(barBg.Left, 0), new SKPoint(barBg.Right, 0),
                    new[] { t.AccentPrimary, t.AccentSecondary }, SKShaderTileMode.Clamp)
            };
            c.DrawRoundRect(barFg, 7, 7, p);
        }

        DrawText(c, $"{hw.RamLoad:F0}%", r.Left + 12, r.Bottom - 12, 13f, t.TextPrimary, _fontMono);
        string diskInfo = hw.DiskTemp.HasValue
            ? $"SSD {hw.DiskLoad:F0}% • {hw.DiskTemp.Value:F0}°C"
            : $"Disk {hw.DiskLoad:F0}%";
        DrawTextRight(c, diskInfo, r.Right - 12, r.Bottom - 12, 12f, t.TextSecondary, _fontBold);
    }

    private void DrawMiniHistoryAndNetCard(SKCanvas c, SKRect r, ThemePalette t, HardwareSnapshot hw)
    {
        DrawText(c, "SÍŤ", r.Left + 12, r.Top + 22, 13, t.TextSecondary, _fontBold);
        DrawTextRight(c, $"↓{FormatSpeed(hw.NetDownKbps)}  ↑{FormatSpeed(hw.NetUpKbps)}",
            r.Right - 12, r.Top + 22, 12.5f, t.TextPrimary, _fontMono);

        var chartRect = new SKRect(r.Left + 10, r.Top + 30, r.Right - 10, r.Bottom - 10);
        DrawGridLines(c, chartRect, t.SurfaceBorder);
        DrawSparkline(c, chartRect, hw.CpuHistory, 100f, t.AccentPrimary, fillAlpha: 55, strokeWidth: 2.5f);
        DrawSparkline(c, chartRect, hw.GpuHistory, 100f, t.AccentSecondary, fillAlpha: 40, strokeWidth: 2.5f);
    }
    #endregion

    #region 2. Performance Detail & Live Charts
    private void RenderPerformanceDetail(SKCanvas c, int w, int h, bool landscape, ThemePalette t, HardwareSnapshot hw)
    {
        c.Clear(t.Background);
        DrawTopHeader(c, w, t, "GRAFY & TELEMETRIE", DateTime.Now.ToString("HH:mm:ss"));

        const float pad = 10;
        const float topY = 42;

        if (landscape)
        {
            float chartH = 110;
            var cpuChartCard = new SKRect(pad, topY, w - pad, topY + chartH);
            DrawCard(c, cpuChartCard, t, t.AccentPrimary);
            DrawDetailChartPanel(c, cpuChartCard, t,
                $"CPU • {hw.CpuName}",
                $"{hw.CpuLoad:F0}%",
                hw.CpuTemp,
                hw.CpuClockMhz.HasValue ? $"{hw.CpuClockMhz.Value / 1000f:F2} GHz" : "",
                hw.CpuPowerW.HasValue ? $"{hw.CpuPowerW.Value:F0} W" : "",
                hw.CpuHistory, t.AccentPrimary);

            float gpuY = topY + chartH + 8;
            var gpuChartCard = new SKRect(pad, gpuY, w - pad, gpuY + chartH);
            DrawCard(c, gpuChartCard, t, t.AccentSecondary);
            string gpuExtra = hw.GpuHotspotTemp.HasValue ? $"Hot {hw.GpuHotspotTemp.Value:F0}°C" : "";
            string gpuPower = hw.GpuPowerW.HasValue ? $"{hw.GpuPowerW.Value:F0} W" : "";
            DrawDetailChartPanel(c, gpuChartCard, t,
                $"GPU • {hw.GpuName}",
                $"{hw.GpuLoad:F0}%",
                hw.GpuTemp,
                gpuExtra, gpuPower,
                hw.GpuHistory, t.AccentSecondary);

            float footY = gpuY + chartH + 8;
            var footRect = new SKRect(pad, footY, w - pad, h - pad);
            DrawCard(c, footRect, t);
            DrawDetailFooterStrip(c, footRect, t, hw);
        }
        else
        {
            float chartH = 152;
            var cpuChartCard = new SKRect(pad, topY, w - pad, topY + chartH);
            DrawCard(c, cpuChartCard, t, t.AccentPrimary);
            DrawDetailChartPanel(c, cpuChartCard, t,
                $"CPU • {hw.CpuName}", $"{hw.CpuLoad:F0}%",
                hw.CpuTemp,
                hw.CpuClockMhz.HasValue ? $"{hw.CpuClockMhz.Value / 1000f:F2} GHz" : "", "",
                hw.CpuHistory, t.AccentPrimary);

            float gpuY = topY + chartH + 10;
            var gpuChartCard = new SKRect(pad, gpuY, w - pad, gpuY + chartH);
            DrawCard(c, gpuChartCard, t, t.AccentSecondary);
            DrawDetailChartPanel(c, gpuChartCard, t,
                $"GPU • {hw.GpuName}", $"{hw.GpuLoad:F0}%",
                hw.GpuTemp,
                hw.GpuPowerW.HasValue ? $"{hw.GpuPowerW.Value:F0} W" : "", "",
                hw.GpuHistory, t.AccentSecondary);

            float footY = gpuY + chartH + 10;
            var footRect = new SKRect(pad, footY, w - pad, h - pad);
            DrawCard(c, footRect, t);
            DrawDetailFooterStrip(c, footRect, t, hw);
        }
    }

    private void DrawDetailChartPanel(
        SKCanvas c, SKRect r, ThemePalette t,
        string title, string bigVal, float? tempC, string stat1, string stat2,
        float[] history, SKColor accent)
    {
        DrawText(c, Truncate(title, 26), r.Left + 12, r.Top + 23, 13.5f, accent, _fontBold);

        string tempStr = tempC.HasValue ? $"{tempC.Value:F0}°C" : "—°C";
        SKColor tempCol = tempC.HasValue ? GetTempColor(tempC.Value, t) : t.TextSecondary;
        DrawTextRight(c, tempStr, r.Right - 12, r.Top + 25, 19f, tempCol, _fontMono);
        DrawTextRight(c, bigVal, r.Right - 76, r.Top + 25, 19f, t.TextPrimary, _fontMono);

        string sub = string.Join("  •  ", new[] { stat1, stat2 }.Where(s => !string.IsNullOrEmpty(s)));
        if (!string.IsNullOrEmpty(sub))
            DrawText(c, sub, r.Left + 12, r.Top + 40, 11.5f, t.TextSecondary, _fontMono);

        var chartArea = new SKRect(r.Left + 10, r.Top + 46, r.Right - 10, r.Bottom - 8);
        DrawGridLines(c, chartArea, t.SurfaceBorder);
        DrawSparkline(c, chartArea, history, 100f, accent, fillAlpha: 75, strokeWidth: 2.8f);
    }

    private void DrawDetailFooterStrip(SKCanvas c, SKRect r, ThemePalette t, HardwareSnapshot hw)
    {
        float midY = r.MidY + 5;
        string vram = hw.GpuVramUsedGb.HasValue && hw.GpuVramTotalGb.HasValue
            ? $"VRAM {hw.GpuVramUsedGb.Value:F1}/{hw.GpuVramTotalGb.Value:F0}G"
            : $"RAM {hw.RamLoad:F0}%";
        string fan = hw.GpuFanRpm.HasValue
            ? $"FAN {hw.GpuFanRpm.Value:F0} RPM"
            : (hw.GpuFanPercent.HasValue ? $"FAN {hw.GpuFanPercent.Value:F0}%" : $"RAM {hw.RamUsedGb:F1}G");
        string net = $"↓{FormatSpeed(hw.NetDownKbps)} ↑{FormatSpeed(hw.NetUpKbps)}";

        if (r.Width > 350)
        {
            DrawText(c, vram, r.Left + 12, midY, 12.5f, t.TextPrimary, _fontMono);
            DrawTextCentered(c, fan, r.MidX - 10, midY, 12.5f, t.TextSecondary, _fontMono);
            DrawTextRight(c, net, r.Right - 12, midY, 12.5f, t.AccentPrimary, _fontMono);
        }
        else
        {
            DrawText(c, vram, r.Left + 12, r.Top + 26, 13f, t.TextPrimary, _fontMono);
            DrawTextRight(c, fan, r.Right - 12, r.Top + 26, 13f, t.TextSecondary, _fontMono);
            DrawText(c, $"RAM {hw.RamUsedGb:F1}/{hw.RamTotalGb:F0} GB ({hw.RamLoad:F0}%)", r.Left + 12, r.Top + 54, 12.5f, t.TextSecondary, _fontBold);
            DrawText(c, net, r.Left + 12, r.Top + 80, 13f, t.AccentPrimary, _fontMono);
        }
    }
    #endregion

    #region 3. Now Playing (Crisp 3.5" LCD + Instant Live Progress Bar)
    private void RenderNowPlaying(SKCanvas c, int w, int h, bool landscape, ThemePalette t, MediaSnapshot media)
    {
        UpdateAlbumArtCache(media);

        if (_cachedBlurredArt != null && media.HasSession)
        {
            DrawImageFit(c, _cachedBlurredArt, new SKRect(0, 0, w, h), MediaFitMode.Cover);
            // Deep clean directional scrim so text pops crisply on low-contrast 3.5" LCDs
            using var dim = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0), new SKPoint(w, h),
                    new[] { new SKColor(0, 0, 0, 185), new SKColor(0, 0, 0, 235) },
                    SKShaderTileMode.Clamp)
            };
            c.DrawRect(0, 0, w, h, dim);
        }
        else
        {
            c.Clear(t.Background);
        }

        // Top app badge + large crisp clock
        string statusBadge = media.HasSession
            ? (media.IsPlaying ? $"▶  {media.AppName}" : $"❚❚  {media.AppName}")
            : "MÉDIA";
        DrawPill(c, 14, 10, 148, 26, new SKColor(12, 18, 28, 225),
            media.IsPlaying ? t.AccentPrimary : t.TextSecondary,
            Truncate(statusBadge, 15), 13,
            borderColor: media.IsPlaying ? t.AccentPrimary.WithAlpha(160) : t.SurfaceBorder);
        DrawTextRight(c, DateTime.Now.ToString("HH:mm"), w - 14, 29, 17, t.TextPrimary, _fontMono);

        if (!media.HasSession)
        {
            DrawMusicPlaceholder(c, w / 2f, h / 2f - 28, 38, t.AccentPrimary);
            DrawTextCentered(c, "Nic právě nehraje", w / 2f, h / 2f + 30, 22, t.TextPrimary, _fontBold);
            DrawTextCentered(c, "Spusť Spotify, YouTube nebo jiný přehrávač", w / 2f, h / 2f + 56, 13.5f, t.TextSecondary, _fontRegular);
            return;
        }

        if (landscape)
        {
            // Big crisp Album Cover on left
            float artSize = 186;
            var artRect = new SKRect(16, 52, 16 + artSize, 52 + artSize);
            DrawAlbumCover(c, artRect, _cachedArtBitmap, t);

            // Right: Bold desk-readable typography
            float tx = artRect.Right + 18;
            float maxTw = w - tx - 14;

            DrawWrappedText(c, media.Title, tx, 78, maxTw, 23, 2, t.TextPrimary, _fontBold);
            DrawText(c, TruncateByWidth(media.Artist, maxTw, 16.5f, _fontBold), tx, 142, 16.5f, t.AccentPrimary, _fontBold);
            if (!string.IsNullOrWhiteSpace(media.Album))
                DrawText(c, TruncateByWidth(media.Album, maxTw, 13.5f, _fontRegular), tx, 166, 13.5f, t.TextSecondary, _fontRegular);

            // Bold equalizer bars
            DrawEqualizer(c, new SKRect(tx, 184, w - 16, 236), t, media.IsPlaying);

            // Bottom thick progress bar + large crisp timestamps
            DrawMediaProgress(c, new SKRect(16, h - 54, w - 16, h - 14), t, media);
        }
        else
        {
            float artSize = 204;
            float ax = (w - artSize) / 2f;
            var artRect = new SKRect(ax, 50, ax + artSize, 50 + artSize);
            DrawAlbumCover(c, artRect, _cachedArtBitmap, t);

            float maxTw = w - 28;
            DrawTextCentered(c, TruncateByWidth(media.Title, maxTw, 22, _fontBold), w / 2f, 290, 22, t.TextPrimary, _fontBold);
            DrawTextCentered(c, TruncateByWidth(media.Artist, maxTw, 16.5f, _fontBold), w / 2f, 318, 16.5f, t.AccentPrimary, _fontBold);
            if (!string.IsNullOrWhiteSpace(media.Album))
                DrawTextCentered(c, TruncateByWidth(media.Album, maxTw, 13, _fontRegular), w / 2f, 342, 13, t.TextSecondary, _fontRegular);

            DrawEqualizer(c, new SKRect(28, 356, w - 28, 408), t, media.IsPlaying);
            DrawMediaProgress(c, new SKRect(16, h - 56, w - 16, h - 14), t, media);
        }
    }

    private void UpdateAlbumArtCache(MediaSnapshot media)
    {
        if (string.Equals(_cachedArtHash, media.ThumbnailHash, StringComparison.Ordinal))
            return;

        _cachedArtHash = media.ThumbnailHash;
        _cachedArtBitmap?.Dispose();
        _cachedBlurredArt?.Dispose();
        _cachedArtBitmap = null;
        _cachedBlurredArt = null;

        if (media.ThumbnailBytes is not { Length: > 0 }) return;

        try
        {
            using var raw = SKBitmap.Decode(media.ThumbnailBytes);
            if (raw == null) return;

            _cachedArtBitmap = raw.Resize(new SKImageInfo(220, 220, SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.High)
                               ?? raw.Copy();

            var blurBmp = new SKBitmap(240, 160, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var bc = new SKCanvas(blurBmp))
            using (var paint = new SKPaint
            {
                IsAntialias = true,
                FilterQuality = SKFilterQuality.Medium,
                ImageFilter = SKImageFilter.CreateBlur(16, 16)
            })
            {
                bc.DrawBitmap(raw, new SKRect(0, 0, 240, 160), paint);
            }
            _cachedBlurredArt = blurBmp;
        }
        catch { }
    }

    private void DrawAlbumCover(SKCanvas c, SKRect r, SKBitmap? art, ThemePalette t)
    {
        c.Save();
        using (var clipPath = new SKPath())
        {
            clipPath.AddRoundRect(r, 14, 14);
            c.ClipPath(clipPath, SKClipOperation.Intersect, true);
        }

        if (art != null)
        {
            DrawImageFit(c, art, r, MediaFitMode.Cover);
        }
        else
        {
            using var bg = new SKPaint
            {
                Shader = SKShader.CreateLinearGradient(
                    new SKPoint(r.Left, r.Top), new SKPoint(r.Right, r.Bottom),
                    new[] { t.Surface, t.SurfaceBorder }, SKShaderTileMode.Clamp)
            };
            c.DrawRect(r, bg);
            DrawMusicPlaceholder(c, r.MidX, r.MidY, 34, t.AccentPrimary);
        }
        c.Restore();

        using var border = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            Color = SKColors.White.WithAlpha(90)
        };
        c.DrawRoundRect(r, 14, 14, border);
    }

    private void DrawEqualizer(SKCanvas c, SKRect r, ThemePalette t, bool isPlaying)
    {
        const int bars = 14;
        float gap = 5f;
        float barW = (r.Width - gap * (bars - 1)) / bars;

        for (int i = 0; i < bars; i++)
        {
            float amp = isPlaying
                ? 0.24f + 0.76f * (float)Math.Abs(Math.Sin(_animTick * 0.55 + i * 0.7) * Math.Cos(_animTick * 0.27 + i * 0.35))
                : 0.16f;
            float bh = Math.Max(5f, amp * r.Height);
            float bx = r.Left + i * (barW + gap);
            var br = new SKRect(bx, r.Bottom - bh, bx + barW, r.Bottom);

            float mix = i / (float)(bars - 1);
            var color = LerpColor(t.AccentPrimary, t.AccentSecondary, mix);
            using var p = new SKPaint { IsAntialias = true, Color = isPlaying ? color : color.WithAlpha(110) };
            c.DrawRoundRect(br, 3, 3, p);
        }
    }

    private void DrawMediaProgress(SKCanvas c, SKRect r, ThemePalette t, MediaSnapshot media)
    {
        bool hasDuration = media.Duration.TotalSeconds > 1;
        float ratio = hasDuration
            ? (float)Math.Clamp(media.Position.TotalSeconds / media.Duration.TotalSeconds, 0, 1)
            : (media.IsPlaying ? (float)((_animTick % 20) / 20.0) : 0f);

        // Thick 10px high-contrast progress bar
        var track = new SKRect(r.Left, r.Top + 2, r.Right, r.Top + 12);
        using (var bg = new SKPaint { IsAntialias = true, Color = new SKColor(52, 66, 90) })
            c.DrawRoundRect(track, 5, 5, bg);

        if (hasDuration)
        {
            float fgW = Math.Max(ratio > 0 ? 8f : 0f, track.Width * ratio);
            if (fgW > 1)
            {
                var fg = new SKRect(track.Left, track.Top, Math.Min(track.Right, track.Left + fgW), track.Bottom);
                using var p = new SKPaint
                {
                    IsAntialias = true,
                    Shader = SKShader.CreateLinearGradient(
                        new SKPoint(track.Left, 0), new SKPoint(track.Right, 0),
                        new[] { t.AccentPrimary, t.AccentSecondary }, SKShaderTileMode.Clamp)
                };
                c.DrawRoundRect(fg, 5, 5, p);

                // Bright playhead dot
                using var dot = new SKPaint { IsAntialias = true, Color = SKColors.White };
                c.DrawCircle(fg.Right, track.MidY, 6f, dot);
            }

            DrawText(c, FormatDuration(media.Position), r.Left, r.Bottom, 14f, t.TextPrimary, _fontMono);
            DrawTextRight(c, FormatDuration(media.Duration), r.Right, r.Bottom, 14f, t.TextSecondary, _fontMono);
        }
        else
        {
            // Even before Duration arrives (or on live streams), always show real-time ticking elapsed time!
            if (media.IsPlaying)
            {
                float segW = track.Width * 0.28f;
                float segX = track.Left + (track.Width - segW) * ratio;
                using var p = new SKPaint { IsAntialias = true, Color = t.AccentPrimary };
                c.DrawRoundRect(new SKRect(segX, track.Top, segX + segW, track.Bottom), 5, 5, p);
            }

            DrawText(c, FormatDuration(media.Position), r.Left, r.Bottom, 14f, t.TextPrimary, _fontMono);
            DrawTextRight(c, media.IsPlaying ? "ŽIVĚ / PŘEHRÁVÁNÍ" : "POZASTAVENO", r.Right, r.Bottom, 12.5f, t.AccentPrimary, _fontBold);
        }
    }
    #endregion

    #region 4. Clock & Weather
    private void RenderClockWeather(SKCanvas c, int w, int h, bool landscape, ThemePalette t, WeatherSnapshot weather)
    {
        c.Clear(t.Background);
        var now = DateTime.Now;
        string dayName = CzechCulture.DateTimeFormat.GetDayName(now.DayOfWeek);
        dayName = char.ToUpper(dayName[0], CzechCulture) + dayName[1..];
        string dateLine = $"{dayName}, {now.ToString("d. MMMM yyyy", CzechCulture)}";

        if (landscape)
        {
            string hm = now.ToString("HH:mm");
            string sec = now.ToString(":ss");

            DrawText(c, hm, 22, 122, 100, t.TextPrimary, _fontMono);
            DrawText(c, sec, 332, 118, 46, t.AccentPrimary, _fontMono);
            DrawText(c, dateLine, 26, 158, 19, t.TextSecondary, _fontBold);

            var wxRect = new SKRect(14, 178, w - 14, h - 14);
            DrawCard(c, wxRect, t, t.AccentPrimary);
            DrawWeatherPanel(c, wxRect, t, weather, isPortrait: false);
        }
        else
        {
            DrawTextCentered(c, now.ToString("HH:mm"), w / 2f, 124, 92, t.TextPrimary, _fontMono);
            DrawTextCentered(c, now.ToString("ss") + " s", w / 2f, 162, 25, t.AccentPrimary, _fontMono);
            DrawTextCentered(c, dateLine, w / 2f, 198, 16.5f, t.TextSecondary, _fontBold);

            var wxRect = new SKRect(14, 224, w - 14, h - 14);
            DrawCard(c, wxRect, t, t.AccentPrimary);
            DrawWeatherPanel(c, wxRect, t, weather, isPortrait: true);
        }
    }

    private void DrawWeatherPanel(SKCanvas c, SKRect r, ThemePalette t, WeatherSnapshot wx, bool isPortrait)
    {
        if (!wx.IsLoaded)
        {
            DrawTextCentered(c, $"Počasí • {wx.City}", r.MidX, r.MidY - 8, 17, t.TextPrimary, _fontBold);
            DrawTextCentered(c, "Načítám z Open-Meteo…", r.MidX, r.MidY + 18, 13.5f, t.TextSecondary, _fontRegular);
            return;
        }

        if (!isPortrait)
        {
            DrawWeatherIcon(c, r.Left + 52, r.MidY + 2, 32, wx.WeatherCode, wx.IsDay, t);

            DrawText(c, $"{wx.TemperatureC:F0}°C", r.Left + 102, r.MidY + 10, 48, t.TextPrimary, _fontMono);
            DrawText(c, wx.ConditionCzech, r.Left + 104, r.Bottom - 14, 15f, t.AccentPrimary, _fontBold);

            float rx = r.Right - 14;
            DrawTextRight(c, wx.City.ToUpperInvariant(), rx, r.Top + 28, 14.5f, t.TextPrimary, _fontBold);
            DrawTextRight(c, $"Pocitově {wx.FeelsLikeC:F0}°C", rx, r.Top + 52, 13.5f, t.TextSecondary, _fontBold);
            DrawTextRight(c, $"{wx.MinTempC:F0}° / {wx.MaxTempC:F0}°C", rx, r.Top + 76, 13.5f, t.TextPrimary, _fontMono);
            DrawTextRight(c, $"{wx.HumidityPercent}% • {wx.WindKmh:F0} km/h", rx, r.Top + 100, 13f, t.TextSecondary, _fontMono);
        }
        else
        {
            DrawTextCentered(c, wx.City.ToUpperInvariant(), r.MidX, r.Top + 30, 15.5f, t.AccentPrimary, _fontBold);
            DrawWeatherIcon(c, r.MidX - 66, r.Top + 90, 30, wx.WeatherCode, wx.IsDay, t);
            DrawText(c, $"{wx.TemperatureC:F0}°C", r.MidX - 12, r.Top + 108, 50, t.TextPrimary, _fontMono);
            DrawTextCentered(c, wx.ConditionCzech, r.MidX, r.Top + 146, 17.5f, t.TextPrimary, _fontBold);
            DrawTextCentered(c, $"Pocitově {wx.FeelsLikeC:F0}°C  •  {wx.MinTempC:F0}°/{wx.MaxTempC:F0}°", r.MidX, r.Top + 178, 13.5f, t.TextSecondary, _fontBold);
            DrawTextCentered(c, $"Vlhkost {wx.HumidityPercent}%  •  Vítr {wx.WindKmh:F0} km/h", r.MidX, r.Top + 206, 13.5f, t.TextSecondary, _fontMono);
        }
    }

    private static void DrawWeatherIcon(SKCanvas c, float cx, float cy, float size, int wmoCode, bool isDay, ThemePalette t)
    {
        bool isClear = wmoCode is 0 or 1;
        bool isPartly = wmoCode == 2;
        bool isRain = wmoCode is >= 51 and <= 67 or >= 80 and <= 82;
        bool isSnow = wmoCode is >= 71 and <= 77 or 85 or 86;
        bool isStorm = wmoCode >= 95;

        if (isClear || isPartly)
        {
            float sx = isPartly ? cx - size * 0.25f : cx;
            float sy = isPartly ? cy - size * 0.25f : cy;
            float sr = isPartly ? size * 0.42f : size * 0.52f;

            using var sunPaint = new SKPaint
            {
                IsAntialias = true,
                Color = isDay ? new SKColor(255, 200, 0) : new SKColor(160, 230, 255)
            };
            c.DrawCircle(sx, sy, sr, sunPaint);

            if (isDay)
            {
                using var rayPaint = new SKPaint
                {
                    IsAntialias = true,
                    Color = new SKColor(255, 200, 0),
                    StrokeWidth = 3f,
                    StrokeCap = SKStrokeCap.Round
                };
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * Math.PI / 4.0;
                    float r1 = sr + 4;
                    float r2 = sr + 10;
                    c.DrawLine(
                        sx + (float)Math.Cos(ang) * r1, sy + (float)Math.Sin(ang) * r1,
                        sx + (float)Math.Cos(ang) * r2, sy + (float)Math.Sin(ang) * r2,
                        rayPaint);
                }
            }
        }

        if (!isClear)
        {
            using var cloudPaint = new SKPaint
            {
                IsAntialias = true,
                Color = isStorm ? new SKColor(176, 192, 212) : SKColors.White
            };
            float cyOff = (isRain || isSnow || isStorm) ? cy - 5 : cy + 4;
            c.DrawCircle(cx - size * 0.32f, cyOff + 3, size * 0.34f, cloudPaint);
            c.DrawCircle(cx + size * 0.02f, cyOff - 6, size * 0.42f, cloudPaint);
            c.DrawCircle(cx + size * 0.38f, cyOff + 4, size * 0.30f, cloudPaint);
            c.DrawRoundRect(new SKRect(cx - size * 0.62f, cyOff, cx + size * 0.66f, cyOff + size * 0.36f), 8, 8, cloudPaint);
        }

        if (isRain)
        {
            using var dropPaint = new SKPaint
            {
                IsAntialias = true,
                Color = new SKColor(0, 210, 255),
                StrokeWidth = 3f,
                StrokeCap = SKStrokeCap.Round
            };
            for (int i = -1; i <= 1; i++)
            {
                float dx = cx + i * 11;
                c.DrawLine(dx, cy + 12, dx - 4, cy + 24, dropPaint);
            }
        }
        else if (isSnow)
        {
            using var snowPaint = new SKPaint { IsAntialias = true, Color = SKColors.White };
            for (int i = -1; i <= 1; i++)
                c.DrawCircle(cx + i * 11, cy + 17 + (i == 0 ? 4 : 0), 3.4f, snowPaint);
        }
        else if (isStorm)
        {
            using var boltPath = new SKPath();
            boltPath.MoveTo(cx + 2, cy + 6);
            boltPath.LineTo(cx - 7, cy + 18);
            boltPath.LineTo(cx + 1, cy + 18);
            boltPath.LineTo(cx - 4, cy + 30);
            boltPath.LineTo(cx + 10, cy + 15);
            boltPath.LineTo(cx + 1, cy + 15);
            boltPath.Close();
            using var boltPaint = new SKPaint { IsAntialias = true, Color = new SKColor(255, 220, 0) };
            c.DrawPath(boltPath, boltPaint);
        }
    }
    #endregion

    #region 5. Custom Studio (Image / Animated GIF + High-Contrast Widgets)
    private void RenderCustomStudio(
        SKCanvas c, int w, int h, ThemePalette t, AppSettings settings,
        HardwareSnapshot hw, MediaSnapshot media, WeatherSnapshot weather, GifPlayer gifPlayer)
    {
        var mediaFrame = gifPlayer.GetCurrentFrame();
        if (mediaFrame != null)
        {
            c.Clear(SKColors.Black);
            DrawImageFit(c, mediaFrame, new SKRect(0, 0, w, h), settings.CustomMediaFit);

            if (settings.CustomOverlayDim > 0)
            {
                byte alpha = (byte)Math.Clamp(settings.CustomOverlayDim * 255 / 100, 0, 235);
                using var dim = new SKPaint { Color = new SKColor(0, 0, 0, alpha) };
                c.DrawRect(0, 0, w, h, dim);
            }
        }
        else
        {
            c.Clear(t.Background);
            using var topBar = new SKPaint { Color = t.AccentPrimary };
            c.DrawRect(0, 0, w, 4, topBar);
        }

        var now = DateTime.Now;
        foreach (var widget in settings.CustomWidgets)
        {
            if (!widget.Enabled) continue;

            float x = Math.Clamp(widget.X, 0f, 0.90f) * w;
            float y = Math.Clamp(widget.Y, 0f, 0.90f) * h;
            float sc = Math.Clamp(widget.Scale, 0.6f, 2.0f);

            switch (widget.Id)
            {
                case "clock":
                    DrawWidgetChip(c, x, y, 174 * sc, 58 * sc, settings.CustomShowGlassCard, t, (canvas, rect) =>
                    {
                        DrawText(canvas, now.ToString("HH:mm"), rect.Left + 10, rect.Bottom - 11, 40 * sc, t.TextPrimary, _fontMono);
                        DrawText(canvas, now.ToString("ss"), rect.Right - 30 * sc, rect.Bottom - 14, 17 * sc, t.AccentPrimary, _fontMono);
                    });
                    break;

                case "date":
                    DrawWidgetChip(c, x, y, 185 * sc, 32 * sc, settings.CustomShowGlassCard, t, (canvas, rect) =>
                    {
                        string d = now.ToString("ddd d. MMM", CzechCulture);
                        DrawText(canvas, d.ToUpperInvariant(), rect.Left + 10, rect.Bottom - 9, 14.5f * sc, t.TextSecondary, _fontBold);
                    });
                    break;

                case "cpu":
                    DrawWidgetChip(c, x, y, 138 * sc, 68 * sc, settings.CustomShowGlassCard, t, (canvas, rect) =>
                    {
                        DrawText(canvas, "CPU", rect.Left + 10, rect.Top + 19 * sc, 13 * sc, t.AccentPrimary, _fontBold);
                        DrawText(canvas, $"{hw.CpuLoad:F0}%", rect.Left + 10, rect.Bottom - 11 * sc, 26 * sc, t.TextPrimary, _fontMono);
                        string ct = hw.CpuTemp.HasValue ? $"{hw.CpuTemp.Value:F0}°C" : "—°C";
                        DrawTextRight(canvas, ct, rect.Right - 10, rect.Bottom - 13 * sc, 14.5f * sc,
                            hw.CpuTemp.HasValue ? GetTempColor(hw.CpuTemp.Value, t) : t.TextSecondary, _fontMono);
                    });
                    break;

                case "gpu":
                    DrawWidgetChip(c, x, y, 138 * sc, 68 * sc, settings.CustomShowGlassCard, t, (canvas, rect) =>
                    {
                        DrawText(canvas, "GPU", rect.Left + 10, rect.Top + 19 * sc, 13 * sc, t.AccentSecondary, _fontBold);
                        DrawText(canvas, $"{hw.GpuLoad:F0}%", rect.Left + 10, rect.Bottom - 11 * sc, 26 * sc, t.TextPrimary, _fontMono);
                        string gt = hw.GpuTemp.HasValue ? $"{hw.GpuTemp.Value:F0}°C" : "—°C";
                        DrawTextRight(canvas, gt, rect.Right - 10, rect.Bottom - 13 * sc, 14.5f * sc,
                            hw.GpuTemp.HasValue ? GetTempColor(hw.GpuTemp.Value, t) : t.TextSecondary, _fontMono);
                    });
                    break;

                case "ram":
                    DrawWidgetChip(c, x, y, 138 * sc, 68 * sc, settings.CustomShowGlassCard, t, (canvas, rect) =>
                    {
                        DrawText(canvas, "RAM", rect.Left + 10, rect.Top + 19 * sc, 13 * sc, t.Good, _fontBold);
                        DrawText(canvas, $"{hw.RamLoad:F0}%", rect.Left + 10, rect.Bottom - 11 * sc, 26 * sc, t.TextPrimary, _fontMono);
                        DrawTextRight(canvas, $"{hw.RamUsedGb:F1}G", rect.Right - 10, rect.Bottom - 13 * sc, 13.5f * sc, t.TextSecondary, _fontMono);
                    });
                    break;

                case "vram":
                    DrawWidgetChip(c, x, y, 148 * sc, 68 * sc, settings.CustomShowGlassCard, t, (canvas, rect) =>
                    {
                        DrawText(canvas, "VRAM", rect.Left + 10, rect.Top + 19 * sc, 13 * sc, t.AccentSecondary, _fontBold);
                        string used = hw.GpuVramUsedGb.HasValue ? $"{hw.GpuVramUsedGb.Value:F1}" : "—";
                        string tot = hw.GpuVramTotalGb.HasValue ? $"/{hw.GpuVramTotalGb.Value:F0}G" : " GB";
                        DrawText(canvas, used, rect.Left + 10, rect.Bottom - 11 * sc, 26 * sc, t.TextPrimary, _fontMono);
                        DrawTextRight(canvas, tot, rect.Right - 10, rect.Bottom - 13 * sc, 14f * sc, t.TextSecondary, _fontMono);
                    });
                    break;

                case "weather":
                    DrawWidgetChip(c, x, y, 144 * sc, 58 * sc, settings.CustomShowGlassCard, t, (canvas, rect) =>
                    {
                        string temp = weather.IsLoaded ? $"{weather.TemperatureC:F0}°C" : "—°C";
                        DrawText(canvas, temp, rect.Left + 10, rect.Top + 30 * sc, 24 * sc, t.TextPrimary, _fontMono);
                        DrawText(canvas, Truncate(weather.IsLoaded ? weather.ConditionCzech : weather.City, 15),
                            rect.Left + 10, rect.Bottom - 9 * sc, 12.5f * sc, t.AccentPrimary, _fontBold);
                    });
                    break;

                case "media":
                    if (media.HasSession)
                    {
                        DrawWidgetChip(c, x, y, Math.Min(w - x - 10, 280 * sc), 54 * sc, settings.CustomShowGlassCard, t, (canvas, rect) =>
                        {
                            string icon = media.IsPlaying ? "▶ " : "❚❚ ";
                            DrawText(canvas, Truncate(icon + media.Title, 24), rect.Left + 10, rect.Top + 23 * sc, 14.5f * sc, t.TextPrimary, _fontBold);
                            DrawText(canvas, Truncate(media.Artist, 28), rect.Left + 10, rect.Bottom - 9 * sc, 12.5f * sc, t.AccentPrimary, _fontBold);
                        });
                    }
                    break;
            }
        }
    }

    private static void DrawWidgetChip(
        SKCanvas c, float x, float y, float w, float h, bool glass, ThemePalette t,
        Action<SKCanvas, SKRect> drawContent)
    {
        var rect = new SKRect(x, y, x + w, y + h);
        if (glass)
        {
            using var bg = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 210) };
            c.DrawRoundRect(rect, 12, 12, bg);
            using var border = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f,
                Color = SKColors.White.WithAlpha(75)
            };
            c.DrawRoundRect(rect, 12, 12, border);
        }
        drawContent(c, rect);
    }
    #endregion

    #region 6. Extreme Simple Clock (Minimal Clock + Custom Image / GIF Background)
    private void RenderMinimalClock(
        SKCanvas c, int w, int h, bool landscape, ThemePalette t, AppSettings settings, GifPlayer? clockGif)
    {
        var bgFrame = clockGif?.GetCurrentFrame();
        if (bgFrame != null)
        {
            c.Clear(SKColors.Black);
            DrawImageFit(c, bgFrame, new SKRect(0, 0, w, h), settings.ClockBgFit);

            if (settings.ClockBgDim > 0)
            {
                byte alpha = (byte)Math.Clamp(settings.ClockBgDim * 255 / 100, 0, 235);
                using var dim = new SKPaint { Color = new SKColor(0, 0, 0, alpha) };
                c.DrawRect(0, 0, w, h, dim);
            }
        }
        else
        {
            c.Clear(SKColors.Black);
        }

        var now = DateTime.Now;
        var tf = settings.ClockFontStyle switch
        {
            ClockFontStyle.CleanBold => _fontBold,
            ClockFontStyle.UltraLight => _fontLight,
            _ => _fontMono
        };

        string hm = now.ToString("HH:mm");
        string sec = now.ToString(":ss");
        string dayName = CzechCulture.DateTimeFormat.GetDayName(now.DayOfWeek);
        dayName = char.ToUpper(dayName[0], CzechCulture) + dayName[1..];
        string dateLine = $"{dayName}  •  {now.ToString("d. MMMM", CzechCulture)}";

        float mainSize = landscape ? (settings.ClockShowSeconds ? 108f : 132f) : (settings.ClockShowSeconds ? 82f : 98f);
        float secSize = landscape ? 44f : 34f;
        float dateSize = landscape ? 21f : 18f;

        using var measureMain = new SKPaint { TextSize = mainSize, Typeface = tf };
        using var measureSec = new SKPaint { TextSize = secSize, Typeface = tf };
        float mainW = measureMain.MeasureText(hm);
        float secW = settings.ClockShowSeconds ? measureSec.MeasureText(sec) + 6f : 0f;
        float totalW = mainW + secW;

        float baseX, baseY;
        switch (settings.ClockAlignment)
        {
            case ClockAlignment.BottomLeft:
                baseX = 22f;
                baseY = h - (settings.ClockShowDate ? 56f : 28f);
                break;

            case ClockAlignment.TopLeft:
                baseX = 22f;
                baseY = mainSize * 0.92f + 16f;
                break;

            default: // Center
                baseX = (w - totalW) / 2f;
                baseY = h / 2f + mainSize * 0.28f - (settings.ClockShowDate ? 12f : 0f);
                break;
        }

        if (settings.ClockTextShadow)
        {
            var shadowCol = new SKColor(0, 0, 0, 200);
            DrawText(c, hm, baseX + 3, baseY + 4, mainSize, shadowCol, tf);
            if (settings.ClockShowSeconds)
                DrawText(c, sec, baseX + mainW + 6 + 2, baseY - 2 + 3, secSize, shadowCol, tf);
        }

        DrawText(c, hm, baseX, baseY, mainSize, t.TextPrimary, tf);
        if (settings.ClockShowSeconds)
            DrawText(c, sec, baseX + mainW + 6, baseY - 2, secSize, t.AccentPrimary, tf);

        if (settings.ClockShowDate)
        {
            float dateY = baseY + (landscape ? 38f : 34f);
            if (settings.ClockAlignment == ClockAlignment.Center)
            {
                if (settings.ClockTextShadow)
                    DrawTextCentered(c, dateLine, w / 2f + 2, dateY + 2, dateSize, new SKColor(0, 0, 0, 200), _fontBold);
                DrawTextCentered(c, dateLine, w / 2f, dateY, dateSize, t.TextSecondary, _fontBold);
            }
            else
            {
                if (settings.ClockTextShadow)
                    DrawText(c, dateLine, baseX + 4, dateY + 2, dateSize, new SKColor(0, 0, 0, 200), _fontBold);
                DrawText(c, dateLine, baseX + 2, dateY, dateSize, t.TextSecondary, _fontBold);
            }
        }
    }
    #endregion

    #region 7. Gaming HUD (Bold Instant-Glance Cockpit with Prominent VRAM)
    private void RenderGamingHud(SKCanvas c, int w, int h, bool landscape, ThemePalette t, HardwareSnapshot hw)
    {
        c.Clear(t.Background);
        DrawTopHeader(c, w, t, "GAMING HUD", DateTime.Now.ToString("HH:mm:ss"));

        const float pad = 10;
        const float topY = 42;

        float vramUsed = hw.GpuVramUsedGb ?? 0f;
        float vramTotal = hw.GpuVramTotalGb ?? 0f;
        float vramPct = vramTotal > 0.1f ? Math.Clamp(vramUsed / vramTotal * 100f, 0f, 100f) : 0f;
        string vramCapLabel = vramTotal > 0.1f ? $"{vramTotal:F0} GB DEDICATED" : "DEDICATED";
        string vramFoot = vramTotal > 0.1f ? $"z {vramTotal:F1} GB" : "";
        string vramRatioStr = vramTotal > 0.1f ? $"{vramUsed:F1} / {vramTotal:F0}G" : $"{vramUsed:F1}G";

        if (landscape)
        {
            float colW = (w - pad * 3) / 2f;
            float rowH = (h - topY - pad * 2 - 8) / 2f;

            var r1 = new SKRect(pad, topY, pad + colW, topY + rowH);
            var r2 = new SKRect(pad * 2 + colW, topY, w - pad, topY + rowH);
            var r3 = new SKRect(pad, topY + rowH + 8, pad + colW, h - pad);
            var r4 = new SKRect(pad * 2 + colW, topY + rowH + 8, w - pad, h - pad);

            DrawHudTile(c, r1, t, "CPU", hw.CpuName, $"{hw.CpuLoad:F0}%",
                hw.CpuTemp.HasValue ? $"{hw.CpuTemp.Value:F0}°C" : "—°C",
                hw.CpuTemp.HasValue ? GetTempColor(hw.CpuTemp.Value, t) : t.TextSecondary,
                hw.CpuLoad / 100f, t.AccentPrimary,
                hw.CpuClockMhz.HasValue ? $"{hw.CpuClockMhz.Value / 1000f:F2} GHz" : "");

            DrawHudTile(c, r2, t, "GPU", hw.GpuName, $"{hw.GpuLoad:F0}%",
                hw.GpuTemp.HasValue ? $"{hw.GpuTemp.Value:F0}°C" : "—°C",
                hw.GpuTemp.HasValue ? GetTempColor(hw.GpuTemp.Value, t) : t.TextSecondary,
                hw.GpuLoad / 100f, t.AccentSecondary,
                hw.GpuPowerW.HasValue ? $"{hw.GpuPowerW.Value:F0} W" : "");

            DrawHudTile(c, r3, t, "VRAM", vramCapLabel, $"{vramUsed:F1}G",
                vramTotal > 0.1f ? $"{vramPct:F0}%" : "—%",
                vramPct >= 88f ? t.Danger : (vramPct >= 72f ? t.Warn : t.AccentSecondary),
                vramPct / 100f, t.AccentSecondary,
                vramFoot);

            DrawHudTile(c, r4, t, "RAM", $"{hw.RamTotalGb:F0} GB SYSTEM", $"{hw.RamUsedGb:F1}G",
                $"{hw.RamLoad:F0}%", hw.RamLoad >= 85f ? t.Warn : t.Good,
                hw.RamLoad / 100f, t.Good,
                $"↓{FormatSpeed(hw.NetDownKbps)} ↑{FormatSpeed(hw.NetUpKbps)}");
        }
        else
        {
            float rowH = (h - topY - pad - 24) / 4f;
            var r1 = new SKRect(pad, topY, w - pad, topY + rowH);
            var r2 = new SKRect(pad, r1.Bottom + 8, w - pad, r1.Bottom + 8 + rowH);
            var r3 = new SKRect(pad, r2.Bottom + 8, w - pad, r2.Bottom + 8 + rowH);
            var r4 = new SKRect(pad, r3.Bottom + 8, w - pad, h - pad);

            DrawHudTile(c, r1, t, "CPU", hw.CpuName, $"{hw.CpuLoad:F0}%",
                hw.CpuTemp.HasValue ? $"{hw.CpuTemp.Value:F0}°C" : "—°C",
                hw.CpuTemp.HasValue ? GetTempColor(hw.CpuTemp.Value, t) : t.TextSecondary,
                hw.CpuLoad / 100f, t.AccentPrimary, "");

            DrawHudTile(c, r2, t, "GPU", hw.GpuName, $"{hw.GpuLoad:F0}%",
                hw.GpuTemp.HasValue ? $"{hw.GpuTemp.Value:F0}°C" : "—°C",
                hw.GpuTemp.HasValue ? GetTempColor(hw.GpuTemp.Value, t) : t.TextSecondary,
                hw.GpuLoad / 100f, t.AccentSecondary, "");

            DrawHudTile(c, r3, t, "VRAM", vramTotal > 0.1f ? $"{vramTotal:F0} GB" : "GPU", vramRatioStr,
                vramTotal > 0.1f ? $"{vramPct:F0}%" : "—%", vramPct >= 88f ? t.Danger : t.AccentSecondary,
                vramPct / 100f, t.AccentSecondary, "");

            DrawHudTile(c, r4, t, "RAM", $"{hw.RamTotalGb:F0} GB", $"{hw.RamUsedGb:F1}G",
                $"{hw.RamLoad:F0}%", t.Good,
                hw.RamLoad / 100f, t.Good, "");
        }
    }

    private void DrawHudTile(
        SKCanvas c, SKRect r, ThemePalette t,
        string label, string subtitle, string bigLeft, string bigRight, SKColor rightColor,
        float ratio, SKColor barColor, string footerRight)
    {
        DrawCard(c, r, t, barColor);
        DrawText(c, label, r.Left + 12, r.Top + 24, 15, barColor, _fontBold);
        DrawTextRight(c, Truncate(subtitle, 16), r.Right - 12, r.Top + 23, 11.5f, t.TextSecondary, _fontBold);

        float valY = r.Top + (r.Height > 110 ? 74 : 62);
        DrawText(c, bigLeft, r.Left + 12, valY, r.Height > 110 ? 34 : 28, t.TextPrimary, _fontMono);
        DrawTextRight(c, bigRight, r.Right - 12, valY - 2, r.Height > 110 ? 24 : 21, rightColor, _fontMono);

        // Bold bottom progress bar
        float barTop = r.Bottom - (string.IsNullOrEmpty(footerRight) ? 20 : 30);
        var barBg = new SKRect(r.Left + 12, barTop, r.Right - 12, barTop + 10);
        using (var bg = new SKPaint { IsAntialias = true, Color = t.SurfaceBorder })
            c.DrawRoundRect(barBg, 5, 5, bg);

        float fw = Math.Clamp(ratio, 0f, 1f) * barBg.Width;
        if (fw > 2)
        {
            using var fg = new SKPaint { IsAntialias = true, Color = barColor };
            c.DrawRoundRect(new SKRect(barBg.Left, barBg.Top, barBg.Left + fw, barBg.Bottom), 5, 5, fg);
        }

        if (!string.IsNullOrEmpty(footerRight))
            DrawTextRight(c, footerRight, r.Right - 12, r.Bottom - 7, 11f, t.TextSecondary, _fontMono);
    }
    #endregion

    #region Drawing Helpers
    private void DrawTopHeader(SKCanvas c, int w, ThemePalette t, string title, string rightText)
    {
        using var dot = new SKPaint { IsAntialias = true, Color = t.AccentPrimary };
        c.DrawCircle(18, 20, 5.5f, dot);
        DrawText(c, title, 31, 26, 15, t.TextPrimary, _fontBold);
        DrawTextRight(c, rightText, w - 12, 26, 15.5f, t.TextPrimary, _fontMono);

        using var line = new SKPaint { Color = t.SurfaceBorder, StrokeWidth = 1.5f };
        c.DrawLine(10, 35, w - 10, 35, line);
    }

    private static void DrawCard(SKCanvas c, SKRect r, ThemePalette t, SKColor? topAccent = null)
    {
        using var bg = new SKPaint { IsAntialias = true, Color = t.Surface };
        c.DrawRoundRect(r, 12, 12, bg);

        if (topAccent.HasValue)
        {
            c.Save();
            using var clip = new SKPath();
            clip.AddRoundRect(r, 12, 12);
            c.ClipPath(clip, SKClipOperation.Intersect, true);
            using var accentPaint = new SKPaint { Color = topAccent.Value };
            c.DrawRect(r.Left, r.Top, r.Width, 3.5f, accentPaint);
            c.Restore();
        }

        using var border = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            Color = t.SurfaceBorder
        };
        c.DrawRoundRect(r, 12, 12, border);
    }

    private void DrawPill(SKCanvas c, float x, float y, float w, float h, SKColor bg, SKColor fg, string text, float fontSize, SKColor? borderColor = null)
    {
        var r = new SKRect(x, y, x + w, y + h);
        using (var p = new SKPaint { IsAntialias = true, Color = bg })
            c.DrawRoundRect(r, h / 2f, h / 2f, p);

        if (borderColor.HasValue)
        {
            using var bp = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.2f,
                Color = borderColor.Value
            };
            c.DrawRoundRect(r, h / 2f, h / 2f, bp);
        }

        DrawTextCentered(c, text, r.MidX, r.MidY + fontSize * 0.36f, fontSize, fg, _fontBold);
    }

    private static void DrawGridLines(SKCanvas c, SKRect r, SKColor color)
    {
        using var p = new SKPaint
        {
            Color = color.WithAlpha(150),
            StrokeWidth = 1,
            PathEffect = SKPathEffect.CreateDash([4, 4], 0)
        };
        for (int i = 1; i <= 2; i++)
        {
            float y = r.Top + r.Height * (i / 3f);
            c.DrawLine(r.Left, y, r.Right, y, p);
        }
    }

    private static void DrawSparkline(SKCanvas c, SKRect r, float[] values, float maxVal, SKColor color, byte fillAlpha = 55, float strokeWidth = 2.5f)
    {
        if (values.Length < 2) return;

        using var linePath = new SKPath();
        using var fillPath = new SKPath();
        float stepX = r.Width / (values.Length - 1);

        for (int i = 0; i < values.Length; i++)
        {
            float x = r.Left + i * stepX;
            float norm = Math.Clamp(values[i] / maxVal, 0f, 1f);
            float y = r.Bottom - norm * r.Height;

            if (i == 0)
            {
                linePath.MoveTo(x, y);
                fillPath.MoveTo(x, r.Bottom);
                fillPath.LineTo(x, y);
            }
            else
            {
                linePath.LineTo(x, y);
                fillPath.LineTo(x, y);
            }
        }

        fillPath.LineTo(r.Right, r.Bottom);
        fillPath.Close();

        using (var fillPaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
            Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, r.Top), new SKPoint(0, r.Bottom),
                new[] { color.WithAlpha(fillAlpha), color.WithAlpha(0) },
                SKShaderTileMode.Clamp)
        })
        {
            c.DrawPath(fillPath, fillPaint);
        }

        using var linePaint = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = strokeWidth,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeCap = SKStrokeCap.Round,
            Color = color
        };
        c.DrawPath(linePath, linePaint);
    }

    private static void DrawImageFit(SKCanvas c, SKBitmap bmp, SKRect dest, MediaFitMode fit)
    {
        float srcAspect = bmp.Width / (float)Math.Max(1, bmp.Height);
        float dstAspect = dest.Width / Math.Max(1f, dest.Height);

        SKRect target;
        if (fit == MediaFitMode.Cover)
        {
            if (srcAspect > dstAspect)
            {
                float newW = dest.Height * srcAspect;
                float dx = (dest.Width - newW) / 2f;
                target = new SKRect(dest.Left + dx, dest.Top, dest.Left + dx + newW, dest.Bottom);
            }
            else
            {
                float newH = dest.Width / srcAspect;
                float dy = (dest.Height - newH) / 2f;
                target = new SKRect(dest.Left, dest.Top + dy, dest.Right, dest.Top + dy + newH);
            }
        }
        else
        {
            if (srcAspect > dstAspect)
            {
                float newH = dest.Width / srcAspect;
                float dy = (dest.Height - newH) / 2f;
                target = new SKRect(dest.Left, dest.Top + dy, dest.Right, dest.Top + dy + newH);
            }
            else
            {
                float newW = dest.Height * srcAspect;
                float dx = (dest.Width - newW) / 2f;
                target = new SKRect(dest.Left + dx, dest.Top, dest.Left + dx + newW, dest.Bottom);
            }
        }

        c.Save();
        c.ClipRect(dest);
        using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.Medium };
        c.DrawBitmap(bmp, target, paint);
        c.Restore();
    }

    private static void DrawMusicPlaceholder(SKCanvas c, float cx, float cy, float size, SKColor color)
    {
        using var p = new SKPaint
        {
            IsAntialias = true,
            Color = color,
            StrokeWidth = 4f,
            StrokeCap = SKStrokeCap.Round,
            Style = SKPaintStyle.Stroke
        };
        c.DrawLine(cx - size * 0.2f, cy + size * 0.35f, cx - size * 0.2f, cy - size * 0.45f, p);
        c.DrawLine(cx + size * 0.35f, cy + size * 0.22f, cx + size * 0.35f, cy - size * 0.55f, p);
        c.DrawLine(cx - size * 0.2f, cy - size * 0.45f, cx + size * 0.35f, cy - size * 0.55f, p);

        using var fill = new SKPaint { IsAntialias = true, Color = color };
        c.DrawCircle(cx - size * 0.32f, cy + size * 0.38f, size * 0.18f, fill);
        c.DrawCircle(cx + size * 0.22f, cy + size * 0.26f, size * 0.18f, fill);
    }

    private static void DrawText(SKCanvas c, string text, float x, float y, float size, SKColor color, SKTypeface tf)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            SubpixelText = true,
            LcdRenderText = false,
            Color = color,
            TextSize = size,
            Typeface = tf
        };
        c.DrawText(text, x, y, paint);
    }

    private static void DrawTextCentered(SKCanvas c, string text, float cx, float y, float size, SKColor color, SKTypeface tf)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            SubpixelText = true,
            Color = color,
            TextSize = size,
            Typeface = tf,
            TextAlign = SKTextAlign.Center
        };
        c.DrawText(text, cx, y, paint);
    }

    private static void DrawTextRight(SKCanvas c, string text, float rx, float y, float size, SKColor color, SKTypeface tf)
    {
        using var paint = new SKPaint
        {
            IsAntialias = true,
            SubpixelText = true,
            Color = color,
            TextSize = size,
            Typeface = tf,
            TextAlign = SKTextAlign.Right
        };
        c.DrawText(text, rx, y, paint);
    }

    private static void DrawWrappedText(SKCanvas c, string text, float x, float y, float maxWidth, float size, int maxLines, SKColor color, SKTypeface tf)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        using var paint = new SKPaint
        {
            IsAntialias = true,
            SubpixelText = true,
            Color = color,
            TextSize = size,
            Typeface = tf
        };

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>();
        string current = string.Empty;

        foreach (var word in words)
        {
            string candidate = string.IsNullOrEmpty(current) ? word : $"{current} {word}";
            if (paint.MeasureText(candidate) <= maxWidth)
            {
                current = candidate;
            }
            else
            {
                if (!string.IsNullOrEmpty(current))
                    lines.Add(current);
                current = word;
                if (lines.Count >= maxLines - 1) break;
            }
        }

        if (!string.IsNullOrEmpty(current) && lines.Count < maxLines)
            lines.Add(current);

        float lineHeight = size * 1.24f;
        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            if (i == maxLines - 1 && paint.MeasureText(line) > maxWidth)
                line = TruncateByWidth(line, maxWidth, size, tf);
            c.DrawText(line, x, y + i * lineHeight, paint);
        }
    }

    private static string TruncateByWidth(string text, float maxWidth, float size, SKTypeface tf)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        using var paint = new SKPaint { TextSize = size, Typeface = tf };
        if (paint.MeasureText(text) <= maxWidth) return text;
        int len = text.Length;
        while (len > 1 && paint.MeasureText(text[..len] + "…") > maxWidth)
            len--;
        return text[..len] + "…";
    }

    private static string Truncate(string text, int maxChars) =>
        text.Length <= maxChars ? text : text[..(maxChars - 1)] + "…";

    private static SKColor GetTempColor(float tempC, ThemePalette t) => tempC switch
    {
        >= 82f => t.Danger,
        >= 68f => t.Warn,
        _ => t.Good
    };

    private static SKColor LerpColor(SKColor a, SKColor b, float t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t),
        (byte)(a.Green + (b.Green - a.Green) * t),
        (byte)(a.Blue + (b.Blue - a.Blue) * t),
        (byte)(a.Alpha + (b.Alpha - a.Alpha) * t));

    private static string FormatSpeed(float kbps) => kbps switch
    {
        >= 1024f => $"{kbps / 1024f:F1}M",
        >= 10f => $"{kbps:F0}K",
        _ => $"{kbps:F1}K"
    };

    private static string FormatDuration(TimeSpan ts) =>
        ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
    #endregion

    public void Dispose()
    {
        _cachedArtBitmap?.Dispose();
        _cachedBlurredArt?.Dispose();
        _fontRegular.Dispose();
        _fontLight.Dispose();
        _fontBold.Dispose();
        _fontMono.Dispose();
    }
}
