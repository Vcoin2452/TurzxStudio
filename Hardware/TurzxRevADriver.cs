using System.IO.Ports;
using System.Management;
using System.Text.RegularExpressions;
using SkiaSharp;
using TurzxStudio.Models;

namespace TurzxStudio.Hardware;

public sealed record PortInfo(string PortName, string Description, bool IsTurzxRevA);

public sealed record FrameTransferStats(int BytesSent, double DurationMs, int DirtyRects, bool WasFullFrame);

public sealed class TurzxRevADriver : IDisposable
{
    private const byte CmdReset = 101;
    private const byte CmdClear = 102;
    private const byte CmdToBlack = 103;
    private const byte CmdScreenOff = 108;
    private const byte CmdScreenOn = 109;
    private const byte CmdSetBrightness = 110;
    private const byte CmdSetOrientation = 121;
    private const byte CmdDisplayBitmap = 197;

    private readonly object _sync = new();
    private SerialPort? _port;
    private ushort[]? _prevPixels;
    private int _prevWidth;
    private int _prevHeight;
    private byte[] _txScratch = new byte[480 * 320 * 2];

    public bool IsConnected
    {
        get
        {
            lock (_sync)
            {
                return _port is { IsOpen: true };
            }
        }
    }

    public string? ConnectedPortName { get; private set; }
    public DisplayOrientation CurrentOrientation { get; private set; } = DisplayOrientation.Landscape;
    public int Width => CurrentOrientation is DisplayOrientation.Landscape or DisplayOrientation.ReverseLandscape ? 480 : 320;
    public int Height => CurrentOrientation is DisplayOrientation.Landscape or DisplayOrientation.ReverseLandscape ? 320 : 480;

    public event Action<string>? ConnectionChanged;

    public static List<PortInfo> EnumeratePorts()
    {
        var results = new List<PortInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'");
            foreach (ManagementObject obj in searcher.Get())
            {
                var name = obj["Name"]?.ToString() ?? string.Empty;
                var pnpId = obj["PNPDeviceID"]?.ToString() ?? string.Empty;
                var match = Regex.Match(name, @"\((COM\d+)\)", RegexOptions.IgnoreCase);
                if (!match.Success) continue;

                var portName = match.Groups[1].Value.ToUpperInvariant();
                bool isTurzx = pnpId.Contains("VID_1A86&PID_5722", StringComparison.OrdinalIgnoreCase)
                               || pnpId.Contains("USB35INCHIPSV2", StringComparison.OrdinalIgnoreCase);

                results.Add(new PortInfo(portName, name, isTurzx));
            }
        }
        catch
        {
            // Fallback to basic SerialPort enumeration if WMI fails
            foreach (var p in SerialPort.GetPortNames())
            {
                results.Add(new PortInfo(p, p, false));
            }
        }

        return results
            .OrderByDescending(p => p.IsTurzxRevA)
            .ThenBy(p => p.PortName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string? AutoDetectPort()
    {
        var ports = EnumeratePorts();
        return ports.FirstOrDefault(p => p.IsTurzxRevA)?.PortName;
    }

    public bool Connect(string requestedPort, DisplayOrientation orientation, int brightness)
    {
        lock (_sync)
        {
            DisconnectInternal();

            string? portName = string.Equals(requestedPort, "AUTO", StringComparison.OrdinalIgnoreCase)
                ? AutoDetectPort()
                : requestedPort;

            if (string.IsNullOrWhiteSpace(portName))
            {
                ConnectionChanged?.Invoke("Displej nenalezen");
                return false;
            }

            try
            {
                var sp = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
                {
                    Handshake = Handshake.RequestToSend,
                    DtrEnable = true,
                    ReadTimeout = 1000,
                    WriteTimeout = 3000,
                    WriteBufferSize = 65536
                };

                sp.Open();
                _port = sp;
                ConnectedPortName = portName;
                _prevPixels = null;

                // Wake screen with small settle delays for the 8-bit CH552T MCU
                SendCommandInternal(CmdScreenOn, 0, 0, 0, 0);
                Thread.Sleep(60);
                SetOrientationInternal(orientation);
                Thread.Sleep(60);
                SetBrightnessInternal(brightness);
                Thread.Sleep(30);

                ConnectionChanged?.Invoke($"Připojeno ({portName})");
                return true;
            }
            catch (Exception ex)
            {
                DisconnectInternal();
                ConnectionChanged?.Invoke($"Chyba {portName}: {ex.Message}");
                return false;
            }
        }
    }

    public void Disconnect()
    {
        lock (_sync)
        {
            DisconnectInternal();
            ConnectionChanged?.Invoke("Odpojeno");
        }
    }

    private void DisconnectInternal()
    {
        if (_port != null)
        {
            try
            {
                if (_port.IsOpen)
                    _port.Close();
            }
            catch { }
            try { _port.Dispose(); } catch { }
            _port = null;
        }
        ConnectedPortName = null;
        _prevPixels = null;
    }

    public void SetOrientation(DisplayOrientation orientation)
    {
        lock (_sync)
        {
            CurrentOrientation = orientation;
            _prevPixels = null;
            if (_port is { IsOpen: true })
            {
                try
                {
                    SetOrientationInternal(orientation);
                }
                catch
                {
                    HandleCommError();
                }
            }
        }
    }

    private void SetOrientationInternal(DisplayOrientation orientation)
    {
        CurrentOrientation = orientation;
        int w = Width;
        int h = Height;

        byte[] buf = new byte[16];
        buf[5] = CmdSetOrientation;
        buf[6] = (byte)((int)orientation + 100);
        buf[7] = (byte)(w >> 8);
        buf[8] = (byte)(w & 0xFF);
        buf[9] = (byte)(h >> 8);
        buf[10] = (byte)(h & 0xFF);

        WriteBytesInternal(buf, 0, buf.Length);
        _prevPixels = null;
    }

    public void SetBrightness(int levelPercent)
    {
        lock (_sync)
        {
            if (_port is not { IsOpen: true }) return;
            try
            {
                SetBrightnessInternal(levelPercent);
            }
            catch
            {
                HandleCommError();
            }
        }
    }

    private void SetBrightnessInternal(int levelPercent)
    {
        int clamped = Math.Clamp(levelPercent, 0, 100);
        // Rev A hardware brightness is inverted: 0 = max, 255 = min/off
        int absolute = (int)Math.Round(255.0 - (clamped / 100.0 * 255.0));
        SendCommandInternal(CmdSetBrightness, absolute, 0, 0, 0);
    }

    public void ScreenOn()
    {
        lock (_sync)
        {
            if (_port is not { IsOpen: true }) return;
            try
            {
                SendCommandInternal(CmdScreenOn, 0, 0, 0, 0);
                Thread.Sleep(60);
                _prevPixels = null;
            }
            catch
            {
                HandleCommError();
            }
        }
    }

    public void ScreenOff()
    {
        lock (_sync)
        {
            if (_port is not { IsOpen: true }) return;
            try
            {
                SendCommandInternal(CmdScreenOff, 0, 0, 0, 0);
            }
            catch
            {
                HandleCommError();
            }
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            if (_port is not { IsOpen: true }) return;
            try
            {
                SendCommandInternal(CmdClear, 0, 0, 0, 0);
                _prevPixels = null;
            }
            catch
            {
                HandleCommError();
            }
        }
    }

    public void ResetHardware()
    {
        lock (_sync)
        {
            if (_port is not { IsOpen: true }) return;
            try
            {
                SendCommandInternal(CmdReset, 0, 0, 0, 0);
            }
            catch { }
            DisconnectInternal();
            ConnectionChanged?.Invoke("Resetováno — znovupřipojuji…");
        }
    }

    public void InvalidateBackBuffer()
    {
        lock (_sync)
        {
            _prevPixels = null;
        }
    }

    public FrameTransferStats PushFrame(SKBitmap bitmap, bool forceFull = false)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int w = bitmap.Width;
        int h = bitmap.Height;

        ushort[] current = ConvertBgraToRgb565(bitmap);

        lock (_sync)
        {
            if (_port is not { IsOpen: true })
            {
                return new FrameTransferStats(0, 0, 0, false);
            }

            try
            {
                bool sendFull = forceFull || _prevPixels == null || _prevWidth != w || _prevHeight != h;
                int totalBytes = 0;
                int rectCount = 0;

                if (sendFull)
                {
                    totalBytes = SendRectInternal(current, w, 0, 0, w, h);
                    rectCount = 1;
                }
                else
                {
                    var rects = ComputeDirtyRects(_prevPixels!, current, w, h);
                    if (rects.Count == 0)
                    {
                        return new FrameTransferStats(0, sw.Elapsed.TotalMilliseconds, 0, false);
                    }

                    // If dirty area exceeds 70% of full screen, sending one full rect is faster
                    int dirtyPixels = 0;
                    foreach (var r in rects) dirtyPixels += r.W * r.H;

                    if (dirtyPixels > (w * h * 70) / 100)
                    {
                        totalBytes = SendRectInternal(current, w, 0, 0, w, h);
                        rectCount = 1;
                        sendFull = true;
                    }
                    else
                    {
                        foreach (var r in rects)
                        {
                            totalBytes += SendRectInternal(current, w, r.X, r.Y, r.W, r.H);
                            rectCount++;
                        }
                    }
                }

                _prevPixels = current;
                _prevWidth = w;
                _prevHeight = h;

                sw.Stop();
                return new FrameTransferStats(totalBytes, sw.Elapsed.TotalMilliseconds, rectCount, sendFull);
            }
            catch
            {
                HandleCommError();
                return new FrameTransferStats(0, sw.Elapsed.TotalMilliseconds, 0, false);
            }
        }
    }

    private readonly record struct DirtyRect(int X, int Y, int W, int H);

    private static List<DirtyRect> ComputeDirtyRects(ushort[] prev, ushort[] curr, int w, int h)
    {
        var rects = new List<DirtyRect>(8);
        const int mergeGapRows = 10;

        bool inBand = false;
        int bandY0 = 0, bandY1 = 0;
        int bandX0 = w, bandX1 = -1;
        int cleanGap = 0;

        for (int y = 0; y < h; y++)
        {
            int rowOffset = y * w;
            int rowMinX = -1;
            int rowMaxX = -1;

            for (int x = 0; x < w; x++)
            {
                if (prev[rowOffset + x] != curr[rowOffset + x])
                {
                    rowMinX = x;
                    break;
                }
            }

            if (rowMinX >= 0)
            {
                for (int x = w - 1; x >= rowMinX; x--)
                {
                    if (prev[rowOffset + x] != curr[rowOffset + x])
                    {
                        rowMaxX = x;
                        break;
                    }
                }

                if (!inBand)
                {
                    inBand = true;
                    bandY0 = y;
                    bandY1 = y;
                    bandX0 = rowMinX;
                    bandX1 = rowMaxX;
                    cleanGap = 0;
                }
                else
                {
                    bandY1 = y;
                    if (rowMinX < bandX0) bandX0 = rowMinX;
                    if (rowMaxX > bandX1) bandX1 = rowMaxX;
                    cleanGap = 0;
                }
            }
            else if (inBand)
            {
                cleanGap++;
                if (cleanGap > mergeGapRows)
                {
                    rects.Add(new DirtyRect(bandX0, bandY0, bandX1 - bandX0 + 1, bandY1 - bandY0 + 1));
                    inBand = false;
                }
            }
        }

        if (inBand)
        {
            rects.Add(new DirtyRect(bandX0, bandY0, bandX1 - bandX0 + 1, bandY1 - bandY0 + 1));
        }

        return rects;
    }

    private int SendRectInternal(ushort[] pixels, int stride, int rx, int ry, int rw, int rh)
    {
        int x1 = rx + rw - 1;
        int y1 = ry + rh - 1;
        SendCommandInternal(CmdDisplayBitmap, rx, ry, x1, y1);

        int byteCount = rw * rh * 2;
        if (_txScratch.Length < byteCount)
            _txScratch = new byte[byteCount];

        int dst = 0;
        for (int y = ry; y <= y1; y++)
        {
            int srcRow = y * stride + rx;
            for (int x = 0; x < rw; x++)
            {
                ushort p = pixels[srcRow + x];
                _txScratch[dst++] = (byte)(p & 0xFF);        // Little-endian low byte
                _txScratch[dst++] = (byte)((p >> 8) & 0xFF); // Little-endian high byte
            }
        }

        int chunkSize = Math.Max(rw * 8, 4096);
        int offset = 0;
        while (offset < byteCount)
        {
            int len = Math.Min(chunkSize, byteCount - offset);
            WriteBytesInternal(_txScratch, offset, len);
            offset += len;
        }

        return byteCount + 6;
    }

    // 4x4 Bayer matrix for deterministic spatial ordered dithering (eliminates 16-bit RGB565 banding with zero temporal flicker)
    private static readonly byte[] Bayer4x4 =
    [
         0,  8,  2, 10,
        12,  4, 14,  6,
         3, 11,  1,  9,
        15,  7, 13,  5
    ];

    private static unsafe ushort[] ConvertBgraToRgb565(SKBitmap bitmap)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;
        int count = w * h;
        var output = new ushort[count];

        SKBitmap source = bitmap;
        bool disposeTemp = false;
        if (bitmap.ColorType != SKColorType.Bgra8888)
        {
            source = bitmap.Copy(SKColorType.Bgra8888);
            disposeTemp = true;
        }

        try
        {
            byte* ptr = (byte*)source.GetPixels().ToPointer();
            int rowBytes = source.RowBytes;
            fixed (ushort* outPtr = output)
            fixed (byte* bayer = Bayer4x4)
            {
                for (int y = 0; y < h; y++)
                {
                    byte* row = ptr + y * rowBytes;
                    ushort* dst = outPtr + y * w;
                    int by = (y & 3) << 2;
                    for (int x = 0; x < w; x++)
                    {
                        int t = bayer[by | (x & 3)];
                        int b = row[x * 4];
                        int g = row[x * 4 + 1];
                        int r = row[x * 4 + 2];

                        // Remainder-only ordered dithering: flat 5/6-bit aligned colors stay 100% solid,
                        // while gradients and album covers smooth out cleanly without banding.
                        int r5 = r >> 3;
                        if (((r & 7) << 1) > t && r5 < 31) r5++;

                        int g6 = g >> 2;
                        if (((g & 3) << 2) > t && g6 < 63) g6++;

                        int b5 = b >> 3;
                        if (((b & 7) << 1) > t && b5 < 31) b5++;

                        dst[x] = (ushort)((r5 << 11) | (g6 << 5) | b5);
                    }
                }
            }
        }
        finally
        {
            if (disposeTemp) source.Dispose();
        }

        return output;
    }

    private void SendCommandInternal(byte cmd, int x, int y, int ex, int ey)
    {
        byte[] buf =
        [
            (byte)(x >> 2),
            (byte)(((x & 3) << 6) + (y >> 4)),
            (byte)(((y & 15) << 4) + (ex >> 6)),
            (byte)(((ex & 63) << 2) + (ey >> 8)),
            (byte)(ey & 255),
            cmd
        ];
        WriteBytesInternal(buf, 0, 6);
    }

    private void WriteBytesInternal(byte[] data, int offset, int count)
    {
        _port?.Write(data, offset, count);
    }

    private void HandleCommError()
    {
        DisconnectInternal();
        ConnectionChanged?.Invoke("Spojení ztraceno — čekám na displej");
    }

    public void Dispose()
    {
        Disconnect();
    }
}
