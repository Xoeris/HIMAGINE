using SkiaSharp;

namespace HIMAGINE.Shared;

/// <summary>
/// Draws the timeline at a moment onto a canvas: the main clip, then the layers in order, then the colour grade. The
/// preview and the export are the same code at different sizes. Not thread safe: one instance per thread.
/// </summary>
public sealed class Compositor : IDisposable
{
    /// <summary>Short side of the canvas that text is sized for.</summary>
    public const float Reference = 1080;

    private readonly Dictionary<long, (string Key, FrameStream Stream, SlowMotion Slow)> _videos = new();
    private readonly Dictionary<string, SKBitmap?> _pictures = new();

    public int Width { get; }
    public int Height { get; }

    public Compositor(int width, int height)
    {
        Width = width;
        Height = height;
    }

    public static (int Width, int Height) CanvasSize(bool portrait) => portrait ? (1080, 1920) : (1920, 1080);

    /// <summary>
    /// The size of an item on a canvas: media fits inside it at scale 1, text keeps its size relative to a 1080 canvas.
    /// </summary>
    public static (float W, float H) SizeOnCanvas(bool text, float contentW, float contentH, float canvasW, float canvasH, float scale)
    {
        if (contentW <= 0 || contentH <= 0) return (0, 0);
        var unit = text ? Math.Min(canvasW, canvasH) / Reference : Math.Min(canvasW / contentW, canvasH / contentH);
        return (contentW * unit * scale, contentH * unit * scale);
    }

    /// <summary>Pixel size of an item's content, for hit testing and snapping. Null if its file cannot be read.</summary>
    public static (float W, float H)? ContentSize(Timeline t, long id)
    {
        if (t.Clips.FirstOrDefault(c => c.Id == id) is { } c)
            return Media.Probe(c.Uri) is { } i ? (i.Width, i.Height) : null;
        if (t.Layers.FirstOrDefault(l => l.Id == id) is not { } l) return null;
        if (l.Kind == LayerKind.TEXT)
        {
            var (_, w, h) = MeasureText(l.Text);
            return (w, h);
        }
        return Media.Probe(l.Uri) is { } m ? (m.Width, m.Height) : null;
    }

    /// <param name="preview">Replaces one item's placement, while it is being dragged.</param>
    public void Render(SKCanvas canvas, Timeline t, long ms, (long Id, Xform Transform)? preview = null)
    {
        canvas.Clear(SKColors.Black);
        var graded = t.Grade is { IsNeutral: false } g ? g : null;
        if (graded is not null)
        {
            using var paint = new SKPaint { ColorFilter = Filter(graded) };
            canvas.SaveLayer(paint);
        }
        var used = new HashSet<long>();
        if (t.ClipAt(ms) is var (clip, offset))
        {
            var transform = preview?.Id == clip.Id ? preview.Value.Transform : clip.TransformAt(offset);
            // Split halves share a stream, so playing across the cut does not restart the decoder.
            DrawVideo(canvas, 0, clip.Uri, (clip.SourceInMs + offset * (double)clip.Speed) / 1000.0, transform, clip.Smooth && clip.Speed < 1);
            used.Add(0);
        }
        foreach (var l in t.Layers)
        {
            if (l.Hidden || ms < l.StartMs || ms >= l.StartMs + l.DurationMs) continue;
            var transform = preview?.Id == l.Id ? preview.Value.Transform : l.Transform;
            switch (l.Kind)
            {
                case LayerKind.TEXT: DrawText(canvas, l.Text, l.Color, transform); break;
                case LayerKind.IMAGE:
                    if (Picture(l.Uri) is { } picture)
                        Place(canvas, false, picture.Width, picture.Height, transform, (rect, alpha) => DrawBitmap(canvas, picture, rect, alpha));
                    break;
                case LayerKind.VIDEO:
                    DrawVideo(canvas, l.Id, l.Uri, (l.SourceInMs + ms - l.StartMs) / 1000.0, transform, false);
                    used.Add(l.Id);
                    break;
            }
        }
        if (graded is not null)
        {
            canvas.Restore();
            DrawVignette(canvas, graded.Vignette);
        }
        foreach (var id in _videos.Keys.Where(k => !used.Contains(k)).ToList()) Drop(id);
    }

    private void DrawVideo(SKCanvas canvas, long slot, string uri, double sourceSec, Xform transform, bool smooth)
    {
        if (Media.Probe(uri) is not { HasVideo: true } info) return;
        if (!_videos.TryGetValue(slot, out var v) || v.Key != uri)
        {
            Drop(slot);
            v = (uri, new FrameStream(info, Width, Height), new SlowMotion());
            _videos[slot] = v;
        }
        if (v.Stream.At(sourceSec) is not var (frame, next, between)) return;
        Place(canvas, false, info.Width, info.Height, transform, (rect, alpha) =>
        {
            if (smooth && next is not null && between > 0.01f && SlowMotion.IsAvailable)
                v.Slow.Draw(canvas, frame, next, v.Stream.Serial, between, rect, alpha);
            else
                DrawBitmap(canvas, frame, rect, alpha);
        });
    }

    private void Drop(long slot)
    {
        if (!_videos.Remove(slot, out var v)) return;
        v.Stream.Dispose();
        v.Slow.Dispose();
    }

    private void Place(SKCanvas canvas, bool text, float contentW, float contentH, Xform t, Action<SKRect, byte> draw)
    {
        var (w, h) = SizeOnCanvas(text, contentW, contentH, Width, Height, t.Scale);
        canvas.Save();
        canvas.Translate(Width * (0.5f + t.X), Height * (0.5f + t.Y));
        canvas.RotateDegrees(t.Rotation);
        draw(new SKRect(-w / 2, -h / 2, w / 2, h / 2), (byte)Math.Round(Math.Clamp(t.Opacity, 0, 1) * 255));
        canvas.Restore();
    }

    private static void DrawBitmap(SKCanvas canvas, SKBitmap bitmap, SKRect rect, byte alpha)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(alpha), IsAntialias = true };
        canvas.DrawImage(image, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
    }

    public SKBitmap? Picture(string uri)
    {
        if (!_pictures.TryGetValue(uri, out var bitmap))
            _pictures[uri] = bitmap = File.Exists(uri) ? SKBitmap.Decode(uri) : null;
        return bitmap;
    }

    // ---- text -------------------------------------------------------------------------------------------------------

    private const float TextSize = 84, MaxTextWidth = 1000, Padding = 20;

    private static SKFont TitleFont() => new(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), TextSize) { Edging = SKFontEdging.Antialias };

    /// <summary>The wrapped lines of a title and the size of the box around them.</summary>
    private static (List<string> Lines, float Width, float Height) MeasureText(string text)
    {
        using var font = TitleFont();
        var lines = new List<string>();
        foreach (var paragraph in (text.Length == 0 ? " " : text).Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' '))
            {
                var longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && font.MeasureText(longer) > MaxTextWidth) { lines.Add(line); line = word; }
                else line = longer;
            }
            // A single word wider than the box is cut where it overflows.
            while (line.Length > 1 && font.MeasureText(line) > MaxTextWidth)
            {
                var n = line.Length - 1;
                while (n > 1 && font.MeasureText(line[..n]) > MaxTextWidth) n--;
                lines.Add(line[..n]);
                line = line[n..];
            }
            lines.Add(line);
        }
        var widest = Math.Min(MaxTextWidth, lines.Max(l => font.MeasureText(l)));
        return (lines, MathF.Ceiling(widest) + 2 + Padding * 2, lines.Count * font.Spacing + Padding * 2);
    }

    private void DrawText(SKCanvas canvas, string text, int argb, Xform transform)
    {
        var (lines, w, h) = MeasureText(text);
        Place(canvas, true, w, h, transform, (rect, alpha) =>
        {
            var color = new SKColor(unchecked((uint)argb));
            // A dark shadow keeps light text readable on any picture, a light one does the same for black text.
            var dark = color.Red + color.Green + color.Blue < 150;
            using var shadow = SKImageFilter.CreateDropShadow(0, 3, 4, 4, (dark ? SKColors.White : SKColors.Black).WithAlpha(0xAA));
            using var paint = new SKPaint { Color = color.WithAlpha((byte)(color.Alpha * alpha / 255)), IsAntialias = true, ImageFilter = shadow };
            using var font = TitleFont();
            canvas.Save();
            canvas.Translate(rect.Left, rect.Top);
            canvas.Scale(rect.Width / w, rect.Height / h);
            var y = Padding - font.Metrics.Ascent;
            foreach (var line in lines)
            {
                canvas.DrawText(line, w / 2, y, SKTextAlign.Center, font, paint);
                y += font.Spacing;
            }
            canvas.Restore();
        });
    }

    // ---- grade ------------------------------------------------------------------------------------------------------

    private static SKColorFilter Filter(Grade g)
    {
        var gain = MathF.Pow(2, g.Exposure) * g.Contrast;
        var lift = 0.5f * (1 - g.Contrast);
        float r = gain * (1 + 0.2f * g.Temperature), gr = gain, b = gain * (1 - 0.2f * g.Temperature);
        float s = g.Saturation, ir = 0.2126f * (1 - s), ig = 0.7152f * (1 - s), ib = 0.0722f * (1 - s);
        return SKColorFilter.CreateColorMatrix(new[]
        {
            (ir + s) * r, ig * gr, ib * b, 0, lift,
            ir * r, (ig + s) * gr, ib * b, 0, lift,
            ir * r, ig * gr, (ib + s) * b, 0, lift,
            0, 0, 0, 1, 0,
        });
    }

    private void DrawVignette(SKCanvas canvas, float amount)
    {
        if (amount <= 0) return;
        using var shader = SKShader.CreateRadialGradient(new SKPoint(Width / 2f, Height / 2f),
            MathF.Sqrt(Width * Width + Height * Height) / 2f,
            new[] { SKColors.Transparent, SKColors.Transparent, SKColors.Black.WithAlpha((byte)(Math.Min(1, amount) * 220)) },
            new[] { 0f, 0.45f, 1f }, SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(0, 0, Width, Height, paint);
    }

    public void Dispose()
    {
        foreach (var id in _videos.Keys.ToList()) Drop(id);
        foreach (var p in _pictures.Values) p?.Dispose();
        _pictures.Clear();
    }
}
