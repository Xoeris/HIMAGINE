using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace HIMAGINE.Shared;

/// <summary>What a file holds. Width and height are as shown, with any rotation tag applied.</summary>
public sealed record MediaInfo(string Path, long DurationMs, bool HasVideo, bool HasAudio, bool IsStill, int Width, int Height, double Fps);

/// <summary>ffmpeg and ffprobe.</summary>
public static class Media
{
    private static readonly ConcurrentDictionary<string, MediaInfo?> Cache = new();

    public static bool IsAvailable { get; } = Which("ffmpeg") && Which("ffprobe");

    public static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    public static string Seconds(long ms) => F(ms / 1000.0);

    public static bool Which(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator)
            .Any(d => File.Exists(System.IO.Path.Combine(d, exe)) || File.Exists(System.IO.Path.Combine(d, exe + ".exe")));

    public static Process Start(string exe, IEnumerable<string> args, bool input = false, bool output = false)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = input, RedirectStandardOutput = output, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {exe}.");
    }

    public static MediaInfo? Probe(string path) =>
        IsAvailable && File.Exists(path) ? Cache.GetOrAdd(path, ProbeUncached) : null;

    private static MediaInfo? ProbeUncached(string path)
    {
        try
        {
            using var p = Start("ffprobe", new[] { "-v", "error", "-show_format", "-show_streams", "-of", "json", path }, output: true);
            _ = p.StandardError.ReadToEndAsync();
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) return null;
            using var doc = JsonDocument.Parse(text);
            var format = doc.RootElement.GetProperty("format");
            var duration = format.TryGetProperty("duration", out var d) ? Number(d.GetString()) : 0;
            var container = format.TryGetProperty("format_name", out var n) ? n.GetString() ?? "" : "";
            bool video = false, audio = false;
            int w = 0, h = 0;
            double fps = 0;
            foreach (var s in doc.RootElement.GetProperty("streams").EnumerateArray())
            {
                var type = s.GetProperty("codec_type").GetString();
                if (type == "audio") audio = true;
                // Cover art in a music file is a video stream too.
                var art = s.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("attached_pic", out var a) && a.GetInt32() == 1;
                if (type != "video" || art || video) continue;
                video = true;
                w = s.GetProperty("width").GetInt32();
                h = s.GetProperty("height").GetInt32();
                fps = Rate(s, "avg_frame_rate");
                if (fps <= 0) fps = Rate(s, "r_frame_rate");
                if (s.TryGetProperty("side_data_list", out var side))
                    foreach (var item in side.EnumerateArray())
                        if (item.TryGetProperty("rotation", out var r) && Math.Abs(r.GetDouble()) % 180 == 90) (w, h) = (h, w);
            }
            var still = video && (container.Contains("image2") || container.EndsWith("_pipe"));
            if (!video && !audio) return null;
            return new MediaInfo(path, still ? 0 : (long)(duration * 1000), video, audio, still, w, h, Math.Clamp(fps <= 0 ? 30 : fps, 1, 120));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    private static double Number(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static double Rate(JsonElement stream, string name)
    {
        if (!stream.TryGetProperty(name, out var r)) return 0;
        var parts = (r.GetString() ?? "").Split('/');
        return parts.Length == 2 && Number(parts[1]) > 0 ? Number(parts[0]) / Number(parts[1]) : 0;
    }
}
