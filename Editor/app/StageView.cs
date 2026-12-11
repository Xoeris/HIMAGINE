using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HIMAGINE.Shared;

namespace HIMAGINE.Editor;

/// <summary>
/// The composition viewer. With the selection tool, click an item to select it, drag to move it and drag a handle to
/// resize; the rotate tool turns it, the hand tool pans and the zoom tool zooms (Alt zooms out). The wheel zooms the
/// view. With the magnet on, moving, resizing and turning snap.
/// </summary>
internal sealed class StageView : Control
{
    public enum ToolKind { Select, Hand, Zoom, Rotate }

    private enum Drag { None, Move, Resize, Turn, Pan }

    private const double Handle = 4;
    private const float SnapReach = 8;
    private static readonly IBrush HandleFill = Brush.Parse("#C0392B");
    private static readonly IPen Selection = new Pen(HandleFill, 1);
    private static readonly IPen Guide = new Pen(Brush.Parse("#00E5FF"), 1);

    private WriteableBitmap? _frame;
    private Drag _drag;
    private Xform _from = new(), _now = new();
    private Point _pressed;
    private float? _guideX, _guideY;
    private Vector _pan, _panFrom;
    private double? _zoom;
    private ToolKind _tool;

    public ToolKind Tool
    {
        get => _tool;
        set
        {
            _tool = value;
            Cursor = new Cursor(value == ToolKind.Hand ? StandardCursorType.Hand : value == ToolKind.Zoom ? StandardCursorType.Cross : StandardCursorType.Arrow);
        }
    }

    /// <summary>Screen pixels per canvas pixel, or null to fit the panel.</summary>
    public double? Zoom
    {
        get => _zoom;
        set
        {
            _zoom = value is { } z ? Math.Clamp(z, 0.05, 8) : null;
            if (_zoom is null) _pan = default;
            ZoomChanged?.Invoke();
            InvalidateVisual();
        }
    }

    /// <summary>The scale actually in use.</summary>
    public double Scale => Picture.Width / Canvas.W;

    public event Action? ZoomChanged;

    public Timeline Timeline { get; set; } = Timeline.Empty;
    public long Position { get; set; }
    public bool Portrait { get; set; }
    public long? SelectedId { get; set; }
    public bool Snapping { get; set; } = true;

    public event Action<long?>? Selected;
    /// <summary>An item is being dragged; the preview should show it here.</summary>
    public event Action<long, Xform>? Previewing;
    public event Action<long, Xform>? Committed;

    public StageView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public void SetFrame(byte[] bgra, int width, int height)
    {
        if (_frame is null || _frame.PixelSize.Width != width || _frame.PixelSize.Height != height)
            _frame = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var locked = _frame.Lock())
            for (var y = 0; y < height; y++)
                Marshal.Copy(bgra, y * width * 4, locked.Address + y * locked.RowBytes, width * 4);
        InvalidateVisual();
    }

    private (float W, float H) Canvas => Compositor.CanvasSize(Portrait) is var (w, h) ? (w, h) : default;

    /// <summary>Where the canvas sits inside this control.</summary>
    private Rect Picture
    {
        get
        {
            var (w, h) = Canvas;
            // Fitted leaves a margin, so handles at the edges can still be grabbed.
            var unit = _zoom ?? Math.Max(0.01, Math.Min((Bounds.Width - 40) / w, (Bounds.Height - 40) / h));
            return new Rect((Bounds.Width - w * unit) / 2 + _pan.X, (Bounds.Height - h * unit) / 2 + _pan.Y, w * unit, h * unit);
        }
    }

    /// <summary>The items showing now, topmost first.</summary>
    private IEnumerable<long> Showing()
    {
        for (var i = Timeline.Layers.Count - 1; i >= 0; i--)
        {
            var l = Timeline.Layers[i];
            if (!l.Hidden && Position >= l.StartMs && Position < l.StartMs + l.DurationMs) yield return l.Id;
        }
        if (Timeline.ClipAt(Position) is var (clip, _)) yield return clip.Id;
    }

    private Xform? TransformOf(long id)
    {
        if (Timeline.Layers.FirstOrDefault(l => l.Id == id) is { } layer) return layer.Transform;
        if (Timeline.ClipAt(Position) is var (clip, offset) && clip.Id == id) return clip.TransformAt(offset);
        return null;
    }

    /// <summary>The item's centre and size in this control's coordinates.</summary>
    private (Point Centre, double W, double H)? Box(long id, Xform t)
    {
        if (Compositor.ContentSize(Timeline, id) is not var (cw, ch)) return null;
        var text = Timeline.Layers.Any(l => l.Id == id && l.Kind == LayerKind.TEXT);
        var (canvasW, canvasH) = Canvas;
        var (w, h) = Compositor.SizeOnCanvas(text, cw, ch, canvasW, canvasH, t.Scale);
        var p = Picture;
        var unit = p.Width / canvasW;
        return (new Point(p.X + p.Width * (0.5 + t.X), p.Y + p.Height * (0.5 + t.Y)), w * unit, h * unit);
    }

    private static Point Turned(Point offset, double degrees)
    {
        var r = degrees * Math.PI / 180;
        return new Point(offset.X * Math.Cos(r) - offset.Y * Math.Sin(r), offset.X * Math.Sin(r) + offset.Y * Math.Cos(r));
    }

    private (long Id, Xform Transform, Point Centre, double W, double H)? SelectedBox()
    {
        if (SelectedId is not { } id || !Showing().Contains(id)) return null;
        var t = _drag != Drag.None ? _now : TransformOf(id);
        if (t is null || Box(id, t) is not var (centre, w, h)) return null;
        return (id, t, centre, w, h);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var p = Picture;
        context.FillRectangle(Brushes.Black, p);
        if (_frame is not null && !Timeline.IsEmpty) context.DrawImage(_frame, p);
        if (_guideX is { } gx) context.DrawLine(Guide, new Point(p.X + p.Width * gx, p.Y), new Point(p.X + p.Width * gx, p.Bottom));
        if (_guideY is { } gy) context.DrawLine(Guide, new Point(p.X, p.Y + p.Height * gy), new Point(p.Right, p.Y + p.Height * gy));
        if (SelectedBox() is not var (_, t, centre, w, h)) return;
        Point At(double x, double y) => centre + Turned(new Point(x, y), t.Rotation);
        var corners = new[] { At(-w / 2, -h / 2), At(w / 2, -h / 2), At(w / 2, h / 2), At(-w / 2, h / 2) };
        for (var i = 0; i < 4; i++) context.DrawLine(Selection, corners[i], corners[(i + 1) % 4]);
        foreach (var point in Handles(t, centre, w, h))
            context.FillRectangle(HandleFill, new Rect(point.X - Handle, point.Y - Handle, Handle * 2, Handle * 2));
        // The anchor point.
        var white = new Pen(Brushes.White, 1);
        context.DrawEllipse(null, white, centre, 5, 5);
        context.DrawLine(white, centre + new Point(-9, 0), centre + new Point(9, 0));
        context.DrawLine(white, centre + new Point(0, -9), centre + new Point(0, 9));
    }

    private static IEnumerable<Point> Handles(Xform t, Point centre, double w, double h)
    {
        foreach (var (x, y) in new[] { (-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1) })
            yield return centre + Turned(new Point(x * w / 2, y * h / 2), t.Rotation);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var properties = e.GetCurrentPoint(this).Properties;
        var at = e.GetPosition(this);
        if (properties.IsMiddleButtonPressed || (properties.IsLeftButtonPressed && Tool == ToolKind.Hand))
        {
            _panFrom = _pan;
            Begin(Drag.Pan, new Xform(), at, e);
            return;
        }
        if (!properties.IsLeftButtonPressed) return;
        if (Tool == ToolKind.Zoom)
        {
            Zoom = Scale * (e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? 1 / 1.5 : 1.5);
            return;
        }
        if (Tool == ToolKind.Select && SelectedBox() is var (_, t, centre, w, h)
            && Handles(t, centre, w, h).Any(p => Distance(at, p) <= Handle * 2.5))
        {
            Begin(Drag.Resize, t, at, e);
            return;
        }
        foreach (var id in Showing())
        {
            if (TransformOf(id) is not { } transform || Box(id, transform) is not var (c, bw, bh)) continue;
            var local = Turned(at - c, -transform.Rotation);
            if (Math.Abs(local.X) > bw / 2 || Math.Abs(local.Y) > bh / 2) continue;
            SelectedId = id;
            Selected?.Invoke(id);
            Begin(Tool == ToolKind.Rotate ? Drag.Turn : Drag.Move, transform, at, e);
            return;
        }
        // Turning can start outside the item.
        if (Tool == ToolKind.Rotate && SelectedBox() is var (_, selected, _, _, _))
        {
            Begin(Drag.Turn, selected, at, e);
            return;
        }
        SelectedId = null;
        Selected?.Invoke(null);
        InvalidateVisual();
    }

    private void Begin(Drag drag, Xform from, Point at, PointerPressedEventArgs e)
    {
        _drag = drag;
        _from = _now = from;
        _pressed = at;
        e.Pointer.Capture(this);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_drag == Drag.Pan)
        {
            _pan = _panFrom + (at - _pressed);
            InvalidateVisual();
            return;
        }
        if (_drag == Drag.None || SelectedId is not { } id || Box(id, _from) is not var (centre, _, _)) return;
        var p = Picture;
        var t = _from;
        switch (_drag)
        {
            case Drag.Move:
                t = t with { X = (float)Math.Clamp(_from.X + (at.X - _pressed.X) / p.Width, -1.5, 1.5), Y = (float)Math.Clamp(_from.Y + (at.Y - _pressed.Y) / p.Height, -1.5, 1.5) };
                break;
            case Drag.Resize:
                t = t with { Scale = (float)Math.Clamp(_from.Scale * Distance(at, centre) / Math.Max(1, Distance(_pressed, centre)), 0.05, 8) };
                break;
            case Drag.Turn:
                double Angle(Point q) => Math.Atan2(q.Y - centre.Y, q.X - centre.X) * 180 / Math.PI;
                var degrees = (_from.Rotation + Angle(at) - Angle(_pressed)) % 360;
                if (degrees > 180) degrees -= 360;
                if (degrees < -180) degrees += 360;
                t = t with { Rotation = (float)degrees };
                break;
        }
        _now = Snapped(id, t, _drag == Drag.Move, _drag == Drag.Turn, _drag == Drag.Resize);
        Previewing?.Invoke(id, _now);
        InvalidateVisual();
    }

    /// <summary>Applies the magnet, if it is on, and shows its guide lines.</summary>
    public Xform Snapped(long id, Xform t, bool move, bool turn, bool resize)
    {
        ClearGuides();
        if (!Snapping || Compositor.ContentSize(Timeline, id) is not var (cw, ch)) return t;
        var text = Timeline.Layers.Any(l => l.Id == id && l.Kind == LayerKind.TEXT);
        var (canvasW, canvasH) = Canvas;
        var (w, h) = Compositor.SizeOnCanvas(text, cw, ch, canvasW, canvasH, t.Scale);
        var reach = (float)(SnapReach * canvasW / Math.Max(1, Picture.Width));
        var result = Snap.Apply(t, w, h, canvasW, canvasH, reach, move, turn, resize);
        _guideX = result.GuideX;
        _guideY = result.GuideY;
        InvalidateVisual();
        return result.Transform;
    }

    public void ClearGuides()
    {
        _guideX = _guideY = null;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == Drag.None) return;
        var panned = _drag == Drag.Pan;
        _drag = Drag.None;
        e.Pointer.Capture(null);
        ClearGuides();
        if (panned) return;
        if (SelectedId is { } id && _now != _from) Committed?.Invoke(id, _now);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var step = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        Zoom = Scale * (step > 0 ? 1.1 : 1 / 1.1);
        e.Handled = true;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
