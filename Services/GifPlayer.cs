using System.Diagnostics;
using System.IO;
using SkiaSharp;

namespace TurzxStudio.Services;

public sealed class GifPlayer : IDisposable
{
    private readonly object _lock = new();
    private readonly List<(SKBitmap Frame, int DurationMs)> _frames = [];
    private string _loadedPath = string.Empty;
    private int _currentIndex;
    private long _lastAdvanceMs;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public bool HasMedia
    {
        get { lock (_lock) return _frames.Count > 0; }
    }

    public bool IsAnimated
    {
        get { lock (_lock) return _frames.Count > 1; }
    }

    public string LoadedPath => _loadedPath;

    public bool Load(string? path)
    {
        lock (_lock)
        {
            if (string.Equals(_loadedPath, path ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                return _frames.Count > 0;

            ClearInternal();
            _loadedPath = path ?? string.Empty;

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;

            try
            {
                using var stream = File.OpenRead(path);
                using var codec = SKCodec.Create(stream);
                if (codec == null) return false;

                int frameCount = codec.FrameCount;
                var srcInfo = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);

                // Compute scale factor so large images/GIFs don't bloat RAM
                float scale = Math.Min(1f, Math.Min(640f / Math.Max(1, srcInfo.Width), 640f / Math.Max(1, srcInfo.Height)));
                int dstW = Math.Max(1, (int)Math.Round(srcInfo.Width * scale));
                int dstH = Math.Max(1, (int)Math.Round(srcInfo.Height * scale));

                if (frameCount <= 1)
                {
                    using var raw = new SKBitmap(srcInfo);
                    if (codec.GetPixels(srcInfo, raw.GetPixels()) is SKCodecResult.Success or SKCodecResult.IncompleteInput)
                    {
                        var resized = raw.Resize(new SKImageInfo(dstW, dstH, SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.Medium)
                                      ?? raw.Copy();
                        _frames.Add((resized, 1000));
                    }
                }
                else
                {
                    int maxFrames = Math.Min(frameCount, 120);
                    var frameInfos = codec.FrameInfo;

                    using var composite = new SKBitmap(srcInfo);
                    composite.Erase(SKColors.Transparent);

                    for (int i = 0; i < maxFrames; i++)
                    {
                        var opts = new SKCodecOptions(i);
                        var info = frameInfos[i];
                        int duration = info.Duration <= 10 ? 90 : info.Duration;

                        // Decode frame i into composite buffer (handles prior frame dependency)
                        using var decoded = new SKBitmap(srcInfo);
                        if (info.RequiredFrame >= 0 && info.RequiredFrame < i)
                        {
                            using var c = new SKCanvas(decoded);
                            c.DrawBitmap(composite, 0, 0);
                            opts = new SKCodecOptions(i, info.RequiredFrame);
                        }

                        var res = codec.GetPixels(srcInfo, decoded.GetPixels(), opts);
                        if (res is SKCodecResult.Success or SKCodecResult.IncompleteInput)
                        {
                            using (var c = new SKCanvas(composite))
                            {
                                c.DrawBitmap(decoded, 0, 0);
                            }

                            var scaled = composite.Resize(
                                new SKImageInfo(dstW, dstH, SKColorType.Bgra8888, SKAlphaType.Premul),
                                SKFilterQuality.Medium) ?? composite.Copy();
                            _frames.Add((scaled, duration));
                        }
                    }
                }

                _currentIndex = 0;
                _lastAdvanceMs = _clock.ElapsedMilliseconds;
                return _frames.Count > 0;
            }
            catch
            {
                ClearInternal();
                return false;
            }
        }
    }

    public SKBitmap? GetCurrentFrame()
    {
        lock (_lock)
        {
            if (_frames.Count == 0) return null;
            if (_frames.Count == 1) return _frames[0].Frame;

            long now = _clock.ElapsedMilliseconds;
            int currentDuration = _frames[_currentIndex].DurationMs;
            if (now - _lastAdvanceMs >= currentDuration)
            {
                _currentIndex = (_currentIndex + 1) % _frames.Count;
                _lastAdvanceMs = now;
            }

            return _frames[_currentIndex].Frame;
        }
    }

    private void ClearInternal()
    {
        foreach (var (frame, _) in _frames)
            frame.Dispose();
        _frames.Clear();
        _currentIndex = 0;
    }

    public void Dispose()
    {
        lock (_lock) ClearInternal();
    }
}
