namespace HIMAGINE.Shared;

/// <summary>The magnet: pulls a placement onto the canvas centre and edges, to every 45 degrees and to the fitted size.</summary>
public static class Snap
{
    private const float Degrees = 4f;
    private const float Size = 0.04f;

    /// <summary>GuideX and GuideY say where a guide line goes, as a fraction of the canvas; null on an axis that did not snap.</summary>
    public sealed record Result(Xform Transform, float? GuideX, float? GuideY, bool Turned, bool Sized);

    /// <summary>
    /// <paramref name="width"/> and <paramref name="height"/> are the item's size on the canvas at its current scale,
    /// <paramref name="reach"/> how close in canvas pixels counts. move, turn and resize say what the gesture is
    /// changing, so the magnet leaves the rest alone.
    /// </summary>
    public static Result Apply(Xform t, float width, float height, float canvasW, float canvasH, float reach,
        bool move = true, bool turn = true, bool resize = true)
    {
        var o = t;
        var turned = false;
        var sized = false;
        if (turn)
        {
            var nearest = MathF.Round(t.Rotation / 45f) * 45f;
            if (MathF.Abs(t.Rotation - nearest) <= Degrees) { o = o with { Rotation = nearest }; turned = true; }
        }
        if (resize && MathF.Abs(t.Scale - 1f) <= Size)
        {
            o = o with { Scale = 1f };
            width /= t.Scale;
            height /= t.Scale;
            sized = true;
        }
        float? guideX = null, guideY = null;
        if (move)
        {
            var radians = o.Rotation * MathF.PI / 180f;
            var c = MathF.Abs(MathF.Cos(radians));
            var s = MathF.Abs(MathF.Sin(radians));
            if (Axis(o.X * canvasW, (width * c + height * s) / 2, canvasW, reach) is { } x) { o = o with { X = x.Offset / canvasW }; guideX = x.Line; }
            if (Axis(o.Y * canvasH, (width * s + height * c) / 2, canvasH, reach) is { } y) { o = o with { Y = y.Offset / canvasH }; guideY = y.Line; }
        }
        return new Result(o, guideX, guideY, turned, sized);
    }

    /// <summary>Offset from the centre and guide position for the closest of: centred, start edges flush, end edges flush.</summary>
    private static (float Offset, float Line)? Axis(float offset, float half, float canvas, float reach)
    {
        (float Offset, float Line)? best = null;
        foreach (var candidate in new[] { (0f, 0.5f), (half - canvas / 2, 0f), (canvas / 2 - half, 1f) })
        {
            var distance = MathF.Abs(offset - candidate.Item1);
            if (distance <= reach && (best is null || distance < MathF.Abs(offset - best.Value.Offset))) best = candidate;
        }
        return best;
    }
}
