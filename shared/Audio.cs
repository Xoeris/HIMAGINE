using System.Diagnostics;

namespace HIMAGINE.Shared;

/// <summary>One stretch of sound on the timeline.</summary>
public sealed record Sound(string Path, long StartMs, long SourceInMs, long DurationMs, float Volume, float Speed = 1);

/// <summary>Mixing every sound of a timeline with ffmpeg, for the preview and the export.</summary>
public static class AudioMix
{
    /// <summary>The main clips' own sound, music, voiceovers and the sound of video layers, leaving out muted ones.</summary>
    public static List<Sound> Of(Timeline t)
    {
        var sounds = new List<Sound>();
        long start = 0;
        foreach (var c in t.Clips)
        {
            if (!c.Muted) sounds.Add(new Sound(c.Uri, start, c.SourceInMs, c.DurationMs, c.Volume, c.Speed));
            start += c.DurationMs;
        }
        sounds.AddRange(t.Audio.Where(a => !a.Muted).Select(a => new Sound(a.Uri, a.StartMs, a.SourceInMs, a.DurationMs, a.Volume)));
        sounds.AddRange(t.Layers.Where(l => l.Kind == LayerKind.VIDEO && !l.Muted)
            .Select(l => new Sound(l.Uri, l.StartMs, l.SourceInMs, l.DurationMs, l.Volume)));
        return sounds.Where(s => s.Volume > 0 && Media.Probe(s.Path)?.HasAudio == true).ToList();
    }

    /// <summary>
    /// ffmpeg arguments, up to the output, that produce the mix from <paramref name="fromMs"/> to
    /// <paramref name="toMs"/>. Null when nothing makes a sound in that range. A changed speed keeps the pitch.
    /// </summary>
    public static List<string>? Arguments(IReadOnlyList<Sound> sounds, long fromMs, long toMs)
    {
        var args = new List<string> { "-v", "error", "-nostdin", "-y" };
        var chains = new List<string>();
        foreach (var s in sounds)
        {
            var start = Math.Max(s.StartMs, fromMs);
            var end = Math.Min(s.StartMs + s.DurationMs, toMs);
            if (end <= start) continue;
            var skipped = (long)((start - s.StartMs) * (double)s.Speed);
            args.AddRange(new[] { "-ss", Media.Seconds(s.SourceInMs + skipped), "-t", Media.Seconds((long)((end - start) * (double)s.Speed)), "-i", s.Path });
            var filter = $"[{chains.Count}:a:0]aresample=48000,asetpts=PTS-STARTPTS";
            // atempo goes down to 0.5 at a time.
            var tempo = (double)s.Speed;
            while (tempo < 0.5) { filter += ",atempo=0.5"; tempo /= 0.5; }
            if (Math.Abs(tempo - 1) > 1e-3) filter += $",atempo={Media.F(tempo)}";
            filter += $",volume={Media.F(s.Volume)},adelay={start - fromMs}:all=1[a{chains.Count}]";
            chains.Add(filter);
        }
        if (chains.Count == 0) return null;
        var inputs = string.Concat(Enumerable.Range(0, chains.Count).Select(i => $"[a{i}]"));
        var length = Media.Seconds(toMs - fromMs);
        var graph = string.Join(';', chains) +
            $";{inputs}amix=inputs={chains.Count}:normalize=0:duration=longest,alimiter=limit=0.97:level=false,apad,atrim=duration={length}[out]";
        args.AddRange(new[] { "-filter_complex", graph, "-map", "[out]", "-ar", "48000", "-ac", "2" });
        return args;
    }
}

/// <summary>Plays the timeline's sound from a position: ffmpeg mixes it and ffplay plays the stream.</summary>
public sealed class AudioPlayer : IDisposable
{
    private Process? _mix, _play;

    public void Play(Timeline t, long fromMs)
    {
        Stop();
        if (!Media.Which("ffplay") || AudioMix.Arguments(AudioMix.Of(t), fromMs, t.TotalMs) is not { } args) return;
        args.AddRange(new[] { "-f", "wav", "-" });
        var mix = _mix = Media.Start("ffmpeg", args, output: true);
        var play = _play = Media.Start("ffplay", new[] { "-nodisp", "-autoexit", "-loglevel", "quiet", "-f", "wav", "-i", "-" }, input: true);
        _ = mix.StandardError.ReadToEndAsync();
        _ = play.StandardError.ReadToEndAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                await mix.StandardOutput.BaseStream.CopyToAsync(play.StandardInput.BaseStream);
                play.StandardInput.Close();
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { }
        });
    }

    public void Stop()
    {
        foreach (var p in new[] { _mix, _play })
        {
            if (p is null) continue;
            try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { }
            p.Dispose();
        }
        _mix = _play = null;
    }

    public void Dispose() => Stop();
}

/// <summary>Records a voiceover from the default microphone with ffmpeg.</summary>
public sealed class VoiceRecorder : IDisposable
{
    private Process? _process;
    private string? _path;

    public bool IsRecording => _process is not null;

    public void Start(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var input = Environment.GetEnvironmentVariable("HIMAGINE_MIC") is { Length: > 0 } custom ? custom.Split(' ')
            : OperatingSystem.IsWindows() ? new[] { "-f", "dshow", "-i", "audio=default" }
            : OperatingSystem.IsMacOS() ? new[] { "-f", "avfoundation", "-i", ":default" }
            : new[] { "-f", "pulse", "-i", "default" };
        var args = new List<string> { "-v", "error", "-y" };
        args.AddRange(input);
        args.AddRange(new[] { "-ac", "1", "-ar", "48000", "-c:a", "aac", "-b:a", "128k", path });
        _process = Media.Start("ffmpeg", args, input: true);
        _ = _process.StandardError.ReadToEndAsync();
        _path = path;
    }

    /// <summary>Finishes the file and returns it with its length, or null if nothing was recorded.</summary>
    public (string Path, long DurationMs)? Stop()
    {
        if (_process is not { } p) return null;
        _process = null;
        try
        {
            if (!p.HasExited) { p.StandardInput.Write('q'); p.StandardInput.Flush(); }
            if (!p.WaitForExit(5000)) p.Kill();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        p.Dispose();
        var info = Media.Probe(_path!);
        return info is { HasAudio: true, DurationMs: > 100 } ? (_path!, info.DurationMs) : null;
    }

    public void Dispose() => Stop();
}
