using System.Diagnostics;
using Microsoft.Win32;
using SkiaSharp;
using TurzxStudio.Hardware;
using TurzxStudio.Models;
using TurzxStudio.Rendering;

namespace TurzxStudio.Services;

public sealed record FrameUpdateEventArgs(
    byte[] BgraPixels,
    int Width,
    int Height,
    FrameTransferStats Stats,
    HardwareSnapshot Hardware,
    MediaSnapshot Media,
    WeatherSnapshot Weather);

public sealed class DisplayController : IDisposable
{
    public SettingsService SettingsService { get; } = new();
    public AppSettings Settings { get; private set; }
    public TurzxRevADriver Driver { get; } = new();
    public HardwareMonitorService Hardware { get; } = new();
    public MediaSessionService Media { get; } = new();
    public WeatherService Weather { get; } = new();
    public GifPlayer GifPlayer { get; } = new();
    public GifPlayer ClockGifPlayer { get; } = new();
    public ScreenRenderer Renderer { get; } = new();

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private bool _isScreenOn = true;
    private bool _forceFullNext = true;
    private bool _isSessionLocked;
    private bool _mediaPeekActive;
    private ScreenMode? _returnScreenAfterMediaPeek;
    private string _lastMediaTrackKey = string.Empty;
    private bool _wasMediaPlaying;
    private readonly Stopwatch _mediaPeekWatch = new();

    private HardwareSnapshot _lastHw = new();
    private MediaSnapshot _lastMedia = new();
    private WeatherSnapshot _lastWeather = new();

    private readonly Stopwatch _cycleWatch = Stopwatch.StartNew();
    private readonly Stopwatch _hwWatch = Stopwatch.StartNew();
    private readonly Stopwatch _mediaWatch = Stopwatch.StartNew();
    private readonly Stopwatch _weatherWatch = Stopwatch.StartNew();
    private readonly Stopwatch _reconnectWatch = Stopwatch.StartNew();

    public bool IsScreenOn => _isScreenOn;
    public event Action<FrameUpdateEventArgs>? FrameUpdated;
    public event Action<string>? StatusChanged;
    public event Action<ScreenMode>? ActiveScreenChanged;

    public DisplayController()
    {
        Settings = SettingsService.Load();
        Driver.ConnectionChanged += msg => StatusChanged?.Invoke(msg);
        if (!string.IsNullOrWhiteSpace(Settings.CustomMediaPath))
            GifPlayer.Load(Settings.CustomMediaPath);
        if (!string.IsNullOrWhiteSpace(Settings.ClockBgPath))
            ClockGifPlayer.Load(Settings.ClockBgPath);

        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    private void WriteLog(string line)
    {
        try
        {
            System.IO.Directory.CreateDirectory(SettingsService.SettingsDirectory);
            string logPath = System.IO.Path.Combine(SettingsService.SettingsDirectory, "turzx.log");
            System.IO.File.AppendAllText(logPath, $"[{DateTime.Now:HH:mm:ss.fff}] {line}{Environment.NewLine}");
        }
        catch { }
    }

    public void SaveSettings() => SettingsService.Save(Settings);

    public bool ConnectNow()
    {
        bool ok = Driver.Connect(Settings.ComPort, Settings.Orientation, Settings.Brightness);
        if (ok)
        {
            _isScreenOn = true;
            _forceFullNext = true;
        }
        return ok;
    }

    public void DisconnectNow()
    {
        Driver.Disconnect();
    }

    public void SetScreen(ScreenMode mode)
    {
        // Manual screen switch cancels any active temporary media peek
        _mediaPeekActive = false;
        _returnScreenAfterMediaPeek = null;

        if (Settings.ActiveScreen != mode)
        {
            Settings.ActiveScreen = mode;
            _forceFullNext = true;
            _cycleWatch.Restart();
            SaveSettings();
            ActiveScreenChanged?.Invoke(mode);
        }
    }

    public void NextScreen()
    {
        var list = Settings.CycleScreens.Count > 0
            ? Settings.CycleScreens
            : Enum.GetValues<ScreenMode>().ToList();
        int idx = list.IndexOf(Settings.ActiveScreen);
        var next = list[(idx + 1) % list.Count];
        SetScreen(next);
    }

    public void SetOrientation(DisplayOrientation orientation)
    {
        Settings.Orientation = orientation;
        Driver.SetOrientation(orientation);
        _forceFullNext = true;
        SaveSettings();
    }

    public void SetBrightness(int percent)
    {
        Settings.Brightness = Math.Clamp(percent, 0, 100);
        Driver.SetBrightness(Settings.Brightness);
        SaveSettings();
    }

    public void SetScreenPower(bool on)
    {
        _isScreenOn = on;
        if (on)
        {
            Driver.ScreenOn();
            Driver.SetBrightness(Settings.Brightness);
            _forceFullNext = true;
        }
        else
        {
            Driver.ScreenOff();
        }
    }

    public void SetCustomMedia(string? filePath)
    {
        Settings.CustomMediaPath = filePath ?? string.Empty;
        GifPlayer.Load(Settings.CustomMediaPath);
        _forceFullNext = true;
        SaveSettings();
    }

    public void SetClockBackground(string? filePath)
    {
        Settings.ClockBgPath = filePath ?? string.Empty;
        ClockGifPlayer.Load(Settings.ClockBgPath);
        _forceFullNext = true;
        SaveSettings();
    }

    public void ForceFullRedraw()
    {
        _forceFullNext = true;
    }

    public async Task<(bool Ok, string Message)> UpdateWeatherCityAsync(string city)
    {
        var (found, name, lat, lon) = await Weather.ResolveCityAsync(city);
        if (!found) return (false, $"Město '{city}' nebylo nalezeno.");

        Settings.WeatherCity = name;
        Settings.WeatherLat = lat;
        Settings.WeatherLon = lon;
        SaveSettings();

        _lastWeather = await Weather.RefreshAsync(name, lat, lon);
        _weatherWatch.Restart();
        return (true, $"Počasí nastaveno na: {name} ({lat:F2}, {lon:F2})");
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (!Settings.TurnOffOnLock) return;

        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _isSessionLocked = true;
            Driver.ScreenOff();
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _isSessionLocked = false;
            if (_isScreenOn)
            {
                Driver.ScreenOn();
                Driver.SetBrightness(Settings.Brightness);
                _forceFullNext = true;
            }
        }
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        WriteLog($"TurzxStudio starting (Admin={Hardware.IsRunningAsAdmin}, Port={Settings.ComPort}, Orientation={Settings.Orientation})");

        if (Settings.AutoConnect)
        {
            bool connected = Driver.Connect(Settings.ComPort, Settings.Orientation, Settings.Brightness);
            WriteLog($"Initial connect: {connected} ({Driver.ConnectedPortName ?? "none"})");
        }

        Hardware.EnsureOpened();
        _lastHw = Hardware.Poll();
        WriteLog($"HW detected: CPU='{_lastHw.CpuName}' ({_lastHw.CpuLoad:F0}%, {_lastHw.CpuTemp?.ToString("F0") ?? "N/A"}°C [{_lastHw.TempSourceLabel}]), GPU='{_lastHw.GpuName}' ({_lastHw.GpuLoad:F0}%, {_lastHw.GpuTemp?.ToString("F0") ?? "N/A"}°C, VRAM {_lastHw.GpuVramUsedGb?.ToString("F1") ?? "?"}/{_lastHw.GpuVramTotalGb?.ToString("F1") ?? "?"}GB), RAM={_lastHw.RamUsedGb:F1}/{_lastHw.RamTotalGb:F0}GB");

        _lastMedia = await Media.PollAsync();
        _wasMediaPlaying = _lastMedia.IsPlaying;
        if (_lastMedia.HasSession)
            _lastMediaTrackKey = $"{_lastMedia.Title}|{_lastMedia.Artist}|{_lastMedia.Album}";
        _ = Task.Run(async () =>
        {
            _lastWeather = await Weather.RefreshAsync(Settings.WeatherCity, Settings.WeatherLat, Settings.WeatherLon);
        }, ct);

        bool loggedFirstFrame = false;

        _hwWatch.Restart();
        _mediaWatch.Restart();
        _weatherWatch.Restart();
        _cycleWatch.Restart();
        _reconnectWatch.Restart();

        while (!ct.IsCancellationRequested)
        {
            var tickSw = Stopwatch.StartNew();

            try
            {
                // Auto-reconnect every 4s if disconnected
                if (Settings.AutoConnect && !Driver.IsConnected && _reconnectWatch.ElapsedMilliseconds >= 4000)
                {
                    _reconnectWatch.Restart();
                    if (Driver.Connect(Settings.ComPort, Settings.Orientation, Settings.Brightness))
                    {
                        _forceFullNext = true;
                    }
                }

                // Poll hardware sensors
                int hwInterval = Math.Clamp(Settings.RefreshIntervalMs, 400, 5000);
                if (_hwWatch.ElapsedMilliseconds >= hwInterval)
                {
                    _hwWatch.Restart();
                    _lastHw = Hardware.Poll();
                }

                // Poll Windows Media Session faster on NowPlaying or when Media Peek is enabled
                int mediaInterval = (Settings.ActiveScreen == ScreenMode.NowPlaying || Settings.SwitchToMediaWhenPlaying) ? 400 : 900;
                if (_mediaWatch.ElapsedMilliseconds >= mediaInterval)
                {
                    _mediaWatch.Restart();
                    _lastMedia = await Media.PollAsync();

                    string trackKey = _lastMedia.HasSession
                        ? $"{_lastMedia.Title}|{_lastMedia.Artist}|{_lastMedia.Album}"
                        : string.Empty;

                    bool startedPlaying = !_wasMediaPlaying && _lastMedia.IsPlaying && _lastMedia.HasSession;
                    bool trackChangedWhilePlaying = _lastMedia.IsPlaying
                                                    && _lastMedia.HasSession
                                                    && !string.IsNullOrEmpty(trackKey)
                                                    && !string.Equals(trackKey, _lastMediaTrackKey, StringComparison.Ordinal);

                    _wasMediaPlaying = _lastMedia.IsPlaying;
                    if (!string.IsNullOrEmpty(trackKey))
                        _lastMediaTrackKey = trackKey;

                    if (Settings.SwitchToMediaWhenPlaying && (startedPlaying || trackChangedWhilePlaying))
                    {
                        if (_mediaPeekActive)
                        {
                            // User skipped to another song during peek -> restart the 5s timer cleanly
                            _mediaPeekWatch.Restart();
                            _forceFullNext = true;
                        }
                        else if (Settings.ActiveScreen != ScreenMode.NowPlaying)
                        {
                            // Enter temporary Media Peek without disturbing permanent NowPlaying mode
                            _returnScreenAfterMediaPeek = Settings.ActiveScreen;
                            _mediaPeekActive = true;
                            _mediaPeekWatch.Restart();
                            Settings.ActiveScreen = ScreenMode.NowPlaying;
                            _forceFullNext = true;
                            ActiveScreenChanged?.Invoke(ScreenMode.NowPlaying);
                        }
                    }
                }

                // End temporary Media Peek after configured seconds (or if turned off / paused)
                if (_mediaPeekActive)
                {
                    int peekSec = Math.Clamp(Settings.MediaPeekSeconds, 2, 60);
                    if (!Settings.SwitchToMediaWhenPlaying || !_lastMedia.IsPlaying || _mediaPeekWatch.Elapsed.TotalSeconds >= peekSec)
                    {
                        var restore = _returnScreenAfterMediaPeek ?? ScreenMode.SystemDashboard;
                        _mediaPeekActive = false;
                        _returnScreenAfterMediaPeek = null;
                        _cycleWatch.Restart();

                        if (Settings.ActiveScreen != restore)
                        {
                            Settings.ActiveScreen = restore;
                            _forceFullNext = true;
                            ActiveScreenChanged?.Invoke(restore);
                        }
                    }
                }

                // Refresh weather every 15 minutes
                if (_weatherWatch.Elapsed.TotalMinutes >= 15)
                {
                    _weatherWatch.Restart();
                    _ = Task.Run(async () =>
                    {
                        _lastWeather = await Weather.RefreshAsync(Settings.WeatherCity, Settings.WeatherLat, Settings.WeatherLon);
                    }, ct);
                }

                // Auto-cycle slideshow (paused cleanly during Media Peek so they never fight)
                if (!_mediaPeekActive && Settings.AutoCycleEnabled && Settings.CycleScreens.Count > 1 &&
                    _cycleWatch.Elapsed.TotalSeconds >= Math.Max(3, Settings.AutoCycleSeconds))
                {
                    _cycleWatch.Restart();
                    int idx = Settings.CycleScreens.IndexOf(Settings.ActiveScreen);
                    var next = Settings.CycleScreens[(idx + 1) % Settings.CycleScreens.Count];
                    Settings.ActiveScreen = next;
                    _forceFullNext = true;
                    ActiveScreenChanged?.Invoke(next);
                }

                // Render frame using live interpolated media timeline so progress bar & timestamps tick smoothly every second
                var liveMedia = Media.GetInterpolatedSnapshot();
                int w = Driver.Width;
                int h = Driver.Height;
                using var bmp = Renderer.RenderFrame(w, h, Settings, _lastHw, liveMedia, _lastWeather, GifPlayer, ClockGifPlayer);

                FrameTransferStats stats = new(0, 0, 0, false);
                if (_isScreenOn && !_isSessionLocked && Driver.IsConnected)
                {
                    bool force = _forceFullNext;
                    _forceFullNext = false;
                    stats = Driver.PushFrame(bmp, force);
                    if (!loggedFirstFrame)
                    {
                        loggedFirstFrame = true;
                        WriteLog($"First frame pushed: {w}x{h}, {stats.BytesSent} bytes in {stats.DurationMs:F0} ms (rects={stats.DirtyRects})");
                    }
                }

                // Copy BGRA pixels for WPF live preview
                byte[] bgra = new byte[bmp.ByteCount];
                System.Runtime.InteropServices.Marshal.Copy(bmp.GetPixels(), bgra, 0, bgra.Length);

                FrameUpdated?.Invoke(new FrameUpdateEventArgs(bgra, w, h, stats, _lastHw, liveMedia, _lastWeather));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch { }

            int targetDelayMs = GetTargetFrameDelayMs();
            int remaining = Math.Max(25, targetDelayMs - (int)tickSw.ElapsedMilliseconds);
            try
            {
                await Task.Delay(remaining, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private int GetTargetFrameDelayMs()
    {
        if (Settings.ActiveScreen == ScreenMode.CustomStudio && GifPlayer.IsAnimated)
            return 90;
        if (Settings.ActiveScreen == ScreenMode.MinimalClock && ClockGifPlayer.IsAnimated)
            return 90;
        if (Settings.ActiveScreen == ScreenMode.NowPlaying && _lastMedia.IsPlaying)
            return 220;
        return Math.Clamp(Settings.RefreshIntervalMs, 400, 5000);
    }

    private bool _skipScreenOffOnDispose;

    public void PrepareForRestart()
    {
        _skipScreenOffOnDispose = true;
        try
        {
            _cts?.Cancel();
            _loopTask?.Wait(1500);
        }
        catch { }
        Driver.Disconnect();
    }

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        try
        {
            _cts?.Cancel();
            _loopTask?.Wait(1500);
        }
        catch { }

        if (!_skipScreenOffOnDispose && Settings.TurnOffOnExit && Driver.IsConnected)
        {
            try { Driver.ScreenOff(); } catch { }
        }

        _cts?.Dispose();
        Driver.Dispose();
        Hardware.Dispose();
        Weather.Dispose();
        GifPlayer.Dispose();
        ClockGifPlayer.Dispose();
        Renderer.Dispose();
    }
}
