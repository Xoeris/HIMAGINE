using System.Runtime.InteropServices;
using SkiaSharp;

namespace HIMAGINE.Shared;

/// <summary>
/// In-between frames for slow motion, from XIME's Lucine matcher (libxime_motion): it finds how blocks moved from one
/// frame to the next, then both frames are warped part of the way and cross-faded, as XIME does on Android.
/// </summary>
public sealed class SlowMotion : IDisposable
{
    private const int Mesh = 24;
    private const int MaxSide = 960;
    private static readonly object Gate = new(); // The matcher keeps one motion field.

    [DllImport("xime_motion")] private static extern void xime_motion_compute(ushort[] prev, ushort[] curr, int width, int height);
    [DllImport("xime_motion")] private static extern void xime_motion_mesh(int mw, int mh, float width, float height, float alpha, float direction, [Out] float[] verts);

    public static bool IsAvailable { get; } = NativeLibrary.TryLoad("xime_motion", typeof(SlowMotion).Assembly, null, out _);

    private readonly float[] _earlier = new float[(Mesh + 1) * (Mesh + 1) * 2];
    private readonly float[] _later = new float[(Mesh + 1) * (Mesh + 1) * 2];
    private ushort[]? _a, _b;
    private long _serial = -1;
    private int _w, _h;

    /// <summary>
    /// Draws the moment <paramref name="step"/> of the way from <paramref name="from"/> to <paramref name="to"/> into
    /// <paramref name="target"/> on the canvas.
    /// </summary>
    public void Draw(SKCanvas canvas, SKBitmap from, SKBitmap to, long serial, float step, SKRect target, byte alpha)
    {
        lock (Gate)
        {
            if (serial != _serial)
            {
                var unit = Math.Min(1f, MaxSide / (float)Math.Max(from.Width, from.Height));
                _w = Math.Max(16, (int)(from.Width * unit));
                _h = Math.Max(16, (int)(from.Height * unit));
                _a = Rgb565(from, _w, _h);
                _b = Rgb565(to, _w, _h);
                _serial = serial;
            }
            xime_motion_compute(_a!, _b!, _w, _h);
            xime_motion_mesh(Mesh, Mesh, _w, _h, step, 1f, _earlier);
            xime_motion_mesh(Mesh, Mesh, _w, _h, 1f - step, -1f, _later);
        }
        DrawWarped(canvas, from, _earlier, target, alpha);
        DrawWarped(canvas, to, _later, target, (byte)Math.Round(alpha * step));
    }

    private void DrawWarped(SKCanvas canvas, SKBitmap frame, float[] mesh, SKRect target, byte alpha)
    {
        var points = new SKPoint[(Mesh + 1) * (Mesh + 1)];
        var texture = new SKPoint[points.Length];
        for (int row = 0, i = 0; row <= Mesh; row++)
            for (var column = 0; column <= Mesh; column++, i++)
            {
                points[i] = new SKPoint(target.Left + mesh[i * 2] / _w * target.Width, target.Top + mesh[i * 2 + 1] / _h * target.Height);
                texture[i] = new SKPoint(column / (float)Mesh * frame.Width, row / (float)Mesh * frame.Height);
            }
        var indices = new ushort[Mesh * Mesh * 6];
        for (int row = 0, i = 0; row < Mesh; row++)
            for (var column = 0; column < Mesh; column++)
            {
                var p = (ushort)(row * (Mesh + 1) + column);
                var below = (ushort)(p + Mesh + 1);
                indices[i++] = p; indices[i++] = (ushort)(p + 1); indices[i++] = below;
                indices[i++] = (ushort)(p + 1); indices[i++] = (ushort)(below + 1); indices[i++] = below;
            }
        using var image = SKImage.FromBitmap(frame);
        using var shader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));
        using var paint = new SKPaint { Shader = shader, Color = SKColors.White.WithAlpha(alpha), IsAntialias = true };
        using var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, points, texture, null, indices);
        canvas.DrawVertices(vertices, SKBlendMode.Modulate, paint);
    }

    private static ushort[] Rgb565(SKBitmap source, int w, int h)
    {
        using var small = source.Resize(new SKImageInfo(w, h, SKColorType.Rgb565, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear))!;
        var bytes = small.GetPixelSpan();
        var pixels = new ushort[w * h];
        for (var y = 0; y < h; y++)
            MemoryMarshal.Cast<byte, ushort>(bytes.Slice(y * small.RowBytes, w * 2)).CopyTo(pixels.AsSpan(y * w, w));
        return pixels;
    }

    public void Dispose() { _a = _b = null; }
}
