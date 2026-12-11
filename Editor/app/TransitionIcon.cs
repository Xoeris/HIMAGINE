using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using HLIB.Imaging;

namespace HIMAGINE.Editor;

/// <summary>The icon of a transition effect, from HLIB.Imaging.Transition's paths on a 24 x 24 grid.</summary>
internal sealed class TransitionIcon : Control
{
    private readonly int _effect;

    public TransitionIcon(int effect)
    {
        _effect = effect;
        Width = Height = 16;
    }

    public override void Render(DrawingContext context) => Draw(context, _effect, new Rect(Bounds.Size), Ui.Bright);

    public static void Draw(DrawingContext context, int effect, Rect into, IBrush brush)
    {
        using var _ = context.PushTransform(Matrix.CreateScale(into.Width / 24, into.Height / 24) * Matrix.CreateTranslation(into.X, into.Y));
        var pen = new Pen(brush, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        if (Transition.Icon(effect, false) is { Length: > 0 } stroked) context.DrawGeometry(null, pen, Geometry.Parse(stroked));
        if (Transition.Icon(effect, true) is { Length: > 0 } filled) context.DrawGeometry(brush, null, Geometry.Parse(filled));
    }
}
