using HLIB.Imaging;

namespace HIMAGINE.Shared;

public sealed record ClipModel(
    int TrackId,
    int ClipId,
    string Name,
    TrackKind TrackKind,
    double StartSec,
    double DurationSec,
    uint AccentRgba);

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

    public CompositionSession(int width = 1920, int height = 1080, double fps = 60.0)
    {
        Width = width;
        Height = height;
        Fps = fps;
        _native = new NativeComposition(width, height, fps);

        VideoTrackId = _native.AddTrack("V1 · Main Video", TrackKind.Video);
        OverlayTrackId = _native.AddTrack("V2 · Motion / FX", TrackKind.Effect);
        TextTrackId = _native.AddTrack("T1 · Titles & Captions", TrackKind.Text);
        AudioTrackId = _native.AddTrack("A1 · Soundtrack", TrackKind.Audio);

        SeedDemoTimeline();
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
                    _clips.Insert(i + 1, cl with { ClipId = rightId, Name = cl.Name + " (Part 2)", StartSec = playheadSec, DurationSec = rightDur });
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

    public void SetAudioMuted(bool muted) => _native.SetTrackMuted(AudioTrackId, muted);

    public void RenderFrame(double timeSec, int width, int height, byte[] rgbaBuffer) =>
        _native.RenderFrame(timeSec, width, height, rgbaBuffer);

    public string ExportJson() => _native.ExportJson();

    public void Dispose() => _native.Dispose();
}
