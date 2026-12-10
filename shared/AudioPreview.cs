using HLIB.Imaging;
using System.Diagnostics;
using System.Globalization;

namespace HIMAGINE.Shared;

/// <summary>
/// Plays the audio of media clips during preview through ffplay, one process per clip, each started at the right
/// source offset and delayed until its clip begins. Stop() ends them all; call Start() again after a seek.
/// </summary>
public sealed class AudioPreview : IDisposable
{
    private readonly List<Process> _procs = new();
    private CancellationTokenSource? _cts;

    public static bool IsAvailable { get; } = File.Exists("/usr/bin/ffplay") ||
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(d => File.Exists(Path.Combine(d, "ffplay")) || File.Exists(Path.Combine(d, "ffplay.exe")));

    public void Start(IEnumerable<ClipModel> clips, double fromSec)
    {
        Stop();
        if (!IsAvailable) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        foreach (var clip in clips)
        {
            if (clip.SourcePath is null || clip.StartSec + clip.DurationSec <= fromSec) continue;
            if (clip.TrackKind != TrackKind.Audio && MediaDecoder.Probe(clip.SourcePath)?.HasAudio != true) continue;
            var delay = Math.Max(0, clip.StartSec - fromSec);
            var offset = clip.SourceInSec + Math.Max(0, fromSec - clip.StartSec);
            var length = clip.DurationSec - Math.Max(0, fromSec - clip.StartSec);
            _ = Task.Delay(TimeSpan.FromSeconds(delay), token).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                var psi = new ProcessStartInfo("ffplay") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                foreach (var a in new[] { "-nodisp", "-autoexit", "-loglevel", "quiet", "-vn",
                             "-ss", offset.ToString("0.###", CultureInfo.InvariantCulture),
                             "-t", length.ToString("0.###", CultureInfo.InvariantCulture), clip.SourcePath })
                    psi.ArgumentList.Add(a);
                try
                {
                    var p = Process.Start(psi);
                    if (p is null) return;
                    lock (_procs)
                    {
                        if (token.IsCancellationRequested) { p.Kill(); p.Dispose(); return; }
                        _procs.Add(p);
                    }
                }
                catch { /* no audio is better than a crashed preview */ }
            }, TaskScheduler.Default);
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        lock (_procs)
        {
            foreach (var p in _procs)
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
                p.Dispose();
            }
            _procs.Clear();
        }
    }

    public void Dispose() => Stop();
}
