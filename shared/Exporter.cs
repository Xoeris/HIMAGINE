using HLIB.Imaging;
using SkiaSharp;

namespace HIMAGINE.Shared;

/// <summary>Writes the timeline to an H.264 and AAC MP4: composited frames are piped into ffmpeg next to the mix.</summary>
public static class Exporter
{
    public static async Task ExportAsync(Timeline timeline, bool portrait, string outPath,
        IProgress<double>? progress = null, CancellationToken ct = default, ExportOptions? options = null)
    {
        options ??= new ExportOptions();
        var fps = options.FrameRate;
        if (!Media.IsAvailable) throw new InvalidOperationException("Export needs ffmpeg and ffprobe on PATH.");
        if (timeline.Clips.Count == 0) throw new InvalidOperationException("Add a video first.");
        var (w, h) = Editing.Size(options.ShortSide, portrait);
        var total = timeline.TotalMs;
        var frames = Math.Max(1, (int)Math.Round(total * fps / 1000.0));
        // The mix goes to a file first: two live inputs can leave ffmpeg waiting on one while we block on the other.
        var mix = Path.Combine(Path.GetTempPath(), $"himagine-mix-{Guid.NewGuid():N}.wav");
        // Written beside the target and moved into place, so a cancelled export leaves any older file alone.
        var partial = outPath + ".part.mp4";
        try
        {
            var mixArgs = AudioMix.Arguments(AudioMix.Of(timeline), 0, total);
            if (mixArgs is not null)
            {
                mixArgs.Add(mix);
                using var m = Media.Start("ffmpeg", mixArgs);
                var mixError = m.StandardError.ReadToEndAsync(ct);
                await m.WaitForExitAsync(ct);
                if (m.ExitCode != 0) throw new InvalidOperationException("Mixing the sound failed: " + (await mixError).Trim());
            }
            var args = new List<string> { "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "bgra", "-s", $"{w}x{h}", "-r", $"{fps}", "-i", "-" };
            if (mixArgs is not null) args.AddRange(new[] { "-i", mix, "-map", "0:v", "-map", "1:a", "-c:a", "aac", "-b:a", "192k" });
            // High profile at the chosen bitrate with headroom for hard scenes, in HD's BT.709 colour and tagged as such.
            args.AddRange(new[] { "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p",
                "-c:v", "libx264", "-preset", "slow", "-profile:v", "high",
                "-b:v", $"{options.Mbps}M", "-maxrate", $"{options.Mbps * 3 / 2}M", "-bufsize", $"{options.Mbps * 2}M",
                "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
                "-movflags", "+faststart", "-t", Media.F(frames / (double)fps), "-f", "mp4", partial });
            using var p = Media.Start("ffmpeg", args, input: true);
            var error = p.StandardError.ReadToEndAsync();
            try
            {
                using var compositor = new Compositor(w, h) { OpticalFlow = options.OpticalFlow };
                using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
                using var canvas = new SKCanvas(bitmap);
                var input = p.StandardInput.BaseStream;
                for (var f = 0; f < frames; f++)
                {
                    ct.ThrowIfCancellationRequested();
                    compositor.Render(canvas, timeline, f * 1000L / fps);
                    canvas.Flush();
                    await input.WriteAsync(bitmap.Bytes, ct);
                    progress?.Report((f + 1) / (double)frames);
                }
                p.StandardInput.Close();
            }
            catch (IOException) { /* ffmpeg gave up; its message is reported below */ }
            catch
            {
                try { p.Kill(); } catch (InvalidOperationException) { }
                throw;
            }
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0) throw new InvalidOperationException("ffmpeg failed: " + (await error).Trim());
            File.Move(partial, outPath, overwrite: true);
        }
        finally
        {
            foreach (var temp in new[] { mix, partial })
                if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>A small picture of the start of the timeline, for the home screen.</summary>
    public static void SaveThumbnail(Timeline timeline, bool portrait, string path)
    {
        var (w, h) = Compositor.CanvasSize(portrait);
        using var compositor = new Compositor(w / 4, h / 4);
        using var bitmap = new SKBitmap(w / 4, h / 4);
        using var canvas = new SKCanvas(bitmap);
        compositor.Render(canvas, timeline, 0);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        using var file = File.Create(path);
        data.SaveTo(file);
    }
}
