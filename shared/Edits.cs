namespace HIMAGINE.Shared;

/// <summary>The editing operations, as plain functions from one timeline to the next so undo is just keeping the old one.</summary>
public static class Edits
{
    /// <summary>Shortest piece a split may leave, in milliseconds.</summary>
    private const long MinPiece = 100;

    /// <summary>
    /// Splits the selected sound or layer at <paramref name="at"/>, or else the main clip there. Null when the
    /// playhead is not far enough inside it.
    /// </summary>
    /// <summary>[transition from the item before, In, Out], as HLIB.Imaging.Transition ids.</summary>
    public static Timeline SetEffects(Timeline t, long id, int[] fx) => t with
    {
        Clips = t.Clips.Select(c => c.Id == id ? c with { Fx = fx } : c).ToList(),
        Layers = t.Layers.Select(l => l.Id == id ? l with { Fx = fx } : l).ToList(),
    };

    /// <summary>The first half of a split keeps the way in, the second the way out.</summary>
    private static int[]? Head(int[]? fx) => fx is { Length: 3 } ? new[] { fx[0], fx[1], 0 } : null;
    private static int[]? Tail(int[]? fx) => fx is { Length: 3 } ? new[] { 0, 0, fx[2] } : null;

    public static (Timeline Timeline, long RightId)? Split(Timeline t, long? selected, long at)
    {
        var id = t.MaxId + 1;
        bool Inside(long offset, long length) => offset >= MinPiece && length - offset >= MinPiece;

        if (t.Audio.FirstOrDefault(a => a.Id == selected) is { } a)
        {
            var offset = at - a.StartMs;
            if (!Inside(offset, a.DurationMs)) return null;
            var right = a with { Id = id, StartMs = at, SourceInMs = a.SourceInMs + offset, DurationMs = a.DurationMs - offset };
            return (t with { Audio = t.Audio.SelectMany(x => x.Id == a.Id ? new[] { a with { DurationMs = offset }, right } : new[] { x }).ToList() }, id);
        }
        if (t.Layers.FirstOrDefault(l => l.Id == selected) is { } l)
        {
            var offset = at - l.StartMs;
            if (!Inside(offset, l.DurationMs)) return null;
            var right = l with { Id = id, StartMs = at, DurationMs = l.DurationMs - offset, SourceInMs = l.Kind == LayerKind.VIDEO ? l.SourceInMs + offset : 0 };
            return (t with { Layers = t.Layers.SelectMany(x => x.Id == l.Id ? new[] { l with { DurationMs = offset, Fx = Head(l.Fx) }, right with { Fx = Tail(l.Fx) } } : new[] { x }).ToList() }, id);
        }
        if (t.ClipAt(at) is not var (c, into) || !Inside(into, c.DurationMs)) return null;
        var left = c with { DurationMs = into, Fx = Head(c.Fx), Keys = c.Keys?.Where(k => k.AtMs <= into).ToList() };
        var rest = c with
        {
            Id = id, SourceInMs = c.SourceAt(into), DurationMs = c.DurationMs - into, Fx = Tail(c.Fx),
            Keys = c.Keys?.Where(k => k.AtMs >= into).Select(k => k with { AtMs = k.AtMs - into }).ToList(),
        };
        return (t with { Clips = t.Clips.SelectMany(x => x.Id == c.Id ? new[] { left, rest } : new[] { x }).ToList() }, id);
    }

    public static Timeline Delete(Timeline t, long id) => t with
    {
        Clips = t.Clips.Where(c => c.Id != id).ToList(),
        Audio = t.Audio.Where(a => a.Id != id).ToList(),
        Layers = t.Layers.Where(l => l.Id != id).ToList(),
    };

    public static (Timeline Timeline, long CopyId)? Duplicate(Timeline t, long id)
    {
        var copy = t.MaxId + 1;
        if (t.Audio.FirstOrDefault(a => a.Id == id) is { } a)
            return (t with { Audio = t.Audio.Append(a with { Id = copy, StartMs = a.StartMs + a.DurationMs }).ToList() }, copy);
        if (t.Layers.FirstOrDefault(l => l.Id == id) is { } l)
        {
            var moved = l.Transform with { X = Math.Min(1, l.Transform.X + 0.06f), Y = Math.Min(1, l.Transform.Y + 0.06f) };
            return (t with { Layers = t.Layers.Append(l with { Id = copy, Transform = moved }).ToList() }, copy);
        }
        if (t.Clips.FirstOrDefault(c => c.Id == id) is { } c)
            return (t with { Clips = t.Clips.SelectMany(x => x.Id == id ? new[] { x, c with { Id = copy } } : new[] { x }).ToList() }, copy);
        return null;
    }

    public static Timeline ToggleMute(Timeline t, long id) => t with
    {
        Clips = t.Clips.Select(c => c.Id == id ? c with { Muted = !c.Muted } : c).ToList(),
        Audio = t.Audio.Select(a => a.Id == id ? a with { Muted = !a.Muted } : a).ToList(),
        Layers = t.Layers.Select(l => l.Id == id ? l with { Muted = !l.Muted } : l).ToList(),
    };

    public static Timeline ToggleHidden(Timeline t, long id) =>
        t with { Layers = t.Layers.Select(l => l.Id == id ? l with { Hidden = !l.Hidden } : l).ToList() };

    /// <summary>Sets an item's volume; setting one also unmutes it.</summary>
    public static Timeline SetVolume(Timeline t, long id, float volume) => t with
    {
        Clips = t.Clips.Select(c => c.Id == id ? c with { Volume = volume, Muted = false } : c).ToList(),
        Audio = t.Audio.Select(a => a.Id == id ? a with { Volume = volume, Muted = false } : a).ToList(),
        Layers = t.Layers.Select(l => l.Id == id ? l with { Volume = volume, Muted = false } : l).ToList(),
    };

    public static Timeline SetTransform(Timeline t, long id, Xform x) => t with
    {
        // A size set by hand replaces the size keys.
        Clips = t.Clips.Select(c => c.Id == id ? c with { Transform = x, Keys = x.Scale == c.Transform.Scale ? c.Keys : null } : c).ToList(),
        Layers = t.Layers.Select(l => l.Id == id ? l with { Transform = x } : l).ToList(),
    };

    /// <summary>The same stretch of the source, played faster or slower: the clip's length changes to match.</summary>
    public static Timeline SetSpeed(Timeline t, long id, float speed, bool smooth) => t with
    {
        Clips = t.Clips.Select(c =>
        {
            if (c.Id != id) return c;
            var stretch = c.Speed / (double)speed;
            return c with
            {
                Speed = speed, Smooth = smooth, DurationMs = Math.Max(100, (long)(c.DurationMs * stretch)),
                Keys = c.Keys?.Select(k => k with { AtMs = (long)(k.AtMs * stretch) }).ToList(),
            };
        }).ToList(),
    };

    public static Timeline AddScaleKey(Timeline t, long clipId, long offsetMs, float scale) => t with
    {
        Clips = t.Clips.Select(c => c.Id != clipId ? c : c with
        {
            Keys = (c.Keys ?? Array.Empty<ScaleKey>()).Where(k => Math.Abs(k.AtMs - offsetMs) > 40)
                .Append(new ScaleKey(offsetMs, scale)).OrderBy(k => k.AtMs).ToList(),
        }).ToList(),
    };

    /// <summary>Moves a layer one step up or down the stack. Null when it is already at that end.</summary>
    public static Timeline? Restack(Timeline t, long id, int step)
    {
        var list = t.Layers.ToList();
        var from = list.FindIndex(l => l.Id == id);
        var to = Math.Clamp(from + step, 0, list.Count - 1);
        if (from < 0 || to == from) return null;
        var layer = list[from];
        list.RemoveAt(from);
        list.Insert(to, layer);
        return t with { Layers = list };
    }

    /// <summary>A sound or layer dragged on the timeline to a new start and length.</summary>
    /// <summary>Moves or trims an item. Main clips follow each other, so only their length and place in the media change.</summary>
    public static Timeline Retime(Timeline t, long id, long startMs, long durationMs, long? sourceInMs = null) => t with
    {
        Clips = t.Clips.Select(c =>
        {
            if (c.Id != id) return c;
            // Keyframes stay on the pictures they were set on.
            var cut = (long)Math.Round(((sourceInMs ?? c.SourceInMs) - c.SourceInMs) / (double)c.Speed);
            return c with
            {
                DurationMs = durationMs, SourceInMs = sourceInMs ?? c.SourceInMs,
                Keys = cut == 0 ? c.Keys : c.Keys?.Select(k => k with { AtMs = k.AtMs - cut }).ToList(),
            };
        }).ToList(),
        Audio = t.Audio.Select(a => a.Id == id
            ? a with { StartMs = startMs, DurationMs = durationMs, SourceInMs = sourceInMs ?? a.SourceInMs } : a).ToList(),
        Layers = t.Layers.Select(l => l.Id == id
            ? l with { StartMs = startMs, DurationMs = durationMs, SourceInMs = sourceInMs ?? l.SourceInMs } : l).ToList(),
    };
}
