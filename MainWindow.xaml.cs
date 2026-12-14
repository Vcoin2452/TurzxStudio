using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TurzxStudio.Hardware;
using TurzxStudio.Models;
using TurzxStudio.Services;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace TurzxStudio;

public partial class MainWindow : Window
{
    private const int HotkeyIdNextScreen = 9001;
    private const uint ModControl = 0x0002;
    private const uint ModAlt = 0x0001;
    private const uint VkRight = 0x27;
    private const int WmHotkey = 0x0312;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly DisplayController _controller = new();
    private WinForms.NotifyIcon? _trayIcon;
    private WriteableBitmap? _previewBitmap;
    private bool _suppressUiEvents = true;
    private bool _allowExit;

    public bool ShouldStartMinimized => _controller.Settings.StartMinimized;

    public MainWindow(bool startedMinimizedArg, bool forceShow = false)
    {
        InitializeComponent();

        InitializeTrayIcon();
        BuildScreenModeCards();
        BuildThemeSwatches();
        BuildAccentPicker();
        BuildWidgetEditor();
        LoadSettingsIntoUi();

        if (!_controller.Hardware.IsRunningAsAdmin)
            BtnElevateAdmin.Visibility = Visibility.Visible;

        _controller.StatusChanged += OnStatusChanged;
        _controller.FrameUpdated += OnFrameUpdated;
        _controller.ActiveScreenChanged += mode => Dispatcher.BeginInvoke(() => HighlightActiveMode(mode));

        _suppressUiEvents = false;
        _controller.Start();
        UpdateConnectionUi("Připojuji displej…");
        _ = Task.Run(() =>
        {
            var ports = TurzxRevADriver.EnumeratePorts();
            Dispatcher.BeginInvoke(() => PopulatePortsFromList(ports));
        });

        if (!forceShow && (startedMinimizedArg || ShouldStartMinimized))
        {
            ShowInTaskbar = false;
            Hide();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var helper = new WindowInteropHelper(this);
        RegisterHotKey(helper.Handle, HotkeyIdNextScreen, ModControl | ModAlt, VkRight);
        HwndSource.FromHwnd(helper.Handle)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyIdNextScreen)
        {
            _controller.NextScreen();
            handled = true;
        }
        return IntPtr.Zero;
    }

    #region System Tray
    private void InitializeTrayIcon()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Otevřít Turzx Studio", null, (_, _) => RestoreFromTray());
        menu.Items.Add(new WinForms.ToolStripSeparator());

        var screenMenu = new WinForms.ToolStripMenuItem("Přepnout obrazovku");
        screenMenu.DropDownItems.Add("Systém (Přehled)", null, (_, _) => _controller.SetScreen(ScreenMode.SystemDashboard));
        screenMenu.DropDownItems.Add("Detail HW & Grafy", null, (_, _) => _controller.SetScreen(ScreenMode.PerformanceDetail));
        screenMenu.DropDownItems.Add("Herní HUD", null, (_, _) => _controller.SetScreen(ScreenMode.GamingHud));
        screenMenu.DropDownItems.Add("Právě hraje (Hudba)", null, (_, _) => _controller.SetScreen(ScreenMode.NowPlaying));
        screenMenu.DropDownItems.Add("Hodiny & Počasí", null, (_, _) => _controller.SetScreen(ScreenMode.ClockWeather));
        screenMenu.DropDownItems.Add("Extreme Simple Hodiny", null, (_, _) => _controller.SetScreen(ScreenMode.MinimalClock));
        screenMenu.DropDownItems.Add("Vlastní motiv / GIF", null, (_, _) => _controller.SetScreen(ScreenMode.CustomStudio));
        menu.Items.Add(screenMenu);

        var brightMenu = new WinForms.ToolStripMenuItem("Jas displeje");
        foreach (int b in new[] { 15, 35, 50, 75, 100 })
        {
            int val = b;
            brightMenu.DropDownItems.Add($"{val}%", null, (_, _) => Dispatcher.Invoke(() =>
            {
                SliderBrightness.Value = val;
            }));
        }
        menu.Items.Add(brightMenu);

        menu.Items.Add("Zapnout / Vypnout displej", null, (_, _) => Dispatcher.Invoke(TogglePower));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Ukončit Turzx Studio", null, (_, _) => ExitApplication());

        _trayIcon = new WinForms.NotifyIcon
        {
            Text = "Turzx Studio (3.5\" Smart Screen)",
            Icon = CreateAppIcon(),
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
    }

    private static Drawing.Icon CreateAppIcon()
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            using var bg = new Drawing.SolidBrush(Drawing.Color.FromArgb(14, 22, 38));
            using var border = new Drawing.Pen(Drawing.Color.FromArgb(0, 240, 255), 2.5f);
            g.FillRectangle(bg, 3, 5, 26, 20);
            g.DrawRectangle(border, 3, 5, 26, 20);
            using var bar1 = new Drawing.SolidBrush(Drawing.Color.FromArgb(0, 240, 255));
            using var bar2 = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 46, 147));
            g.FillRectangle(bar1, 7, 14, 5, 8);
            g.FillRectangle(bar2, 14, 10, 5, 12);
            g.FillRectangle(bar1, 21, 12, 4, 10);
            g.FillRectangle(bar1, 11, 27, 10, 2);
        }
        IntPtr hIcon = bmp.GetHicon();
        return Drawing.Icon.FromHandle(hIcon);
    }

    private void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _allowExit = true;
        Close();
    }
    #endregion

    #region Live Preview & Telemetry Updates
    private void OnStatusChanged(string message)
    {
        Dispatcher.BeginInvoke(() => UpdateConnectionUi(message));
    }

    private void UpdateConnectionUi(string message)
    {
        bool connected = _controller.Driver.IsConnected;
        TxtConnectionStatus.Text = message;
        StatusDot.Fill = new SolidColorBrush(connected
            ? System.Windows.Media.Color.FromRgb(16, 185, 129)
            : System.Windows.Media.Color.FromRgb(239, 68, 68));
        BtnConnectToggle.Content = connected ? "Odpojit" : "Připojit";
    }

    private void OnFrameUpdated(FrameUpdateEventArgs args)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible)
            {
                if (_previewBitmap == null || _previewBitmap.PixelWidth != args.Width || _previewBitmap.PixelHeight != args.Height)
                {
                    _previewBitmap = new WriteableBitmap(args.Width, args.Height, 96, 96, PixelFormats.Bgra32, null);
                    ImgPreview.Source = _previewBitmap;
                }

                _previewBitmap.WritePixels(
                    new Int32Rect(0, 0, args.Width, args.Height),
                    args.BgraPixels,
                    args.Width * 4,
                    0);

                string kb = args.Stats.BytesSent > 0
                    ? $"{args.Stats.BytesSent / 1024.0:F1} KB ({args.Stats.DirtyRects}z) • {args.Stats.DurationMs:F0} ms"
                    : "beze změny (0 B)";
                TxtTransferStats.Text = $"{args.Width}×{args.Height} • {kb}";

                string cpuT = args.Hardware.CpuTemp.HasValue ? $" {args.Hardware.CpuTemp.Value:F0}°C" : "";
                string gpuT = args.Hardware.GpuTemp.HasValue ? $" {args.Hardware.GpuTemp.Value:F0}°C" : "";
                string vram = args.Hardware.GpuVramUsedGb.HasValue && args.Hardware.GpuVramTotalGb.HasValue
                    ? $" • VRAM {args.Hardware.GpuVramUsedGb.Value:F1}/{args.Hardware.GpuVramTotalGb.Value:F0}G"
                    : "";
                TxtHwSummaryMini.Text = $"CPU {args.Hardware.CpuLoad:F0}%{cpuT} • GPU {args.Hardware.GpuLoad:F0}%{gpuT}{vram}";

                TxtNowPlayingMini.Text = args.Media.HasSession
                    ? $"{(args.Media.IsPlaying ? "▶" : "❚❚")} {args.Media.Title} — {args.Media.Artist}"
                    : "Žádná aktivní hudba";

                TxtTempSourceStatus.Text = $"Stav: {args.Hardware.TempSourceLabel}";
                TxtTempSourceStatus.Foreground = new SolidColorBrush(args.Hardware.CpuTemp.HasValue
                    ? System.Windows.Media.Color.FromRgb(16, 230, 118)
                    : System.Windows.Media.Color.FromRgb(251, 191, 36));
            }
        });
    }
    #endregion

    #region Dynamic UI Builders
    private void BuildScreenModeCards()
    {
        PanelScreenCards.Children.Clear();
        var items = new (ScreenMode Mode, string Title, string Desc)[]
        {
            (ScreenMode.SystemDashboard, "Systém (Přehled)", "Budíky CPU & GPU, teploty, VRAM, RAM, disk, síť a živý graf"),
            (ScreenMode.PerformanceDetail, "Detail HW & Grafy", "Velké živé grafy historie CPU/GPU, VRAM, ventilátor a spotřeba"),
            (ScreenMode.GamingHud, "Herní HUD (Kokpit)", "4 obří vysoce kontrastní dlaždice: CPU, GPU, VRAM a RAM"),
            (ScreenMode.NowPlaying, "Právě hraje (Spotify / YouTube)", "Obal alba, živý progress bar hned od 0:00 a animovaný ekvalizér"),
            (ScreenMode.ClockWeather, "Hodiny & Počasí", "Velké digitální hodiny, české datum a živé počasí (Open-Meteo)"),
            (ScreenMode.MinimalClock, "Extreme Simple Hodiny + Pozadí", "Čisté minimalistické hodiny s vlastním obrázkem nebo GIFem na pozadí"),
            (ScreenMode.CustomStudio, "Vlastní motiv / GIF / Widgety", "Vlastní obrázek nebo animovaný GIF + polohovatelné widgety včetně VRAM")
        };

        foreach (var (mode, title, desc) in items)
        {
            var sp = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
            sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, FontSize = 13 });
            sp.Children.Add(new TextBlock { Text = desc, FontSize = 11.2, Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(143, 163, 191)), TextWrapping = TextWrapping.Wrap });

            var btn = new System.Windows.Controls.Button
            {
                Content = sp,
                Tag = mode,
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(12, 8, 12, 8),
                Style = (Style)FindResource("ModernButton")
            };
            btn.Click += (_, _) => _controller.SetScreen(mode);
            PanelScreenCards.Children.Add(btn);
        }
    }

    private void BuildThemeSwatches()
    {
        PanelThemeSwatches.Children.Clear();
        foreach (var preset in ThemePalette.Presets)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var swatches = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            swatches.Children.Add(MakeSwatchDot(preset.BackgroundHex));
            swatches.Children.Add(MakeSwatchDot(preset.AccentPrimaryHex));
            swatches.Children.Add(MakeSwatchDot(preset.AccentSecondaryHex));

            grid.Children.Add(swatches);
            var label = new TextBlock { Text = preset.Name, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, FontSize = 12 };
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);

            var btn = new System.Windows.Controls.Button
            {
                Content = grid,
                Tag = preset.Id,
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
                Margin = new Thickness(3),
                Padding = new Thickness(9, 8, 9, 8),
                Style = (Style)FindResource("ModernButton")
            };
            btn.Click += (_, _) =>
            {
                _controller.Settings.ThemeId = preset.Id;
                _controller.ForceFullRedraw();
                _controller.SaveSettings();
                HighlightActiveTheme(preset.Id);
            };
            PanelThemeSwatches.Children.Add(btn);
        }
    }

    private void BuildAccentPicker()
    {
        PanelAccentPicker.Children.Clear();
        var options = new (string Label, string Hex)[]
        {
            ("Téma", ""),
            ("Cyan", "#00F0FF"),
            ("Červená", "#FF2A4B"),
            ("Zelená", "#00F59B"),
            ("Zlatá", "#FFB300"),
            ("Fialová", "#B366FF"),
            ("Růžová", "#FF2E93"),
            ("Modrá", "#3B82F6"),
            ("Bílá", "#FFFFFF")
        };

        foreach (var (label, hex) in options)
        {
            var sp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(hex))
                sp.Children.Add(MakeSwatchDot(hex));
            sp.Children.Add(new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });

            var btn = new System.Windows.Controls.Button
            {
                Content = sp,
                Tag = hex,
                Margin = new Thickness(0, 0, 5, 5),
                Padding = new Thickness(8, 5, 8, 5),
                Style = (Style)FindResource("ModernButton")
            };
            btn.Click += (_, _) =>
            {
                _controller.Settings.CustomAccentHex = hex;
                _controller.ForceFullRedraw();
                _controller.SaveSettings();
                HighlightActiveAccent(hex);
            };
            PanelAccentPicker.Children.Add(btn);
        }
    }

    private static Border MakeSwatchDot(string hex) => new()
    {
        Width = 12,
        Height = 12,
        CornerRadius = new CornerRadius(6),
        Margin = new Thickness(0, 0, 4, 0),
        Background = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!,
        BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(90, 255, 255, 255)),
        BorderThickness = new Thickness(1)
    };

    private void BuildWidgetEditor()
    {
        PanelWidgetEditor.Children.Clear();
        foreach (var widget in _controller.Settings.CustomWidgets)
        {
            var w = widget;
            var row = new Border
            {
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(18, 25, 38)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 6)
            };

            var stack = new StackPanel();

            var chk = new System.Windows.Controls.CheckBox
            {
                Content = w.Label,
                IsChecked = w.Enabled,
                FontWeight = FontWeights.SemiBold
            };
            chk.Checked += (_, _) => { w.Enabled = true; _controller.SaveSettings(); _controller.ForceFullRedraw(); };
            chk.Unchecked += (_, _) => { w.Enabled = false; _controller.SaveSettings(); _controller.ForceFullRedraw(); };
            stack.Children.Add(chk);

            var sliders = new Grid { Margin = new Thickness(0, 3, 0, 0) };
            for (int i = 0; i < 6; i++)
                sliders.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 0 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });

            var lblX = MakeMiniLabel("X:");
            var slX = new Slider { Minimum = 0, Maximum = 0.85, Value = w.X, Margin = new Thickness(0, 0, 8, 0) };
            slX.ValueChanged += (_, e) => { if (!_suppressUiEvents) { w.X = (float)e.NewValue; _controller.SaveSettings(); } };

            var lblY = MakeMiniLabel("Y:");
            var slY = new Slider { Minimum = 0, Maximum = 0.85, Value = w.Y, Margin = new Thickness(0, 0, 8, 0) };
            slY.ValueChanged += (_, e) => { if (!_suppressUiEvents) { w.Y = (float)e.NewValue; _controller.SaveSettings(); } };

            var lblS = MakeMiniLabel("Vel:");
            var slS = new Slider { Minimum = 0.7, Maximum = 1.6, Value = w.Scale };
            slS.ValueChanged += (_, e) => { if (!_suppressUiEvents) { w.Scale = (float)e.NewValue; _controller.SaveSettings(); } };

            Grid.SetColumn(lblX, 0); Grid.SetColumn(slX, 1);
            Grid.SetColumn(lblY, 2); Grid.SetColumn(slY, 3);
            Grid.SetColumn(lblS, 4); Grid.SetColumn(slS, 5);
            sliders.Children.Add(lblX); sliders.Children.Add(slX);
            sliders.Children.Add(lblY); sliders.Children.Add(slY);
            sliders.Children.Add(lblS); sliders.Children.Add(slS);
            stack.Children.Add(sliders);

            row.Child = stack;
            PanelWidgetEditor.Children.Add(row);
        }
    }

    private static TextBlock MakeMiniLabel(string txt) => new()
    {
        Text = txt,
        Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(143, 163, 191)),
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 4, 0),
        FontSize = 11
    };
    #endregion

    #region Load & Highlight UI State
    private void LoadSettingsIntoUi()
    {
        var s = _controller.Settings;

        SliderBrightness.Value = s.Brightness;
        TxtBrightnessVal.Text = $"{s.Brightness}%";

        ChkAutoCycle.IsChecked = s.AutoCycleEnabled;
        SliderCycleSec.Value = s.AutoCycleSeconds;
        TxtCycleSec.Text = $"{s.AutoCycleSeconds} s";
        ChkCycleSystem.IsChecked = s.CycleScreens.Contains(ScreenMode.SystemDashboard);
        ChkCyclePerf.IsChecked = s.CycleScreens.Contains(ScreenMode.PerformanceDetail);
        ChkCycleHud.IsChecked = s.CycleScreens.Contains(ScreenMode.GamingHud);
        ChkCycleMedia.IsChecked = s.CycleScreens.Contains(ScreenMode.NowPlaying);
        ChkCycleClock.IsChecked = s.CycleScreens.Contains(ScreenMode.ClockWeather);
        ChkCycleSimple.IsChecked = s.CycleScreens.Contains(ScreenMode.MinimalClock);
        ChkCycleCustom.IsChecked = s.CycleScreens.Contains(ScreenMode.CustomStudio);
        ChkAutoMedia.IsChecked = s.SwitchToMediaWhenPlaying;
        SliderMediaPeekSec.Value = Math.Clamp(s.MediaPeekSeconds, 3, 30);
        TxtMediaPeekSec.Text = $"{Math.Clamp(s.MediaPeekSeconds, 3, 30)} s";

        // Simple Clock settings
        TxtClockBgFile.Text = string.IsNullOrWhiteSpace(s.ClockBgPath)
            ? "Čistě černé pozadí (OLED kontrast)"
            : Path.GetFileName(s.ClockBgPath);
        SliderClockDim.Value = s.ClockBgDim;
        TxtClockDimVal.Text = $"{s.ClockBgDim}%";
        ChkClockBgCover.IsChecked = s.ClockBgFit == MediaFitMode.Cover;
        ChkClockSeconds.IsChecked = s.ClockShowSeconds;
        ChkClockDate.IsChecked = s.ClockShowDate;
        ChkClockShadow.IsChecked = s.ClockTextShadow;
        HighlightClockFont(s.ClockFontStyle);
        HighlightClockAlign(s.ClockAlignment);

        TxtWeatherCity.Text = s.WeatherCity;
        TxtCustomMediaFile.Text = string.IsNullOrWhiteSpace(s.CustomMediaPath)
            ? "Nevybrán žádný soubor (používá se téma)"
            : Path.GetFileName(s.CustomMediaPath);
        SliderDim.Value = s.CustomOverlayDim;
        TxtDimVal.Text = $"{s.CustomOverlayDim}%";
        ChkFitCover.IsChecked = s.CustomMediaFit == MediaFitMode.Cover;
        ChkGlassCards.IsChecked = s.CustomShowGlassCard;

        ChkTurnOffOnLock.IsChecked = s.TurnOffOnLock;
        ChkTurnOffOnExit.IsChecked = s.TurnOffOnExit;
        ChkMinimizeToTray.IsChecked = s.MinimizeToTray;
        ChkStartMinimized.IsChecked = s.StartMinimized;
        ChkStartWithWindows.IsChecked = s.StartWithWindows;

        CmbRefreshRate.SelectedIndex = s.RefreshIntervalMs switch
        {
            <= 600 => 0,
            >= 1500 => 2,
            _ => 1
        };

        HighlightActiveMode(s.ActiveScreen);
        HighlightActiveTheme(s.ThemeId);
        HighlightActiveAccent(s.CustomAccentHex);
        HighlightActiveOrientation(s.Orientation);
    }

    private void HighlightActiveMode(ScreenMode active)
    {
        var quickButtons = new (System.Windows.Controls.Button Btn, ScreenMode Mode)[]
        {
            (BtnModeSystem, ScreenMode.SystemDashboard),
            (BtnModePerf, ScreenMode.PerformanceDetail),
            (BtnModeHud, ScreenMode.GamingHud),
            (BtnModeMedia, ScreenMode.NowPlaying),
            (BtnModeClock, ScreenMode.ClockWeather),
            (BtnModeSimple, ScreenMode.MinimalClock),
            (BtnModeCustom, ScreenMode.CustomStudio)
        };

        foreach (var (btn, mode) in quickButtons)
            btn.Style = (Style)FindResource(mode == active ? "AccentButton" : "ModernButton");

        foreach (var child in PanelScreenCards.Children.OfType<System.Windows.Controls.Button>())
        {
            bool isSel = child.Tag is ScreenMode m && m == active;
            child.BorderBrush = new SolidColorBrush(isSel
                ? System.Windows.Media.Color.FromRgb(0, 240, 255)
                : System.Windows.Media.Color.FromRgb(44, 58, 85));
            child.Background = new SolidColorBrush(isSel
                ? System.Windows.Media.Color.FromRgb(23, 39, 61)
                : System.Windows.Media.Color.FromRgb(28, 37, 56));
        }
    }

    private void HighlightActiveTheme(string themeId)
    {
        foreach (var btn in PanelThemeSwatches.Children.OfType<System.Windows.Controls.Button>())
        {
            bool isSel = btn.Tag is string id && id == themeId;
            btn.BorderBrush = new SolidColorBrush(isSel
                ? System.Windows.Media.Color.FromRgb(0, 240, 255)
                : System.Windows.Media.Color.FromRgb(44, 58, 85));
        }
    }

    private void HighlightActiveAccent(string accentHex)
    {
        foreach (var btn in PanelAccentPicker.Children.OfType<System.Windows.Controls.Button>())
        {
            bool isSel = string.Equals(btn.Tag as string ?? "", accentHex ?? "", StringComparison.OrdinalIgnoreCase);
            btn.BorderBrush = new SolidColorBrush(isSel
                ? System.Windows.Media.Color.FromRgb(0, 240, 255)
                : System.Windows.Media.Color.FromRgb(44, 58, 85));
        }
    }

    private void HighlightClockFont(ClockFontStyle style)
    {
        BtnClockFontMono.Style = (Style)FindResource(style == ClockFontStyle.TechMono ? "AccentButton" : "ModernButton");
        BtnClockFontBold.Style = (Style)FindResource(style == ClockFontStyle.CleanBold ? "AccentButton" : "ModernButton");
        BtnClockFontLight.Style = (Style)FindResource(style == ClockFontStyle.UltraLight ? "AccentButton" : "ModernButton");
    }

    private void HighlightClockAlign(ClockAlignment align)
    {
        BtnClockAlignCenter.Style = (Style)FindResource(align == ClockAlignment.Center ? "AccentButton" : "ModernButton");
        BtnClockAlignBL.Style = (Style)FindResource(align == ClockAlignment.BottomLeft ? "AccentButton" : "ModernButton");
        BtnClockAlignTL.Style = (Style)FindResource(align == ClockAlignment.TopLeft ? "AccentButton" : "ModernButton");
    }

    private void HighlightActiveOrientation(DisplayOrientation orientation)
    {
        var map = new (System.Windows.Controls.Button Btn, DisplayOrientation O)[]
        {
            (BtnOrientLandscape, DisplayOrientation.Landscape),
            (BtnOrientRevLandscape, DisplayOrientation.ReverseLandscape),
            (BtnOrientPortrait, DisplayOrientation.Portrait),
            (BtnOrientRevPortrait, DisplayOrientation.ReversePortrait)
        };
        foreach (var (btn, o) in map)
            btn.Style = (Style)FindResource(o == orientation ? "AccentButton" : "ModernButton");
    }

    private void PopulatePorts() => PopulatePortsFromList(TurzxRevADriver.EnumeratePorts());

    private void PopulatePortsFromList(List<PortInfo> ports)
    {
        _suppressUiEvents = true;
        CmbComPort.Items.Clear();
        CmbComPort.Items.Add(new ComboBoxItem { Content = "AUTO (Turzx VID 1A86:5722)", Tag = "AUTO" });

        foreach (var port in ports)
        {
            string badge = port.IsTurzxRevA ? " ★ TURZX" : "";
            CmbComPort.Items.Add(new ComboBoxItem
            {
                Content = $"{port.PortName}{badge} — {port.Description}",
                Tag = port.PortName
            });
        }

        string saved = _controller.Settings.ComPort;
        int matchIdx = 0;
        for (int i = 0; i < CmbComPort.Items.Count; i++)
        {
            if (CmbComPort.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag?.ToString(), saved, StringComparison.OrdinalIgnoreCase))
            {
                matchIdx = i;
                break;
            }
        }
        CmbComPort.SelectedIndex = matchIdx;
        _suppressUiEvents = false;
    }
    #endregion

    #region Event Handlers
    private void BtnConnectToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_controller.Driver.IsConnected)
        {
            _controller.Settings.AutoConnect = false;
            _controller.DisconnectNow();
        }
        else
        {
            _controller.Settings.AutoConnect = true;
            _controller.ConnectNow();
        }
        _controller.SaveSettings();
    }

    private void BtnQuickMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag && Enum.TryParse<ScreenMode>(tag, out var mode))
            _controller.SetScreen(mode);
    }

    private void SliderBrightness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int val = (int)Math.Round(e.NewValue);
        if (TxtBrightnessVal != null) TxtBrightnessVal.Text = $"{val}%";
        if (!_suppressUiEvents) _controller.SetBrightness(val);
    }

    private void BtnPowerToggle_Click(object sender, RoutedEventArgs e) => TogglePower();

    private void TogglePower()
    {
        bool next = !_controller.IsScreenOn;
        _controller.SetScreenPower(next);
        BtnPowerToggle.Content = next ? "Displej: ZAP" : "Displej: VYP";
    }

    private async void BtnMediaPrev_Click(object sender, RoutedEventArgs e) => await _controller.Media.PreviousTrackAsync();
    private async void BtnMediaPlayPause_Click(object sender, RoutedEventArgs e) => await _controller.Media.TogglePlayPauseAsync();
    private async void BtnMediaNext_Click(object sender, RoutedEventArgs e) => await _controller.Media.NextTrackAsync();

    private void CycleConfig_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var s = _controller.Settings;
        s.AutoCycleEnabled = ChkAutoCycle.IsChecked == true;
        s.CycleScreens.Clear();
        if (ChkCycleSystem.IsChecked == true) s.CycleScreens.Add(ScreenMode.SystemDashboard);
        if (ChkCyclePerf.IsChecked == true) s.CycleScreens.Add(ScreenMode.PerformanceDetail);
        if (ChkCycleHud.IsChecked == true) s.CycleScreens.Add(ScreenMode.GamingHud);
        if (ChkCycleMedia.IsChecked == true) s.CycleScreens.Add(ScreenMode.NowPlaying);
        if (ChkCycleClock.IsChecked == true) s.CycleScreens.Add(ScreenMode.ClockWeather);
        if (ChkCycleSimple.IsChecked == true) s.CycleScreens.Add(ScreenMode.MinimalClock);
        if (ChkCycleCustom.IsChecked == true) s.CycleScreens.Add(ScreenMode.CustomStudio);
        if (s.CycleScreens.Count == 0) s.CycleScreens.Add(ScreenMode.SystemDashboard);
        _controller.SaveSettings();
    }

    private void SliderCycleSec_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int sec = (int)Math.Round(e.NewValue);
        if (TxtCycleSec != null) TxtCycleSec.Text = $"{sec} s";
        if (!_suppressUiEvents)
        {
            _controller.Settings.AutoCycleSeconds = sec;
            _controller.SaveSettings();
        }
    }

    private void SliderMediaPeekSec_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int sec = (int)Math.Round(e.NewValue);
        if (TxtMediaPeekSec != null) TxtMediaPeekSec.Text = $"{sec} s";
        if (!_suppressUiEvents)
        {
            _controller.Settings.MediaPeekSeconds = sec;
            _controller.SaveSettings();
        }
    }

    // Simple Clock handlers
    private void BtnPickClockBg_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Vyber obrázek nebo animovaný GIF pro Simple Hodiny",
            Filter = "Obrázky a GIF (*.gif;*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.gif;*.png;*.jpg;*.jpeg;*.webp;*.bmp|Všechny soubory (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            _controller.SetClockBackground(dlg.FileName);
            TxtClockBgFile.Text = Path.GetFileName(dlg.FileName);
            _controller.SetScreen(ScreenMode.MinimalClock);
        }
    }

    private void BtnClearClockBg_Click(object sender, RoutedEventArgs e)
    {
        _controller.SetClockBackground(string.Empty);
        TxtClockBgFile.Text = "Čistě černé pozadí (OLED kontrast)";
    }

    private void SliderClockDim_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int dim = (int)Math.Round(e.NewValue);
        if (TxtClockDimVal != null) TxtClockDimVal.Text = $"{dim}%";
        if (!_suppressUiEvents)
        {
            _controller.Settings.ClockBgDim = dim;
            _controller.SaveSettings();
            _controller.ForceFullRedraw();
        }
    }

    private void BtnClockFont_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag && Enum.TryParse<ClockFontStyle>(tag, out var st))
        {
            _controller.Settings.ClockFontStyle = st;
            HighlightClockFont(st);
            _controller.SaveSettings();
            _controller.ForceFullRedraw();
            _controller.SetScreen(ScreenMode.MinimalClock);
        }
    }

    private void BtnClockAlign_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag && Enum.TryParse<ClockAlignment>(tag, out var al))
        {
            _controller.Settings.ClockAlignment = al;
            HighlightClockAlign(al);
            _controller.SaveSettings();
            _controller.ForceFullRedraw();
            _controller.SetScreen(ScreenMode.MinimalClock);
        }
    }

    private void ClockStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var s = _controller.Settings;
        s.ClockBgFit = ChkClockBgCover.IsChecked == true ? MediaFitMode.Cover : MediaFitMode.Contain;
        s.ClockShowSeconds = ChkClockSeconds.IsChecked == true;
        s.ClockShowDate = ChkClockDate.IsChecked == true;
        s.ClockTextShadow = ChkClockShadow.IsChecked == true;
        _controller.SaveSettings();
        _controller.ForceFullRedraw();
    }

    private void BtnOrient_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string tag && Enum.TryParse<DisplayOrientation>(tag, out var o))
        {
            _controller.SetOrientation(o);
            HighlightActiveOrientation(o);
        }
    }

    private void CmbRefreshRate_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (CmbRefreshRate.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int ms))
        {
            _controller.Settings.RefreshIntervalMs = ms;
            _controller.SaveSettings();
        }
    }

    private void BtnPickMedia_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Vyber obrázek nebo animovaný GIF",
            Filter = "Obrázky a GIF (*.gif;*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.gif;*.png;*.jpg;*.jpeg;*.webp;*.bmp|Všechny soubory (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            _controller.SetCustomMedia(dlg.FileName);
            TxtCustomMediaFile.Text = Path.GetFileName(dlg.FileName);
            _controller.SetScreen(ScreenMode.CustomStudio);
        }
    }

    private void BtnClearMedia_Click(object sender, RoutedEventArgs e)
    {
        _controller.SetCustomMedia(string.Empty);
        TxtCustomMediaFile.Text = "Nevybrán žádný soubor (používá se téma)";
    }

    private void SliderDim_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int dim = (int)Math.Round(e.NewValue);
        if (TxtDimVal != null) TxtDimVal.Text = $"{dim}%";
        if (!_suppressUiEvents)
        {
            _controller.Settings.CustomOverlayDim = dim;
            _controller.SaveSettings();
            _controller.ForceFullRedraw();
        }
    }

    private void CustomStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _controller.Settings.CustomMediaFit = ChkFitCover.IsChecked == true ? MediaFitMode.Cover : MediaFitMode.Contain;
        _controller.Settings.CustomShowGlassCard = ChkGlassCards.IsChecked == true;
        _controller.SaveSettings();
        _controller.ForceFullRedraw();
    }

    private void BtnResetWidgets_Click(object sender, RoutedEventArgs e)
    {
        _suppressUiEvents = true;
        _controller.Settings.CustomWidgets = AppSettings.CreateDefaultWidgets();
        BuildWidgetEditor();
        _suppressUiEvents = false;
        _controller.SaveSettings();
        _controller.ForceFullRedraw();
    }

    private void BtnInstallPawnIo_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe",
                "/c winget install --id namazso.PawnIO --source winget --exact --accept-package-agreements --accept-source-agreements & echo. & echo Hotovo! Restartuj Turzx Studio pro nacteni teplot CPU. & pause")
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
        }
        catch { }
    }

    private async void BtnSearchCity_Click(object sender, RoutedEventArgs e)
    {
        TxtWeatherStatus.Text = "Hledám město…";
        var (ok, msg) = await _controller.UpdateWeatherCityAsync(TxtWeatherCity.Text);
        TxtWeatherStatus.Text = msg;
        if (ok) TxtWeatherCity.Text = _controller.Settings.WeatherCity;
    }

    private void CmbComPort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (CmbComPort.SelectedItem is ComboBoxItem item && item.Tag is string port)
        {
            _controller.Settings.ComPort = port;
            _controller.SaveSettings();
            _controller.ConnectNow();
        }
    }

    private void BtnRefreshPorts_Click(object sender, RoutedEventArgs e) => PopulatePorts();
    private void BtnClearScreen_Click(object sender, RoutedEventArgs e) => _controller.Driver.Clear();
    private void BtnResetHardware_Click(object sender, RoutedEventArgs e) => _controller.Driver.ResetHardware();

    private void GeneralSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var s = _controller.Settings;
        s.SwitchToMediaWhenPlaying = ChkAutoMedia.IsChecked == true;
        s.TurnOffOnLock = ChkTurnOffOnLock.IsChecked == true;
        s.TurnOffOnExit = ChkTurnOffOnExit.IsChecked == true;
        s.MinimizeToTray = ChkMinimizeToTray.IsChecked == true;
        s.StartMinimized = ChkStartMinimized.IsChecked == true;
        s.StartWithWindows = ChkStartWithWindows.IsChecked == true;
        _controller.SaveSettings();
    }

    private void BtnElevateAdmin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? procPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(procPath)) return;

            // Cleanly stop serial port WITHOUT sending ScreenOff and release single-instance lock BEFORE starting Admin process
            _controller.PrepareForRestart();
            (System.Windows.Application.Current as App)?.ReleaseSingleInstanceLock();

            var psi = new ProcessStartInfo(procPath)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            if (procPath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                string dllPath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                psi.Arguments = $"\"{dllPath}\" --show";
            }
            else
            {
                psi.Arguments = "--show";
            }

            Process.Start(psi);
            ExitApplication();
        }
        catch { }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_allowExit && _controller.Settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            return;
        }

        try
        {
            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
                UnregisterHotKey(helper.Handle, HotkeyIdNextScreen);
        }
        catch { }

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _controller.Dispose();
        System.Windows.Application.Current.Shutdown();
    }
    #endregion
}
