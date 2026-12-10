using System.Diagnostics;
using System.Globalization;
using HIMAGINE.Shared;
using Xunit;

namespace HIMAGINE.Tests;

/// <summary>Generated media shared by the tests: a 3 s 320x240 red clip with a 440 Hz tone and a 2 s 220 Hz tone.</summary>
public sealed class MediaFixture : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("himagine-tests-").FullName;
    public string RedClip => Path.Combine(Dir, "red.mp4");
    public string Tone => Path.Combine(Dir, "tone.wav");

    public MediaFixture()
    {
        Ffmpeg("-f", "lavfi", "-i", "color=c=red:size=320x240:rate=30", "-f", "lavfi", "-i", "sine=frequency=440", "-t", "3", "-shortest", "-pix_fmt", "yuv420p", RedClip);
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

    public static Dictionary<string, string> Probe(string path)
    {
        var psi = new ProcessStartInfo("ffprobe") { UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var a in new[] { "-v", "error", "-show_entries", "format=duration:stream=codec_type,codec_name,width,height", "-of", "default=noprint_wrappers=1", path })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var result = new Dictionary<string, string>();
        foreach (var line in p.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = line.Split('=', 2);
            if (kv.Length == 2) result[kv[0] + (result.ContainsKey(kv[0]) ? "2" : "")] = kv[1].Trim();
        }
        p.WaitForExit();
        return result;
    }

    public void Dispose() { try { Directory.Delete(Dir, true); } catch { } }
}

public sealed class MediaTests : IClassFixture<MediaFixture>
{
    private readonly MediaFixture _m;
    public MediaTests(MediaFixture m) => _m = m;

    [Fact]
    public void ProbeReadsDurationAndStreams()
    {
        var v = MediaDecoder.Probe(_m.RedClip)!;
        Assert.True(v.HasVideo && v.HasAudio);
        Assert.Equal(320, v.Width);
        Assert.InRange(v.DurationSec, 2.9, 3.1);
        var a = MediaDecoder.Probe(_m.Tone)!;
        Assert.False(a.HasVideo);
        Assert.InRange(a.DurationSec, 1.9, 2.1);
        Assert.Null(MediaDecoder.Probe(Path.Combine(_m.Dir, "missing.mp4")));
    }

    [Fact]
    public void DecodesRedFrameLetterboxed()
    {
        var f = MediaDecoder.DecodeFrame(_m.RedClip, 1.0, 160, 90)!;
        Assert.Equal(160 * 90 * 4, f.Length);
        var c = (45 * 160 + 80) * 4; // centre: red picture
        Assert.True(f[c] > 200 && f[c + 1] < 60 && f[c + 2] < 60);
        Assert.True(f[(45 * 160 + 2) * 4] < 30); // 4:3 into 16:9 pads the sides with black
        Assert.True(MediaDecoder.TryGetCachedFrame(_m.RedClip, 1.0, 160, 90, out _));
    }

    [Fact]
    public void AudioPeaksFollowTheSignal()
    {
        var peaks = MediaDecoder.AudioPeaks(_m.Tone, 8)!;
        Assert.Equal(8, peaks.Length);
        Assert.All(peaks, p => Assert.InRange(p, 0.08, 0.2)); // ffmpeg's sine source is 1/8 full scale
    }

    [Fact]
    public void SplitKeepsTheSourceOffset()
    {
        using var s = new CompositionSession(640, 360, 30, seedDemo: false);
        s.ImportMedia(_m.RedClip);
        Assert.True(s.SplitAt(1.25));
        var right = s.Clips.Single(c => c.StartSec > 1);
        Assert.Equal(1.25, right.SourceInSec, 3);
        Assert.Equal(2.5, s.ActiveMediaAt(2.5)!.Value.SourceSec, 3); // 2.5 on the timeline is 2.5 s into the source
    }

    [Fact]
    public async Task ExportWritesH264AndAacWithTheTimelineLength()
    {
        using var s = new CompositionSession(640, 360, 30, seedDemo: false);
        s.ImportMedia(_m.RedClip);   // video 0..3 s
        s.ImportMedia(_m.Tone);      // audio track 0..2 s
        var output = Path.Combine(_m.Dir, "out.mp4");
        double last = 0;
        await VideoExporter.ExportAsync(s, output, new ExportOptions(320, 180, 15), new Progress<double>(p => last = p));

        var info = MediaFixture.Probe(output);
        Assert.Equal("h264", info["codec_name"]);
        Assert.Equal("aac", info["codec_name2"]);
        Assert.InRange(double.Parse(info["duration"], CultureInfo.InvariantCulture), 2.8, 3.3);

        // The exported picture is the imported red clip, not a placeholder block.
        var frame = MediaDecoder.DecodeFrame(output, 1.5, 32, 18)!;
        var c = (9 * 32 + 16) * 4;
        Assert.True(frame[c] > 180 && frame[c + 1] < 80, $"centre pixel {frame[c]},{frame[c + 1]},{frame[c + 2]}");
    }

    [Fact]
    public async Task MutedExportHasNoAudio()
    {
        using var s = new CompositionSession(640, 360, 30, seedDemo: false);
        s.ImportMedia(_m.RedClip);
        s.SetAudioMuted(true);
        var output = Path.Combine(_m.Dir, "muted.mp4");
        await VideoExporter.ExportAsync(s, output, new ExportOptions(320, 180, 15));
        Assert.False(MediaFixture.Probe(output).ContainsKey("codec_name2"));
    }

    [Fact]
    public async Task ExportWithLateStartingClipsFinishes()
    {
        // Regression: clips that start late used to deadlock ffmpeg when audio was fed live beside the piped video.
        using var s = new CompositionSession(640, 360, 30, seedDemo: false);
        s.ImportMedia(_m.Tone);      // audio 0..2 s
        s.ImportMedia(_m.Tone);      // audio 2..4 s
        s.ImportMedia(_m.RedClip);   // video 0..3 s
        s.ImportMedia(_m.RedClip);   // video 3..6 s, its audio starts at 3 s
        var output = Path.Combine(_m.Dir, "late.mp4");
        var export = VideoExporter.ExportAsync(s, output, new ExportOptions(160, 90, 10));
        Assert.Same(export, await Task.WhenAny(export, Task.Delay(TimeSpan.FromSeconds(60))));
        await export;
        var info = MediaFixture.Probe(output);
        Assert.InRange(double.Parse(info["duration"], CultureInfo.InvariantCulture), 5.8, 6.3);
    }
}
