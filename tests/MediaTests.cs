using System.Diagnostics;
using HIMAGINE.Shared;
using SkiaSharp;
using Xunit;

namespace HIMAGINE.Tests;

/// <summary>Generated media: a 3 s red clip with a 440 Hz tone, a 2 s clip of a box moving right, and a 2 s tone.</summary>
public sealed class MediaFixture : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("himagine-tests-").FullName;
    public string Red => Path.Combine(Dir, "red.mp4");
    public string Box => Path.Combine(Dir, "box.mp4");
    public string Tone => Path.Combine(Dir, "tone.wav");

    public MediaFixture()
    {
        Ffmpeg("-f", "lavfi", "-i", "color=c=red:size=640x360:rate=30", "-f", "lavfi", "-i", "sine=frequency=440", "-t", "3", "-shortest", "-pix_fmt", "yuv420p", Red);
        Ffmpeg("-f", "lavfi", "-i", "color=c=0x202020:size=640x360:rate=30:d=2", "-f", "lavfi", "-i", "testsrc2=size=96x96:rate=30:d=2",
            "-filter_complex", "[1]select=eq(n\\,0),loop=loop=-1:size=1,setpts=N/30/TB[b];[0][b]overlay=x='40+t*220':y=130:shortest=1", "-t", "2", "-pix_fmt", "yuv420p", Box);
        Ffmpeg("-f", "lavfi", "-i", "sine=frequency=220", "-t", "2", Tone);
    }

    public static void Ffmpeg(params string[] args)
    {
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-y" }.Concat(args)) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException(err);
    }

    public VideoClip Clip(long id, string path)
    {
        var i = Media.Probe(path)!;
        return new VideoClip(id, path, Path.GetFileName(path), 0, i.DurationMs, i.DurationMs);
    }

    public Timeline Main(params VideoClip[] clips) => Timeline.Empty with { Clips = clips };

    public void Dispose() => Directory.Delete(Dir, true);
}

public sealed class MediaTests : IClassFixture<MediaFixture>
{
    private readonly MediaFixture _m;
    public MediaTests(MediaFixture m) => _m = m;

    private static SKBitmap Frame(Timeline t, long ms)
    {
        using var compositor = new Compositor(640, 360);
        var bitmap = new SKBitmap(640, 360);
        using var canvas = new SKCanvas(bitmap);
        compositor.Render(canvas, t, ms);
        return bitmap;
    }

    [Fact]
    public void ProbeReadsSizeLengthAndStreams()
    {
        var info = Media.Probe(_m.Red)!;
        Assert.True(info.HasVideo && info.HasAudio && !info.IsStill);
        Assert.Equal((640, 360), (info.Width, info.Height));
        Assert.InRange(info.DurationMs, 2900, 3100);
        Assert.False(Media.Probe(_m.Tone)!.HasVideo);
    }

    [Fact]
    public void MainClipTransformAndTextAreComposited()
    {
        var clip = _m.Clip(1, _m.Red) with { Transform = new Xform(Scale: 0.5f) };
        using (var plain = Frame(_m.Main(clip), 1000))
        {
            Assert.True(plain.GetPixel(320, 180).Red > 200);
            Assert.True(plain.GetPixel(20, 20).Red < 20);
        }
        var text = new Layer(2, LayerKind.TEXT, "Text", 500, 1000, Text: "WWWW", Color: unchecked((int)0xFF00FF00), Transform: new Xform(Y: -0.35f, Scale: 1.5f));
        var t = _m.Main(clip) with { Layers = new[] { text } };
        int Green(SKBitmap b) => b.Pixels.Count(p => p.Green > 200 && p.Red < 80);
        using var during = Frame(t, 1000);
        using var after = Frame(t, 2000);
        Assert.True(Green(during) > 100);
        Assert.Equal(0, Green(after));
    }

    [Fact]
    public void SlowMotionMakesNewInBetweenFrames()
    {
        Assert.True(SlowMotion.IsAvailable);
        var clip = _m.Clip(1, _m.Box) with { Speed = 0.25f, DurationMs = 8000 };
        // The left edge of the box: the first column that differs from the grey background on the box's middle row.
        int Edge(SKBitmap b) => Enumerable.Range(0, 640).First(x => { var p = b.GetPixel(x, 178); return Math.Abs(p.Red - 32) + Math.Abs(p.Green - 32) + Math.Abs(p.Blue - 32) > 60; });
        List<byte[]> Render(bool smooth)
        {
            using var compositor = new Compositor(640, 360);
            using var bitmap = new SKBitmap(640, 360);
            using var canvas = new SKCanvas(bitmap);
            var frames = new List<byte[]>();
            // Four output frames per source frame.
            for (var i = 0; i < 12; i++)
            {
                compositor.Render(canvas, _m.Main(clip with { Smooth = smooth }), 2000 + i * 1000 / 30);
                canvas.Flush();
                frames.Add(bitmap.Bytes);
            }
            return frames;
        }
        int Distinct(List<byte[]> f) => f.Zip(f.Skip(1)).Count(p => !p.First.AsSpan().SequenceEqual(p.Second));
        Assert.InRange(Distinct(Render(false)), 1, 4);
        Assert.True(Distinct(Render(true)) >= 9);
        using var early = Frame(_m.Main(clip), 2000);
        using var later = Frame(_m.Main(clip), 4000);
        Assert.True(Edge(later) > Edge(early) + 60);
    }

    [Fact]
    public void EditsSplitSpeedAndUndoableValues()
    {
        var t = _m.Main(_m.Clip(1, _m.Red));
        var split = Edits.Split(t, null, 1000)!.Value;
        Assert.Equal(new long[] { 1000, t.TotalMs - 1000 }, split.Timeline.Clips.Select(c => c.DurationMs));
        Assert.Equal(1000, split.Timeline.Clips[1].SourceInMs);
        Assert.Null(Edits.Split(t, null, 20));

        var slow = Edits.SetSpeed(t, 1, 0.5f, true);
        Assert.Equal(t.TotalMs * 2, slow.TotalMs);
        Assert.Equal(500, slow.Clips[0].SourceAt(1000));
        // Splitting a slowed clip cuts the source where the picture is.
        Assert.Equal(1000, Edits.Split(slow, null, 2000)!.Value.Timeline.Clips[1].SourceInMs);

        var copy = Edits.Duplicate(t, 1)!.Value;
        Assert.Equal(2, copy.Timeline.Clips.Count);
        Assert.Empty(Edits.Delete(t, 1).Clips);
    }

    [Fact]
    public void ProjectsRoundTripAndReadAndroidJson()
    {
        var library = new Library(Path.Combine(_m.Dir, "projects"));
        var t = _m.Main(_m.Clip(1, _m.Red) with { Speed = 2, Transform = new Xform(0.1f, 0.2f, 1.5f, 45, 0.5f) }) with
        {
            Layers = new[] { new Layer(2, LayerKind.TEXT, "Text", 0, 1000, Text: "Hi") },
            Audio = new[] { new AudioClip(3, _m.Tone, "tone", 0, 0, 2000, 2000, Voice: true) },
        };
        library.Save("a", Project.From("Mine", true, false, t));
        var back = library.Load("a")!;
        Assert.Equal(t.Clips[0], back.Clips[0]);
        Assert.Equal(t.Layers[0], back.Layers[0]);
        Assert.Equal(t.Audio[0], back.Audio[0]);
        Assert.Single(library.List());

        var android = """{"version":1,"name":"n","saved":false,"portrait":true,"clips":[{"id":1,"uri":"content://x","name":"v","in":0,"duration":5,"sourceDuration":5,"muted":false,"volume":1,"transform":{"x":0,"y":0,"scale":1,"rotation":0,"opacity":1},"speed":0.5,"smooth":true}],"audio":[],"layers":[]}""";
        Assert.Equal(0.5f, Project.FromJson(android)!.Clips[0].Speed);
    }

    [Fact]
    public void MagnetSnapsCentreEdgeAndAngle()
    {
        var r = Snap.Apply(new Xform(0.004f, 0, 1.02f, 43), 960, 540, 1920, 1080, 12);
        Assert.Equal(45, r.Transform.Rotation);
        Assert.Equal(1, r.Transform.Scale);
        Assert.Equal(0, r.Transform.X);
        // A half-size item whose left edge is 5 px short of the canvas edge.
        var edge = Snap.Apply(new Xform(-(960 - 480 - 5) / 1920f, 0.3f, 0.5f), 960, 540, 1920, 1080, 12);
        Assert.Equal(0f, edge.GuideX);
    }

    [Fact]
    public async Task ExportHasPictureSoundAndTheSlowedLength()
    {
        var t = Edits.SetSpeed(_m.Main(_m.Clip(1, _m.Red)), 1, 0.5f, true) with
        {
            Audio = new[] { new AudioClip(2, _m.Tone, "tone", 1000, 0, 2000, 2000) },
        };
        var path = Path.Combine(_m.Dir, "out.mp4");
        var reported = 0.0;
        await Exporter.ExportAsync(t, false, path, new Progress<double>(p => reported = p));
        var info = Media.Probe(path)!;
        Assert.True(info.HasVideo && info.HasAudio);
        Assert.Equal((1920, 1080), (info.Width, info.Height));
        Assert.InRange(info.DurationMs, t.TotalMs - 150, t.TotalMs + 150);
        using var frame = Frame(_m.Main(_m.Clip(3, path)), 5000);
        Assert.True(frame.GetPixel(320, 180).Red > 180);
    }
}
