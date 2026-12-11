using System.Text.Json;
using System.Text.Json.Serialization;

namespace HIMAGINE.Shared;

/// <summary>Where a visual item sits: offset from the centre (fractions of the canvas), size, clockwise turn and opacity.</summary>
public sealed record Xform(float X = 0, float Y = 0, float Scale = 1, float Rotation = 0, float Opacity = 1);

/// <summary>A size key on a main clip, <paramref name="AtMs"/> from the clip's start.</summary>
public sealed record ScaleKey(long AtMs, float Scale);

/// <summary>One clip on the main track: a range of a source video placed back to back with the others.</summary>
public sealed record VideoClip(
    long Id, string Uri, string Name,
    [property: JsonPropertyName("in")] long SourceInMs,
    [property: JsonPropertyName("duration")] long DurationMs,
    [property: JsonPropertyName("sourceDuration")] long SourceDurationMs,
    bool Muted = false, float Volume = 1, Xform? Transform = null,
    float Speed = 1, bool Smooth = true, IReadOnlyList<ScaleKey>? Keys = null, int[]? Fx = null)
{
    public Xform Transform { get; init; } = Transform ?? new Xform();

    /// <summary>The source position shown <paramref name="offsetMs"/> into the clip.</summary>
    public long SourceAt(long offsetMs) => SourceInMs + (long)(offsetMs * (double)Speed);

    /// <summary>The placement at an offset into the clip, with the size keys applied (eased between keys).</summary>
    public Xform TransformAt(long offsetMs)
    {
        if (Keys is not { Count: > 0 } keys) return Transform;
        var after = keys.FirstOrDefault(k => k.AtMs >= offsetMs);
        var before = keys.LastOrDefault(k => k.AtMs <= offsetMs);
        if (before is null) return Transform with { Scale = after!.Scale };
        if (after is null || after.AtMs == before.AtMs) return Transform with { Scale = before.Scale };
        var t = (offsetMs - before.AtMs) / (float)(after.AtMs - before.AtMs);
        t = t * t * (3 - 2 * t);
        return Transform with { Scale = before.Scale + (after.Scale - before.Scale) * t };
    }
}

/// <summary>Music or a voiceover, placed freely on the timeline. Any number may overlap.</summary>
public sealed record AudioClip(
    long Id, string Uri, string Name,
    [property: JsonPropertyName("start")] long StartMs,
    [property: JsonPropertyName("in")] long SourceInMs,
    [property: JsonPropertyName("duration")] long DurationMs,
    [property: JsonPropertyName("sourceDuration")] long SourceDurationMs,
    float Volume = 1, bool Muted = false, bool Voice = false);

public enum LayerKind { TEXT, IMAGE, VIDEO }

/// <summary>Something drawn over the main video. Later layers in the list are drawn on top.</summary>
public sealed record Layer(
    long Id, LayerKind Kind, string Name,
    [property: JsonPropertyName("start")] long StartMs,
    [property: JsonPropertyName("duration")] long DurationMs,
    string Uri = "", string Text = "", int Color = -1,
    [property: JsonPropertyName("in")] long SourceInMs = 0,
    [property: JsonPropertyName("sourceDuration")] long SourceDurationMs = 0,
    float Volume = 1, bool Muted = false, Xform? Transform = null, bool Hidden = false, int[]? Fx = null)
{
    public Xform Transform { get; init; } = Transform ?? new Xform();
}

/// <summary>Colour correction over the whole picture.</summary>
public sealed record Grade(float Exposure = 0, float Contrast = 1, float Saturation = 1, float Temperature = 0, float Vignette = 0)
{
    [JsonIgnore] public bool IsNeutral => this == new Grade();
}

/// <summary>Everything an edit can change.</summary>
public sealed record Timeline(IReadOnlyList<VideoClip> Clips, IReadOnlyList<AudioClip> Audio, IReadOnlyList<Layer> Layers, Grade? Grade = null)
{
    public static Timeline Empty { get; } = new(Array.Empty<VideoClip>(), Array.Empty<AudioClip>(), Array.Empty<Layer>());

    [JsonIgnore] public long TotalMs => Clips.Sum(c => c.DurationMs);
    [JsonIgnore] public bool IsEmpty => Clips.Count == 0 && Audio.Count == 0 && Layers.Count == 0;
    [JsonIgnore] public long MaxId => Clips.Select(c => c.Id).Concat(Audio.Select(a => a.Id)).Concat(Layers.Select(l => l.Id)).DefaultIfEmpty(0).Max();

    /// <summary>The main clip under a timeline position and the offset into it. The very end belongs to the last clip.</summary>
    public (VideoClip Clip, long OffsetMs)? ClipAt(long ms)
    {
        long start = 0;
        foreach (var c in Clips)
        {
            if (ms < start + c.DurationMs) return (c, Math.Max(0, ms - start));
            start += c.DurationMs;
        }
        return Clips.Count > 0 ? (Clips[^1], Clips[^1].DurationMs - 1) : null;
    }

    public long StartOf(long clipId) => Clips.TakeWhile(c => c.Id != clipId).Sum(c => c.DurationMs);
}

/// <summary>A project on disk, in the same JSON shape as the Android app. A draft is one never saved by name.</summary>
public sealed record Project(string Name, bool Saved, bool Portrait,
    IReadOnlyList<VideoClip> Clips, IReadOnlyList<AudioClip> Audio, IReadOnlyList<Layer> Layers, Grade? Grade = null, int Version = 1)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    [JsonIgnore] public Timeline Timeline => new(Clips, Audio, Layers, Grade);

    public static Project From(string name, bool saved, bool portrait, Timeline t) =>
        new(name, saved, portrait, t.Clips, t.Audio, t.Layers, t.Grade);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static Project? FromJson(string text)
    {
        try
        {
            var p = JsonSerializer.Deserialize<Project>(text, Json);
            return p?.Clips is null || p.Audio is null || p.Layers is null ? null : p;
        }
        catch (JsonException) { return null; }
    }
}
