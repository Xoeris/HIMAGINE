using HLIB.Imaging;

namespace HIMAGINE.Shared;

public sealed record ClipModel(
    int TrackId,
    int ClipId,
    string Name,
    TrackKind TrackKind,
    double StartSec,
    double DurationSec,
    uint AccentRgba,
    string? SourcePath = null,
    double SourceInSec = 0.0);

/// <summary>
/// High-level composition session backed by the native HLIB.Imaging C ABI (libhlib_imaging_c).
/// </summary>
public sealed class CompositionSession : IDisposable
{
    private readonly NativeComposition _native;
    private readonly List<ClipModel> _clips = new();

    public int Width { get; }
    public int Height { get; }
    public double Fps { get; }
    public int VideoTrackId { get; }
    public int OverlayTrackId { get; }
    public int TextTrackId { get; }
    public int AudioTrackId { get; }
    public ColorGradeParams ActiveGrade { get; private set; } = ColorGradeParams.Default;

    public IReadOnlyList<ClipModel> Clips => _clips;
    public double DurationSeconds => Math.Max(10.0, _native.DurationSeconds);

    public CompositionSession(int width = 1920, int height = 1080, double fps = 60.0, bool seedDemo = true)
    {
        Width = width;
        Height = height;
        Fps = fps;
        _native = new NativeComposition(width, height, fps);

        VideoTrackId = _native.AddTrack("V1 · Main Video", TrackKind.Video);
        OverlayTrackId = _native.AddTrack("V2 · Motion / FX", TrackKind.Effect);
        TextTrackId = _native.AddTrack("T1 · Titles & Captions", TrackKind.Text);
        AudioTrackId = _native.AddTrack("A1 · Soundtrack", TrackKind.Audio);

        if (seedDemo) SeedDemoTimeline();
    }

    private void SeedDemoTimeline()
    {
        AddClip(VideoTrackId, TrackKind.Video, "Scene 01 · Intro Shot", "media/scene01.mp4", 0.0, 5.0, 0xFFFFC94Au);
        AddClip(VideoTrackId, TrackKind.Video, "Scene 02 · Speed Ramp", "media/scene02.mp4", 5.0, 5.0, 0xFF38BDF8u);
        AddClip(OverlayTrackId, TrackKind.Effect, "Glow & Lens Flare", "fx/glow", 1.5, 6.0, 0xFFA855F7u);
        AddClip(TextTrackId, TrackKind.Text, "HIMAGINE STUDIO", "text/title", 0.8, 4.2, 0xFF5AC8D8u);
        AddClip(AudioTrackId, TrackKind.Audio, "Main Score.wav", "audio/score.wav", 0.0, 10.0, 0xFF34D399u);

        // Animate scale on clip 1 using After Effects EaseInOut keyframes
        if (_clips.Count > 0)
        {
            _native.SetKeyframe(VideoTrackId, _clips[0].ClipId, "scale", 0.0, 0.88f, EasingKind.EaseInOut);
            _native.SetKeyframe(VideoTrackId, _clips[0].ClipId, "scale", 2.5, 1.12f, EasingKind.EaseInOut);
            _native.SetKeyframe(VideoTrackId, _clips[0].ClipId, "scale", 5.0, 0.96f, EasingKind.EaseInOut);
        }
    }

    public ClipModel AddClip(int trackId, TrackKind kind, string name, string uri, double startSec, double durationSec, uint accentRgba)
    {
        var id = _native.AddClip(trackId, name, uri, startSec, durationSec, accentRgba);
        var model = new ClipModel(trackId, id, name, kind, startSec, durationSec, accentRgba);
        _clips.Add(model);
        return model;
    }

    /// <summary>Imports a real media file: probes it and places it at the end of the video or audio track.</summary>
    public ClipModel? ImportMedia(string path)
    {
        var info = MediaDecoder.Probe(path);
        if (info is null) return null;
        var kind = info.HasVideo ? TrackKind.Video : TrackKind.Audio;
        var track = info.HasVideo ? VideoTrackId : AudioTrackId;
        var start = _clips.Where(c => c.TrackId == track).Select(c => c.StartSec + c.DurationSec).DefaultIfEmpty(0).Max();
        var name = Path.GetFileName(path);
        var color = info.HasVideo ? 0xFFFFC94Au : 0xFF34D399u;
        var id = _native.AddClip(track, name, info.Path, start, info.DurationSec, color);
        var model = new ClipModel(track, id, name, kind, start, info.DurationSec, color, info.Path);
        _clips.Add(model);
        return model;
    }

    /// <summary>The topmost decodable video clip under the playhead and the source time within it.</summary>
    public (ClipModel Clip, double SourceSec)? ActiveMediaAt(double timeSec)
    {
        var clip = _clips.LastOrDefault(c => c.TrackKind == TrackKind.Video && c.SourcePath is not null
            && timeSec >= c.StartSec && timeSec < c.StartSec + c.DurationSec);
        return clip is null ? null : (clip, clip.SourceInSec + timeSec - clip.StartSec);
    }

    public bool SplitAt(double playheadSec)
    {
        for (var i = 0; i < _clips.Count; i++)
        {
            var cl = _clips[i];
            if (cl.TrackKind == TrackKind.Video && playheadSec > cl.StartSec + 0.15 && playheadSec < cl.StartSec + cl.DurationSec - 0.15)
            {
                var rightId = _native.SplitClip(cl.TrackId, cl.ClipId, playheadSec);
                if (rightId > 0)
                {
                    var leftDur = playheadSec - cl.StartSec;
                    var rightDur = cl.DurationSec - leftDur;
                    _clips[i] = cl with { DurationSec = leftDur };
                    _clips.Insert(i + 1, cl with { ClipId = rightId, Name = cl.Name + " (Part 2)", StartSec = playheadSec, DurationSec = rightDur, SourceInSec = cl.SourceInSec + leftDur });
                    return true;
                }
            }
        }
        return false;
    }

    public void AddScaleKeyframe(double timeSec, float scale)
    {
        var active = _clips.FirstOrDefault(c => c.TrackKind == TrackKind.Video && timeSec >= c.StartSec && timeSec <= c.StartSec + c.DurationSec);
        if (active is not null)
        {
            _native.SetKeyframe(active.TrackId, active.ClipId, "scale", timeSec - active.StartSec, scale, EasingKind.EaseInOut);
        }
    }

    public void ApplyGradeToVideoClips(ColorGradeParams grade)
    {
        ActiveGrade = grade;
        foreach (var cl in _clips.Where(c => c.TrackKind == TrackKind.Video || c.TrackKind == TrackKind.Effect))
        {
            _native.SetGrade(cl.TrackId, cl.ClipId, in grade);
        }
    }

    public bool AudioMuted { get; private set; }
    public void SetAudioMuted(bool muted) { AudioMuted = muted; _native.SetTrackMuted(AudioTrackId, muted); }

    /// <summary>Length of the finished video: the end of the last clip (the editor's 10 s minimum is only for the timeline).</summary>
    public double ExportDurationSeconds => _clips.Count == 0 ? DurationSeconds : _clips.Max(c => c.StartSec + c.DurationSec);

    /// <summary>
    /// Renders the composition, then puts the decoded picture of the active media clip under it. With
    /// <paramref name="decode"/> false only already-decoded frames are used (the caller decodes in the background).
    /// Returns false when a media frame was needed but not ready.
    /// </summary>
    public bool RenderFrame(double timeSec, int width, int height, byte[] rgbaBuffer, bool decode = true,
        Func<ClipModel, double, byte[]?>? frameSource = null)
    {
        _native.RenderFrame(timeSec, width, height, rgbaBuffer);
        if (ActiveMediaAt(timeSec) is not { } active) return true;
        byte[]? frame;
        if (frameSource is not null) frame = frameSource(active.Clip, active.SourceSec);
        else if (decode) frame = MediaDecoder.DecodeFrame(active.Clip.SourcePath!, active.SourceSec, width, height);
        else MediaDecoder.TryGetCachedFrame(active.Clip.SourcePath!, active.SourceSec, width, height, out frame);
        if (frame is null) return false;
        Buffer.BlockCopy(frame, 0, rgbaBuffer, 0, Math.Min(frame.Length, rgbaBuffer.Length));
        ApplyGrade(rgbaBuffer, ActiveGrade);
        return true;
    }

    /// <summary>The grade the native clips get (exposure, contrast, saturation, temperature), applied to decoded pixels.</summary>
    private static void ApplyGrade(byte[] frame, ColorGradeParams g)
    {
        float exp = MathF.Pow(2f, g.Exposure), con = g.Contrast, sat = g.Saturation, temp = g.Temperature;
        if (g.Exposure == 0 && con == 1 && sat == 1 && temp == 0) return;
        for (var i = 0; i + 3 < frame.Length; i += 4)
        {
            float r = frame[i] / 255f * exp, gg = frame[i + 1] / 255f * exp, b = frame[i + 2] / 255f * exp;
            r = (r - 0.5f) * con + 0.5f; gg = (gg - 0.5f) * con + 0.5f; b = (b - 0.5f) * con + 0.5f;
            var l = 0.2126f * r + 0.7152f * gg + 0.0722f * b;
            r = l + (r - l) * sat; gg = l + (gg - l) * sat; b = l + (b - l) * sat;
            r += temp * 0.1f; b -= temp * 0.1f;
            frame[i] = (byte)Math.Clamp(r * 255f, 0, 255);
            frame[i + 1] = (byte)Math.Clamp(gg * 255f, 0, 255);
            frame[i + 2] = (byte)Math.Clamp(b * 255f, 0, 255);
        }
    }

    public string ExportJson() => _native.ExportJson();

    public void Dispose() => _native.Dispose();
}
