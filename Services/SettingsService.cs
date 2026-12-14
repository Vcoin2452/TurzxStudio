using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using TurzxStudio.Models;

namespace TurzxStudio.Services;

public sealed class SettingsService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "TurzxStudio";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string SettingsDirectory { get; }
    public string SettingsFilePath { get; }

    public SettingsService()
    {
        SettingsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TurzxStudio");
        SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    if (loaded.CustomWidgets == null || loaded.CustomWidgets.Count == 0)
                        loaded.CustomWidgets = AppSettings.CreateDefaultWidgets();
                    else if (!loaded.CustomWidgets.Any(w => w.Id == "vram"))
                        loaded.CustomWidgets.Add(new CustomWidgetConfig { Id = "vram", Label = "VRAM", Enabled = false, X = 0.68f, Y = 0.45f, Scale = 0.95f });

                    if (loaded.CycleScreens == null || loaded.CycleScreens.Count == 0)
                        loaded.CycleScreens = [ScreenMode.SystemDashboard, ScreenMode.NowPlaying, ScreenMode.ClockWeather];
                    if (loaded.MediaPeekSeconds < 2)
                        loaded.MediaPeekSeconds = 5;
                    return loaded;
                }
            }
        }
        catch { }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
            ApplyStartWithWindows(settings.StartWithWindows);
        }
        catch { }
    }

    public static void ApplyStartWithWindows(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key == null) return;

            if (enable)
            {
                string? procPath = Environment.ProcessPath;
                string dllPath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrWhiteSpace(procPath) &&
                    procPath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(dllPath))
                {
                    key.SetValue(RunValueName, $"\"{procPath}\" \"{dllPath}\" --minimized");
                }
                else if (!string.IsNullOrWhiteSpace(procPath))
                {
                    key.SetValue(RunValueName, $"\"{procPath}\" --minimized");
                }
            }
            else
            {
                if (key.GetValue(RunValueName) != null)
                    key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }
}
