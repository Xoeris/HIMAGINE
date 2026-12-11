using System.Diagnostics;
using SkiaSharp;

namespace HIMAGINE.Shared;

/// <summary>
/// The frames of one video, read in order from an ffmpeg process. Asking for a time a little ahead reads forward;
/// asking for an earlier one, or one far ahead, starts ffmpeg again from there. Preview and export both use it.
/// </summary>
public sealed class FrameStream : IDisposable
{
    private const double FarAheadSec = 2.0;

    private readonly MediaInfo _info;
    private Process? _process;
    private double _startSec;
    private long _read;
    private SKBitmap? _current, _next;
    private double _currentSec, _nextSec;
    private bool _ended;

    public int Width { get; }
    public int Height { get; }
    /// <summary>Counts decoded frames, so callers can tell when the pair they hold has changed.</summary>
    public long Serial { get; private set; }

    public FrameStream(MediaInfo info, int boxWidth, int boxHeight)
    {
        _info = info;
        var unit = Math.Min(1.0, Math.Min(boxWidth / (double)info.Width, boxHeight / (double)info.Height));
        Width = Math.Max(2, (int)Math.Round(info.Width * unit) & ~1);
        Height = Math.Max(2, (int)Math.Round(info.Height * unit) & ~1);
    }

    private double Step => 1.0 / _info.Fps;

    /// <summary>
    /// The frame showing at <paramref name="sec"/>, the one after it and how far between the two that time is.
    /// The bitmaps stay valid until the next call.
    /// </summary>
    public (SKBitmap Frame, SKBitmap? Next, float Between)? At(double sec)
    {
        sec = Math.Max(0, sec);
        if (_process is null || sec < _currentSec - Step / 2 || sec > _nextSec + FarAheadSec) Open(sec);
        while (!_ended && _next is not null && _nextSec <= sec + 1e-4) Advance();
        if (_current is null) return null;
        var between = _next is null ? 0f : (float)Math.Clamp((sec - _currentSec) / Step, 0, 1);
        return (_current, _next, between);
    }

    private void Open(double sec)
    {
        Close();
        // Starting on a frame boundary keeps the frame times the same however the stream was reached.
        _startSec = Math.Floor(sec * _info.Fps + 1e-3) / _info.Fps;
        if (_info.DurationMs > 0) _startSec = Math.Min(_startSec, Math.Max(0, _info.DurationMs / 1000.0 - 2 * Step));
        _process = Media.Start("ffmpeg", new[]
        {
            "-v", "error", "-nostdin", "-ss", Media.F(_startSec), "-i", _info.Path, "-an", "-sn",
            "-vf", $"fps={Media.F(_info.Fps)},scale={Width}:{Height}:flags=lanczos,setsar=1", "-f", "rawvideo", "-pix_fmt", "bgra", "-",
        }, output: true);
        _ = _process.StandardError.ReadToEndAsync();
        _read = 0;
        _ended = false;
        _current = Read();
        _currentSec = _startSec;
        _next = _current is null ? null : Read();
        _nextSec = _startSec + Step;
        _ended = _next is null;
    }

    private void Advance()
    {
        var following = Read();
        if (following is null) { _ended = true; _current?.Dispose(); _current = _next; _currentSec = _nextSec; _next = null; return; }
        _current?.Dispose();
        _current = _next;
        _currentSec = _nextSec;
        _next = following;
        _nextSec = _currentSec + Step;
    }

    private unsafe SKBitmap? Read()
    {
        var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        var span = new Span<byte>((void*)bitmap.GetPixels(), Width * Height * 4);
        var output = _process!.StandardOutput.BaseStream;
        var got = 0;
        while (got < span.Length)
        {
            var n = output.Read(span[got..]);
            if (n == 0) { bitmap.Dispose(); return null; }
            got += n;
        }
        _read++;
        Serial++;
        return bitmap;
    }

    private void Close()
    {
        if (_process is not null)
        {
            try { if (!_process.HasExited) _process.Kill(); } catch (InvalidOperationException) { }
            _process.Dispose();
            _process = null;
        }
        _current?.Dispose();
        _next?.Dispose();
        _current = _next = null;
    }

    public void Dispose() => Close();
}
