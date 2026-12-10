using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace HIMAGINE.Shared;

public sealed record MediaInfo(string Path, double DurationSec, bool HasVideo, bool HasAudio, int Width, int Height);

/// <summary>
/// Real media decoding through the system ffmpeg/ffprobe: probing, RGBA video frames at preview size and audio peaks
/// for timeline waveforms. Frames are cached per (file, size, frame slot) so scrubbing back and forth stays cheap.
/// </summary>
public static class MediaDecoder
{
    private const double FrameSlotSec = 1.0 / 30.0;
    private const int MaxCachedFrames = 240;

    private static readonly ConcurrentDictionary<string, byte[]> FrameCache = new();
    private static readonly ConcurrentQueue<string> FrameOrder = new();
    private static readonly ConcurrentDictionary<string, MediaInfo?> ProbeCache = new();

    public static bool IsAvailable { get; } = Which("ffmpeg") && Which("ffprobe");

    public static MediaInfo? Probe(string path) => ProbeCache.GetOrAdd(Path.GetFullPath(path), ProbeUncached);

    private static MediaInfo? ProbeUncached(string path)
    {
        if (!IsAvailable || !File.Exists(path)) return null;
        var outText = RunText("ffprobe", "-v", "error", "-show_entries", "format=duration:stream=codec_type,width,height",
            "-of", "default=noprint_wrappers=1", path);
        if (outText is null) return null;
        double duration = 0; int w = 0, h = 0; bool video = false, audio = false;
        foreach (var line in outText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = line.Split('=', 2);
            if (kv.Length != 2) continue;
            switch (kv[0])
            {
                case "duration": double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out duration); break;
                case "codec_type": if (kv[1] == "video") video = true; else if (kv[1] == "audio") audio = true; break;
                case "width": if (w == 0) int.TryParse(kv[1], out w); break;
                case "height": if (h == 0) int.TryParse(kv[1], out h); break;
            }
        }
        // A still image probes as a video stream with no duration.
        if (video && duration <= 0) duration = 5.0;
        return video || audio ? new MediaInfo(path, duration, video, audio, w, h) : null;
    }

    public static bool TryGetCachedFrame(string path, double timeSec, int width, int height, out byte[]? rgba) =>
        FrameCache.TryGetValue(FrameKey(path, timeSec, width, height), out rgba);

    /// <summary>Decodes one frame as RGBA (width*height*4), letterboxed into the target size. Null on failure.</summary>
    public static byte[]? DecodeFrame(string path, double timeSec, int width, int height)
    {
        var key = FrameKey(path, timeSec, width, height);
        if (FrameCache.TryGetValue(key, out var cached)) return cached;
        if (!IsAvailable) return null;
        var slotTime = Math.Floor(Math.Max(0, timeSec) / FrameSlotSec) * FrameSlotSec;
        var vf = $"scale={width}:{height}:force_original_aspect_ratio=decrease,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color=black";
        var bytes = RunBytes("ffmpeg", "-v", "error", "-ss", slotTime.ToString("0.###", CultureInfo.InvariantCulture), "-i", path,
            "-frames:v", "1", "-vf", vf, "-f", "rawvideo", "-pix_fmt", "rgba", "-");
        if (bytes is null || bytes.Length < width * height * 4)
        {
            // Seeking past the last frame yields nothing: fall back to the final frame region once.
            if (slotTime > 0.2 && Probe(path) is { } info && slotTime >= info.DurationSec - 0.2)
                return DecodeFrame(path, Math.Max(0, info.DurationSec - 0.25), width, height);
            return null;
        }
        if (bytes.Length > width * height * 4) Array.Resize(ref bytes, width * height * 4);
        FrameCache[key] = bytes;
        FrameOrder.Enqueue(key);
        while (FrameOrder.Count > MaxCachedFrames && FrameOrder.TryDequeue(out var old)) FrameCache.TryRemove(old, out _);
        return bytes;
    }

    /// <summary>Peak amplitude (0..1) for each of <paramref name="buckets"/> equal slices of the audio. Null if no audio.</summary>
    public static float[]? AudioPeaks(string path, int buckets)
    {
        if (!IsAvailable || buckets <= 0) return null;
        var pcm = RunBytes("ffmpeg", "-v", "error", "-i", path, "-vn", "-ac", "1", "-ar", "8000", "-f", "s16le", "-");
        if (pcm is null || pcm.Length < 2) return null;
        var samples = pcm.Length / 2;
        var peaks = new float[buckets];
        for (var b = 0; b < buckets; b++)
        {
            int from = (int)((long)samples * b / buckets), to = (int)((long)samples * (b + 1) / buckets);
            int max = 0;
            for (var i = from; i < to; i++)
            {
                int s = Math.Abs((int)BitConverter.ToInt16(pcm, i * 2));
                if (s > max) max = s;
            }
            peaks[b] = max / 32768f;
        }
        return peaks;
    }

    private static string FrameKey(string path, double t, int w, int h) =>
        $"{path}|{w}x{h}|{(long)Math.Floor(Math.Max(0, t) / FrameSlotSec)}";

    private static bool Which(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Any(d => File.Exists(Path.Combine(d, exe)) || File.Exists(Path.Combine(d, exe + ".exe")));

    private static ProcessStartInfo Start(string exe, string[] args)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    private static string? RunText(string exe, params string[] args)
    {
        try
        {
            using var p = Process.Start(Start(exe, args))!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 ? text : null;
        }
        catch { return null; }
    }

    private static byte[]? RunBytes(string exe, params string[] args)
    {
        try
        {
            using var p = Process.Start(Start(exe, args))!;
            _ = p.StandardError.ReadToEndAsync();
            using var ms = new MemoryStream();
            p.StandardOutput.BaseStream.CopyTo(ms);
            p.WaitForExit();
            return p.ExitCode == 0 ? ms.ToArray() : null;
        }
        catch { return null; }
    }
}
