using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace HIMAGINE.Shared;

public sealed record ExportOptions(int Width = 1280, int Height = 720, double Fps = 30.0, int Crf = 20);

/// <summary>
/// Renders the composition frame by frame (the same RenderFrame the preview uses) and pipes the RGBA frames into
/// ffmpeg for H.264, mixing the audio of every media clip at its timeline position into AAC.
/// </summary>
public static class VideoExporter
{
    public static async Task ExportAsync(CompositionSession session, string outPath, ExportOptions opt,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!MediaDecoder.IsAvailable) throw new InvalidOperationException("Export needs ffmpeg and ffprobe on PATH.");
        var duration = session.ExportDurationSeconds;
        var frames = Math.Max(1, (int)Math.Round(duration * opt.Fps));
        var w = opt.Width & ~1; var h = opt.Height & ~1; // yuv420p needs even sizes

        var audio = session.AudioMuted ? new List<ClipModel>()
            : session.Clips.Where(c => c.SourcePath is not null && MediaDecoder.Probe(c.SourcePath)?.HasAudio == true).ToList();
        // Mix the audio first into a temporary WAV. Feeding live audio inputs next to the piped video lets ffmpeg's
        // interleaving wait on one while we block writing the other, which deadlocks once a delayed clip starts.
        string? mixPath = null;
        if (audio.Count > 0)
        {
            mixPath = Path.Combine(Path.GetTempPath(), $"himagine-mix-{Guid.NewGuid():N}.wav");
            var aargs = new List<string> { "-v", "error", "-y" };
            var filter = new StringBuilder();
            for (var i = 0; i < audio.Count; i++)
            {
                var c = audio[i];
                aargs.AddRange(new[] { "-i", c.SourcePath! });
                var delayMs = (long)Math.Round(c.StartSec * 1000);
                filter.Append($"[{i}:a]atrim=start={F(c.SourceInSec)}:duration={F(c.DurationSec)},asetpts=PTS-STARTPTS,adelay={delayMs}:all=1[a{i}];");
            }
            for (var i = 0; i < audio.Count; i++) filter.Append($"[a{i}]");
            filter.Append($"amix=inputs={audio.Count}:normalize=0,apad,atrim=duration={F(duration)}[aout]");
            aargs.AddRange(new[] { "-filter_complex", filter.ToString(), "-map", "[aout]", "-ar", "48000", "-ac", "2", mixPath });
            await RunAsync(aargs, ct);
        }

        var args = new List<string> { "-v", "error", "-y",
            "-f", "rawvideo", "-pix_fmt", "rgba", "-s", $"{w}x{h}", "-r", F(opt.Fps), "-i", "-" };
        if (mixPath is not null) args.AddRange(new[] { "-i", mixPath });
        args.AddRange(new[] { "-map", "0:v" });
        if (mixPath is not null) args.AddRange(new[] { "-map", "1:a", "-c:a", "aac", "-b:a", "192k" });
        args.AddRange(new[] { "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", opt.Crf.ToString(CultureInfo.InvariantCulture),
            "-movflags", "+faststart", "-t", F(duration), outPath });

        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start ffmpeg.");
        var errTask = p.StandardError.ReadToEndAsync();
        var buf = new byte[w * h * 4];
        var streams = new Dictionary<ClipModel, SequentialFrames>();
        byte[]? Source(ClipModel clip, double _)
        {
            // Export walks forward in time, so each clip is read by one ffmpeg process at the export frame rate.
            if (!streams.TryGetValue(clip, out var st)) streams[clip] = st = new SequentialFrames(clip, w, h, opt.Fps);
            return st.Next();
        }
        try
        {
            await using var stdin = p.StandardInput.BaseStream;
            for (var f = 0; f < frames; f++)
            {
                ct.ThrowIfCancellationRequested();
                session.RenderFrame(f / opt.Fps, w, h, buf, frameSource: Source);
                await stdin.WriteAsync(buf, ct);
                progress?.Report((f + 1) / (double)frames);
            }
        }
        catch
        {
            try { if (!p.HasExited) p.Kill(); } catch { }
            throw;
        }
        finally
        {
            foreach (var st in streams.Values) st.Dispose();
            if (mixPath is not null) { try { File.Delete(mixPath); } catch { } }
        }
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed: " + (await errTask).Trim());
    }

    private static async Task RunAsync(List<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start ffmpeg.");
        var err = await p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException("ffmpeg audio mix failed: " + err.Trim());
    }

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Frames of one clip in order, from a single ffmpeg process; repeats the last frame if the source runs short.</summary>
    private sealed class SequentialFrames : IDisposable
    {
        private readonly Process? _p;
        private readonly Stream? _out;
        private byte[]? _last;
        private readonly int _size;

        public SequentialFrames(ClipModel clip, int w, int h, double fps)
        {
            _size = w * h * 4;
            var vf = $"scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:color=black,fps={F(fps)}";
            var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var a in new[] { "-v", "error", "-ss", F(clip.SourceInSec), "-i", clip.SourcePath!, "-t", F(clip.DurationSec),
                         "-an", "-vf", vf, "-f", "rawvideo", "-pix_fmt", "rgba", "-" })
                psi.ArgumentList.Add(a);
            try
            {
                _p = Process.Start(psi);
                _ = _p?.StandardError.ReadToEndAsync();
                _out = _p?.StandardOutput.BaseStream;
            }
            catch { _p = null; }
        }

        public byte[]? Next()
        {
            if (_out is null) return _last;
            var frame = new byte[_size];
            var read = 0;
            while (read < _size)
            {
                var n = _out.Read(frame, read, _size - read);
                if (n == 0) return _last;
                read += n;
            }
            return _last = frame;
        }

        public void Dispose()
        {
            try { if (_p is { HasExited: false }) _p.Kill(); } catch { }
            _p?.Dispose();
        }
    }
}
