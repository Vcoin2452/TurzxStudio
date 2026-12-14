# Turzx Studio

A clean, lightweight, **100% local open-source Windows controller** for **Turzx / Turing Smart Screen 3.5" (Revision A)** USB displays — built in C# / .NET 8 WPF + SkiaSharp as a privacy-first replacement for the stock vendor software.

- Zero telemetry, zero vendor binaries, zero cloud accounts.
- The only optional network request is weather data from the free, keyless [Open-Meteo API](https://open-meteo.com/).
- Designed specifically for physical 16-bit RGB565 3.5" LCD panels with **4×4 Bayer ordered dithering**, pure-black high-contrast themes, desk-readable typography, and **smart dirty-rect partial updates**.

---

## Features

### 7 Switchable Screen Modes
Switch manually from the app, from the **System Tray**, via global hotkey **`Ctrl + Alt + →`**, or automatically with the built-in **Slideshow cycler**:

1. **Systém (System Dashboard)** — CPU & GPU radial gauges, temperatures, clocks/VRAM, RAM bar, disk activity, network throughput, and live mini sparkline.
2. **Grafy (Performance Detail)** — Large dual live history charts for CPU & GPU, hotspot temp, fan speed, power draw, VRAM, and network.
3. **Herní HUD (Gaming Cockpit)** — 4 bold instant-glance tiles: CPU, GPU, dedicated VRAM, and RAM.
4. **Právě hraje (Now Playing)** — Native Windows Media Session (`SMTC`) integration for Spotify, YouTube, Chrome, Edge, VLC, etc. with album art, smooth real-time timeline interpolation (fixes 5s Spotify lag & frozen YouTube timestamps), and animated equalizer bars.
   - Includes **Media Peek**: automatically pops up *Now Playing* for a configurable duration (default `5 s`) whenever a new song/video starts, pausing the slideshow cleanly and returning afterward.
5. **Hodiny & Počasí (Clock & Weather)** — Large digital clock, formatted date, vector weather icons, and live Open-Meteo forecast for any city.
6. **Extreme Simple Hodiny (Minimal Clock)** — Ultra-clean minimalist clock with a dedicated custom background image or **animated GIF**, dim slider, 3 font styles, 3 alignments, optional seconds/date, and drop shadow.
7. **Vlastní motiv / GIF (Custom Studio)** — Custom static wallpaper or **animated GIF** with toggleable, movable, and resizable overlay widgets (`Clock`, `Date`, `CPU`, `GPU`, `VRAM`, `RAM`, `Weather`, `Now Playing`).

### Hardware & Display Features
- **Auto-detects Turzx 3.5" Rev A** (`VID_1A86&PID_5722` / `USB35INCHIPSV2`) over USB-CDC COM port, plus manual COM port override.
- **Dirty-rect diffing** — only changed regions of the 320×480 / 480×320 framebuffer are sent over serial.
- **4×4 Bayer ordered dithering** — eliminates 16-bit RGB565 color banding on album covers and gradients without flicker.
- **10 high-contrast themes** + custom primary accent color override.
- **All 4 orientations** (`Landscape`, `Reverse Landscape`, `Portrait`, `Reverse Portrait`).
- **Power management** — brightness control (`0–100%`), automatic screen off on Windows lock (`Win + L`) and on exit, minimize to System Tray, and optional start with Windows.
- **Exact dedicated GPU VRAM** — reads true dedicated VRAM via native Windows DXGI + system-wide `GPU Adapter Memory` counters (works on AMD, NVIDIA, and Intel GPUs without admin rights).

---

## Supported Hardware

- **Turzx / Turing Smart Screen 3.5" Revision A** (`320×480`, USB-Serial `VID_1A86&PID_5722`, `USB35INCHIPSV2`).
- Windows 10 (19041+) / Windows 11 (x64).

---

## Quick Start

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (for building from source)

### Build & Run
```powershell
git clone https://github.com/Vcoin2452/TurzxStudio.git
cd TurzxStudio
dotnet build -c Release
dotnet bin\Release\net8.0-windows10.0.19041.0\TurzxStudio.dll
```

You can also double-click `Spustit-TurzxStudio.vbs` after building to launch the app silently without a console window.

---

## CPU Temperatures (AMD Ryzen / Intel)

This project uses `LibreHardwareMonitorLib 0.9.6` (which **does not** bundle the legacy `WinRing0` driver flagged by antivirus/Windows 11 Memory Integrity).

To display CPU package temperatures (`Tctl/Tdie` / `Package`), choose either of these safe, signed-driver options:
1. **PawnIO (recommended)** — install the Microsoft-signed [PawnIO](https://pawnio.eu/) driver directly from the app's **Nastavení (Settings)** tab (or run `winget install namazso.PawnIO`), then restart Turzx Studio.
2. **HWiNFO64 Shared Memory** — run [HWiNFO64](https://www.hwinfo.com/) with **Shared Memory Support** enabled; Turzx Studio detects `Global\HWiNFO_SENS_SM2` automatically.

GPU temperatures, GPU load, dedicated VRAM, CPU load, RAM, disk, and network work out of the box with no extra drivers.

---

## Configuration & Privacy

All user settings are stored locally in:
```text
%APPDATA%\TurzxStudio\settings.json
```

Nothing is ever uploaded or tracked.

---

## License

MIT License — see [LICENSE](LICENSE).
