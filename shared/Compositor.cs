using HLIB.Imaging;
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

    /// <summary>Last pictures of items that a transition comes from.</summary>
    private readonly Dictionary<string, SKImage> _frozen = new();
    private static readonly Lazy<SKRuntimeEffect>[] TransitionEffects = Enumerable.Range(Transition.Fade, Transition.Slicer)
        .Select(effect => new Lazy<SKRuntimeEffect>(() => SKRuntimeEffect.CreateShader(Transition.Sksl(effect), out var error)
            ?? throw new InvalidOperationException("Transition shader: " + error))).ToArray();

    /// <summary>Set by the preview: transitions are worked out at a third of the size so they keep up with playback.</summary>
    public bool Draft { get; init; }

    /// <summary>Makes in-between frames from motion wherever a video has fewer frames than are being drawn.</summary>
    public bool OpticalFlow { get; init; }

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
            var index = 0;
            while (index < t.Clips.Count - 1 && t.Clips[index].Id != clip.Id) index++;
            var previous = index > 0 ? t.Clips[index - 1] : null;
            var next = index + 1 < t.Clips.Count ? t.Clips[index + 1] : null;
            WithEffects(canvas, clip.Fx, offset, clip.DurationMs, previous?.DurationMs ?? 0, Between(next?.Fx), next?.DurationMs ?? 0,
                target => DrawVideo(target, 0, clip.Uri, (clip.SourceInMs + offset * (double)clip.Speed) / 1000.0, transform, OpticalFlow || (clip.Smooth && clip.Speed < 1)),
                () => previous is null ? null : FrozenClip(previous, previous.DurationMs - 1),
                () => next is null ? null : FrozenClip(next, 0));
            used.Add(0);
        }
        foreach (var l in t.Layers)
        {
            if (l.Hidden || ms < l.StartMs || ms >= l.StartMs + l.DurationMs) continue;
            var transform = preview?.Id == l.Id ? preview.Value.Transform : l.Transform;
            if (l.Kind == LayerKind.VIDEO) used.Add(l.Id);
            var before = t.Layers.FirstOrDefault(o => o.Id != l.Id && !o.Hidden && Math.Abs(o.StartMs + o.DurationMs - l.StartMs) <= 100);
            var after = t.Layers.FirstOrDefault(o => o.Id != l.Id && !o.Hidden && Between(o.Fx) != 0 && Math.Abs(l.StartMs + l.DurationMs - o.StartMs) <= 100);
            WithEffects(canvas, l.Fx, ms - l.StartMs, l.DurationMs, before?.DurationMs ?? 0, Between(after?.Fx), after?.DurationMs ?? 0,
                target => DrawLayer(target, l, ms, transform),
                () => before is null ? null : FrozenLayer(before, before.DurationMs - 1),
                () => after is null ? null : FrozenLayer(after, 0));
        }
        if (graded is not null)
        {
            canvas.Restore();
            DrawVignette(canvas, graded.Vignette);
        }
        foreach (var id in _videos.Keys.Where(k => !used.Contains(k)).ToList()) Drop(id);
    }

    private void DrawLayer(SKCanvas canvas, Layer l, long ms, Xform transform)
    {
        switch (l.Kind)
        {
            case LayerKind.TEXT: DrawText(canvas, l.Text, l.Color, transform); break;
            case LayerKind.IMAGE:
                if (Picture(l.Uri) is { } picture)
                    Place(canvas, false, picture.Width, picture.Height, transform, (rect, alpha) => DrawBitmap(canvas, picture, rect, alpha));
                break;
            case LayerKind.VIDEO:
                DrawVideo(canvas, l.Id, l.Uri, (l.SourceInMs + ms - l.StartMs) / 1000.0, transform, OpticalFlow);
                break;
        }
    }

    // ---- transitions ------------------------------------------------------------------------------------------------

    private static int Between(int[]? fx) => fx is { Length: 3 } ? fx[0] : 0;

    /// <summary>Draws an item, through HLIB.Imaging.Transition while one of its effects is running.</summary>
    private void WithEffects(SKCanvas canvas, int[]? fx, long offset, long length, long previousLength, int next, long nextLength,
        Action<SKCanvas> draw, Func<SKImage?> previous, Func<SKImage?> following)
    {
        var own = fx is { Length: 3 } ? fx : new[] { 0, 0, 0 };
        var phase = Transition.At(offset, length, own[0], previousLength, own[1], own[2], next, nextLength);
        if (phase.Role == Transition.RoleNone)
        {
            draw(canvas);
            return;
        }
        using var item = Offscreen(draw);
        var (from, to) = phase.Role switch
        {
            Transition.RoleOut => (item, null),
            Transition.RoleBetweenNext => (item, following()),
            Transition.RoleBetween => (previous(), item),
            _ => ((SKImage?)null, (SKImage?)item),
        };
        DrawTransition(canvas, from, to, phase.Effect, phase.Progress);
    }

    private SKImage FrozenClip(VideoClip clip, long offset) =>
        Frozen($"{clip.Uri}|{clip.SourceAt(offset)}|{clip.TransformAt(offset)}",
            target => DrawStill(target, clip.Uri, clip.SourceAt(offset) / 1000.0, clip.TransformAt(offset)));

    private SKImage FrozenLayer(Layer l, long offset) => Frozen($"{l}|{offset}", target =>
    {
        if (l.Kind == LayerKind.VIDEO) DrawStill(target, l.Uri, (l.SourceInMs + offset) / 1000.0, l.Transform);
        else DrawLayer(target, l, l.StartMs + offset, l.Transform);
    });

    private SKImage Offscreen(Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        draw(surface.Canvas);
        return surface.Snapshot();
    }

    private SKImage Frozen(string key, Action<SKCanvas> draw)
    {
        if (_frozen.TryGetValue(key, out var image)) return image;
        if (_frozen.Count > 8) ClearFrozen();
        return _frozen[key] = Offscreen(draw);
    }

    private void ClearFrozen()
    {
        foreach (var i in _frozen.Values) i.Dispose();
        _frozen.Clear();
    }

    /// <summary>One frame of a video, from its own decoder so the playing one is not moved.</summary>
    private void DrawStill(SKCanvas canvas, string uri, double sourceSec, Xform transform)
    {
        if (Media.Probe(uri) is not { HasVideo: true } info) return;
        using var stream = new FrameStream(info, Width, Height);
        if (stream.At(sourceSec) is not var (frame, _, _)) return;
        Place(canvas, false, info.Width, info.Height, transform, (rect, alpha) => DrawBitmap(canvas, frame, rect, alpha));
    }

    private void DrawTransition(SKCanvas canvas, SKImage? from, SKImage? to, int effect, float progress)
    {
        var scale = Draft && Math.Min(Width, Height) >= 720 ? 3 : 1;
        int width = Width / scale, height = Height / scale;
        var shader = TransitionEffects[Math.Clamp(effect, Transition.Fade, Transition.Slicer) - 1].Value;
        var v = Transition.Uniforms(effect, progress, width, height);
        var uniforms = new SKRuntimeEffectUniforms(shader)
        {
            ["uSize"] = new[] { (float)width, height },
            ["uEffect"] = v[0],
            ["uProgress"] = v[1],
            ["uHole"] = new[] { v[2], v[3], v[4], v[5] },
            ["uTime"] = v[6],
            ["uTint"] = new[] { v[7], v[8], v[9] },
        };
        using var empty = from is null || to is null ? Offscreen(_ => { }) : null;
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        var shrink = SKMatrix.CreateScale((float)width / Width, (float)height / Height);
        using var a = (from ?? empty!).ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, sampling, shrink);
        using var b = (to ?? empty!).ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, sampling, shrink);
        var children = new SKRuntimeEffectChildren(shader) { ["uFrom"] = a, ["uTo"] = b };
        using var result = shader.ToShader(uniforms, children);
        // Skia runs the shader on one CPU core, so the frame is cut into strips that are drawn side by side.
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var pixels = new SKBitmap(info);
        var strips = Math.Clamp(Environment.ProcessorCount, 1, height);
        var start = pixels.GetPixels();
        Parallel.For(0, strips * 2, i =>
        {
            int top = height * i / (strips * 2), bottom = height * (i + 1) / (strips * 2);
            if (bottom <= top) return;
            using var strip = SKSurface.Create(info.WithSize(width, bottom - top), start + top * info.RowBytes, info.RowBytes);
            strip.Canvas.Clear(SKColors.Transparent);
            strip.Canvas.Translate(0, -top);
            using var paint = new SKPaint { Shader = result };
            strip.Canvas.DrawRect(0, 0, width, height, paint);
        });
        using var image = SKImage.FromBitmap(pixels);
        canvas.DrawImage(image, new SKRect(0, 0, Width, Height), new SKSamplingOptions(SKFilterMode.Linear));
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
        // An enlarged picture is resampled with Catmull-Rom, which keeps its edges crisp.
        var sampling = rect.Width > bitmap.Width * 1.02f
            ? new SKSamplingOptions(SKCubicResampler.CatmullRom)
            : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        canvas.DrawImage(image, rect, sampling, paint);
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
        ClearFrozen();
        foreach (var p in _pictures.Values) p?.Dispose();
        _pictures.Clear();
    }
}
