using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using TurzxStudio.Models;

namespace TurzxStudio.Services;

public sealed class WeatherService : IDisposable
{
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public WeatherSnapshot Current { get; private set; } = new();

    public async Task<(bool Found, string DisplayName, double Lat, double Lon)> ResolveCityAsync(string cityName)
    {
        if (string.IsNullOrWhiteSpace(cityName))
            return (false, string.Empty, 0, 0);

        try
        {
            string url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(cityName.Trim())}&count=1&language=cs&format=json";
            using var resp = await _http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return (false, string.Empty, 0, 0);

            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
                return (false, string.Empty, 0, 0);

            var first = results[0];
            string name = first.TryGetProperty("name", out var n) ? n.GetString() ?? cityName : cityName;
            double lat = first.GetProperty("latitude").GetDouble();
            double lon = first.GetProperty("longitude").GetDouble();
            return (true, name, lat, lon);
        }
        catch
        {
            return (false, string.Empty, 0, 0);
        }
    }

    public async Task<WeatherSnapshot> RefreshAsync(string city, double lat, double lon)
    {
        try
        {
            string latStr = lat.ToString("F4", CultureInfo.InvariantCulture);
            string lonStr = lon.ToString("F4", CultureInfo.InvariantCulture);
            string url =
                $"https://api.open-meteo.com/v1/forecast?latitude={latStr}&longitude={lonStr}" +
                "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,weather_code,wind_speed_10m" +
                "&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1";

            using var resp = await _http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return Current;

            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);

            var curr = doc.RootElement.GetProperty("current");
            var daily = doc.RootElement.GetProperty("daily");

            int code = curr.GetProperty("weather_code").GetInt32();
            Current = new WeatherSnapshot
            {
                IsLoaded = true,
                City = city,
                TemperatureC = curr.GetProperty("temperature_2m").GetDouble(),
                FeelsLikeC = curr.GetProperty("apparent_temperature").GetDouble(),
                HumidityPercent = curr.GetProperty("relative_humidity_2m").GetInt32(),
                WindKmh = curr.GetProperty("wind_speed_10m").GetDouble(),
                IsDay = curr.GetProperty("is_day").GetInt32() == 1,
                WeatherCode = code,
                ConditionCzech = MapWmoCodeCzech(code),
                MinTempC = daily.GetProperty("temperature_2m_min")[0].GetDouble(),
                MaxTempC = daily.GetProperty("temperature_2m_max")[0].GetDouble(),
                UpdatedAt = DateTime.Now
            };
        }
        catch { }

        return Current;
    }

    public static string MapWmoCodeCzech(int code) => code switch
    {
        0 => "Jasno",
        1 => "Skoro jasno",
        2 => "Polojasno",
        3 => "Zataženo",
        45 or 48 => "Mlha",
        51 or 53 or 55 => "Mrholení",
        56 or 57 => "Namrzající déšť",
        61 or 63 or 65 => "Déšť",
        66 or 67 => "Ledový déšť",
        71 or 73 or 75 or 77 => "Sněžení",
        80 or 81 or 82 => "Přeháňky",
        85 or 86 => "Sněhové přeháňky",
        95 or 96 or 99 => "Bouřka",
        _ => "Proměnlivo"
    };

    public void Dispose()
    {
        _http.Dispose();
    }
}
