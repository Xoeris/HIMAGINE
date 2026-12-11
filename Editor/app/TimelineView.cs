using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HIMAGINE.Shared;

namespace HIMAGINE.Editor;

/// <summary>
/// The timeline panel: on the left one row per layer with its switches, number and name, topmost first, then the main
/// video and the sounds; on the right the ruler and the bars. Click the ruler to move the playhead, drag a selected
/// layer or sound to move it, and drag either end of a selected clip, layer or sound to trim or extend it. The wheel scrolls rows, with Shift scrolls time, with Ctrl zooms.
/// </summary>
internal sealed class TimelineView : Control
{
    public const double Outline = 340, Ruler = 30, RowHeight = 24;
    private const double Left = 12, EdgeWidth = 8, EyeX = 8, SpeakerX = 30, TagX = 56, NumberX = 76, NameX = 100;

    /// <param name="SourceMs">Length of the media behind it, or 0 if it can be any length.</param>
    /// <param name="Clip">Part of the main video, whose clips follow each other without gaps.</param>
    private sealed record Bar(long Id, long StartMs, long DurationMs, long SourceInMs, long SourceMs, double Speed,
        string Label, bool Clip, IReadOnlyList<ScaleKey>? Keys = null);
    private sealed record Row(string Name, string Color, bool? Shown, bool? Audible, long? Id, List<Bar> Bars);

    private static readonly IPen Grid = new Pen(Brush.Parse("#161616"), 1);
    private static readonly Geometry Eye = Geometry.Parse("M0,5 C3,0 11,0 14,5 C11,10 3,10 0,5 Z M5,5 A2,2 0 1 0 9,5 A2,2 0 1 0 5,5 Z");
    private static readonly Geometry Speaker = Geometry.Parse("M0,3 L3,3 L7,0 L7,10 L3,7 L0,7 Z M9,2 Q12,5 9,8");

    private double _pixelsPerSecond = 90;
    private double _scroll, _scrollY;
    private Bar? _drag;
    private enum Edge { Whole, Start, End }
    private Edge _edge;
    private bool _scrubbing;
    private long _dragStart, _dragDuration, _dragSourceIn;
    private double _pressedX;

    private Timeline _timeline = Timeline.Empty;
    public Timeline Timeline
    {
        get => _timeline;
        set { _timeline = value; ClampScrollY(); InvalidateVisual(); }
    }

    public long? SelectedId { get; set; }
    public long Position { get; private set; }

    public double PixelsPerSecond
    {
        get => _pixelsPerSecond;
        set
        {
            var next = Math.Clamp(value, 8, 600);
            if (Math.Abs(next - _pixelsPerSecond) < 0.01) return;
            _pixelsPerSecond = next;
            ZoomChanged?.Invoke();
            InvalidateVisual();
        }
    }

    public event Action<long>? Seeked;
    public event Action<long?>? Selected;
    public event Action? ZoomChanged;
    /// <summary>A bar was moved or trimmed: its id, new start, length and place in its media.</summary>
    public event Action<long, long, long, long>? Retimed;
    /// <summary>An end is being dragged: the same values so far, and the moment on the timeline to show.</summary>
    public event Action<long, long, long, long, long>? Trimming;
    public event Action<long>? EyeClicked;
    /// <summary>The transition button between two clips or layers was clicked: the id of the one after it.</summary>
    public event Action<long>? TransitionClicked;
    /// <summary>A speaker switch: the item's id, or null for the main video row.</summary>
    public event Action<long?>? SpeakerClicked;

    public TimelineView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>Moves the playhead, scrolling to keep it in sight.</summary>
    public void SetPosition(long ms)
    {
        Position = ms;
        var x = Left + ms / 1000.0 * _pixelsPerSecond;
        var width = Bounds.Width - Outline;
        // Before the first layout there is no width to keep it within.
        if (width > 0 && (x - _scroll > width - 40 || x < _scroll + Left))
            _scroll = Math.Max(0, x - width / 3);
        InvalidateVisual();
    }

    private List<Row> Rows()
    {
        var rows = new List<Row>();
        for (var i = _timeline.Layers.Count - 1; i >= 0; i--)
        {
            var l = _timeline.Layers[i];
            var text = l.Kind == LayerKind.TEXT;
            var name = text ? l.Text.Replace('\n', ' ') : l.Name;
            rows.Add(new Row((text ? "T  " : "") + name, text ? "#A33838" : l.Kind == LayerKind.VIDEO ? "#4A5896" : "#7A4E96",
                !l.Hidden, l.Kind == LayerKind.VIDEO ? !l.Muted : null, l.Id,
                new() { new Bar(l.Id, l.StartMs, l.DurationMs, l.SourceInMs, l.Kind == LayerKind.VIDEO ? l.SourceDurationMs : 0, 1, name, false) }));
        }
        if (_timeline.Clips.Count > 0)
        {
            long start = 0;
            var bars = new List<Bar>();
            foreach (var c in _timeline.Clips)
            {
                var label = c.Name + (c.Speed != 1 ? "  " + SpeedLabel(c.Speed) : "");
                bars.Add(new Bar(c.Id, start, c.DurationMs, c.SourceInMs, c.SourceDurationMs, c.Speed, label, true, c.Keys));
                start += c.DurationMs;
            }
            rows.Add(new Row("Main video", "#8C7B55", null, _timeline.Clips.Any(c => !c.Muted), null, bars));
        }
        foreach (var a in _timeline.Audio)
            rows.Add(new Row("♪  " + a.Name, "#2F7D63", null, !a.Muted, a.Id,
                new() { new Bar(a.Id, a.StartMs, a.DurationMs, a.SourceInMs, a.SourceDurationMs, 1, a.Name, false) }));
        return rows;
    }

    public static string SpeedLabel(float speed) => speed.ToString("0.##", CultureInfo.InvariantCulture) + "×";

    /// <summary>Hours, minutes, seconds and frames at 30 per second.</summary>
    public static string Timecode(long ms)
    {
        var frames = (long)Math.Round(ms * 30 / 1000.0);
        return $"{frames / 108000}:{frames / 1800 % 60:00}:{frames / 30 % 60:00}:{frames % 30:00}";
    }

    private double XOf(long ms) => Outline + Left + ms / 1000.0 * _pixelsPerSecond - _scroll;

    private Rect RectOf(Bar bar, int row)
    {
        var dragged = _drag?.Id == bar.Id;
        var start = dragged ? _dragStart : bar.StartMs;
        var length = dragged ? _dragDuration : bar.DurationMs;
        if (_drag is { Clip: true } trimmed && bar.Clip)
        {
            // The left end follows the pointer; dragging the right end pushes the later clips along.
            if (dragged && _edge == Edge.Start) start = trimmed.StartMs + trimmed.DurationMs - _dragDuration;
            else if (!dragged && _edge == Edge.End && bar.StartMs > trimmed.StartMs) start += _dragDuration - trimmed.DurationMs;
        }
        return new Rect(XOf(start), Ruler + row * RowHeight - _scrollY + 3, Math.Max(4, length / 1000.0 * _pixelsPerSecond), RowHeight - 6);
    }

    /// <summary>The transition buttons where one clip or layer hands over to the next.</summary>
    private IEnumerable<(long Id, Rect Button, int Effect)> Joins(List<Row> rows)
    {
        for (var i = 0; i < rows.Count; i++)
            foreach (var bar in rows[i].Bars)
            {
                var clip = _timeline.Clips.FirstOrDefault(c => c.Id == bar.Id);
                var layer = _timeline.Layers.FirstOrDefault(l => l.Id == bar.Id);
                var follows = clip is not null ? _timeline.Clips[0].Id != clip.Id
                    : layer is not null && _timeline.Layers.Any(o => o.Id != layer.Id && Math.Abs(o.StartMs + o.DurationMs - layer.StartMs) <= 100);
                if (!follows) continue;
                // The cuts beside the selected clip make room for its handles.
                if (clip is not null && _timeline.Clips.FirstOrDefault(c => c.Id == SelectedId) is { } chosen)
                {
                    var at = _timeline.Clips.ToList().FindIndex(c => c.Id == clip.Id);
                    var picked = _timeline.Clips.ToList().FindIndex(c => c.Id == chosen.Id);
                    if (at == picked || at == picked + 1) continue;
                }
                var r = RectOf(bar, i);
                yield return (bar.Id, new Rect(r.X - 10, r.Center.Y - 10, 20, 20), (clip?.Fx ?? layer?.Fx) is { Length: 3 } fx ? fx[0] : 0);
            }
    }

    private static void Draw(DrawingContext context, string text, double size, IBrush brush, Point at, double maxWidth)
    {
        if (maxWidth < 10) return;
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush)
        {
            MaxTextWidth = maxWidth, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };
        context.DrawText(formatted, at);
    }

    private static void Icon(DrawingContext context, Geometry shape, bool on, Point at)
    {
        context.DrawRectangle(Ui.Field, null, new Rect(at.X - 2, at.Y - 4, 19, 18), 3, 3);
        if (!on) return;
        using (context.PushTransform(Matrix.CreateTranslation(at.X + 0.5, at.Y)))
            context.DrawGeometry(null, new Pen(Ui.Text, 1.2), shape);
    }

    private const double HandleWidth = 9;

    /// <summary>The two tabs outside the ends of the selected bar, to drag it shorter or longer.</summary>
    private static void DrawHandles(DrawingContext context, Rect r)
    {
        context.DrawRectangle(null, new Pen(Brushes.White, 2), r, 2, 2);
        foreach (var x in new[] { r.X - HandleWidth, r.Right })
        {
            context.DrawRectangle(Brushes.White, null, new Rect(x, r.Y - 1, HandleWidth, r.Height + 2), 3, 3);
            context.DrawLine(new Pen(Brushes.Black, 1.5), new Point(x + HandleWidth / 2, r.Y + 4), new Point(x + HandleWidth / 2, r.Bottom - 4));
        }
    }

    /// <summary>Which end of a bar a point takes hold of: its handle, or just inside it.</summary>
    private static Edge EndAt(Point at, Rect r)
    {
        var reach = Math.Min(EdgeWidth, r.Width / 3);
        if (at.X >= r.X - HandleWidth - 3 && at.X <= r.X + reach) return Edge.Start;
        if (at.X >= r.Right - reach && at.X <= r.Right + HandleWidth + 3) return Edge.End;
        return Edge.Whole;
    }

    private void BeginDrag(Bar bar, Edge edge, double x)
    {
        _edge = edge;
        _drag = bar;
        _dragStart = bar.StartMs;
        _dragDuration = bar.DurationMs;
        _dragSourceIn = bar.SourceInMs;
        _pressedX = x;
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        context.FillRectangle(Ui.TimelineBg, new Rect(Bounds.Size));
        var rows = Rows();
        using (context.PushClip(new Rect(0, Ruler, width, Math.Max(0, Bounds.Height - Ruler))))
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var y = Ruler + i * RowHeight - _scrollY;
                var selected = row.Bars.Any(b => b.Id == SelectedId);
                context.FillRectangle(selected ? Ui.RowSelected : Ui.Card, new Rect(0, y, Outline, RowHeight));
                if (row.Shown is { } shown) Icon(context, Eye, shown, new Point(EyeX, y + 7));
                if (row.Audible is { } audible) Icon(context, Speaker, audible, new Point(SpeakerX, y + 7));
                context.FillRectangle(Brush.Parse(row.Color), new Rect(TagX, y + 6, 12, 12));
                Draw(context, (i + 1).ToString(), 12, Ui.Muted, new Point(NumberX, y + 4), 22);
                Draw(context, row.Name, 12, Ui.Bright, new Point(NameX, y + 4), Outline - NameX - 6);
                context.DrawLine(Grid, new Point(0, y + RowHeight), new Point(width, y + RowHeight));
            }
            using (context.PushClip(new Rect(Outline, Ruler, Math.Max(0, width - Outline), Math.Max(0, Bounds.Height - Ruler))))
                for (var i = 0; i < rows.Count; i++)
                    foreach (var bar in rows[i].Bars)
                    {
                        var r = RectOf(bar, i);
                        if (r.Right < Outline || r.X > width) continue;
                        var selected = bar.Id == SelectedId;
                        context.DrawRectangle(Brush.Parse(rows[i].Color), new Pen(selected ? Ui.Bright : Ui.TimelineBg, 1), r, 2, 2);
                        var textX = Math.Max(r.X, Outline) + 6;
                        Draw(context, bar.Label, 11, Brushes.White, new Point(textX, r.Y + 2), r.Right - textX - 6);
                        foreach (var key in bar.Keys ?? Array.Empty<ScaleKey>())
                        {
                            var x = r.X + key.AtMs / 1000.0 * _pixelsPerSecond;
                            using (context.PushTransform(Matrix.CreateRotation(Math.PI / 4) * Matrix.CreateTranslation(x, r.Bottom - 4)))
                                context.FillRectangle(Brush.Parse("#F5D76E"), new Rect(-3, -3, 6, 6));
                        }
                    }
            using (context.PushClip(new Rect(Outline, Ruler, Math.Max(0, width - Outline), Math.Max(0, Bounds.Height - Ruler))))
                for (var i = 0; i < rows.Count; i++)
                    foreach (var bar in rows[i].Bars.Where(b => b.Id == SelectedId))
                        DrawHandles(context, RectOf(bar, i));
            using (context.PushClip(new Rect(Outline, Ruler, Math.Max(0, width - Outline), Math.Max(0, Bounds.Height - Ruler))))
                foreach (var (_, button, effect) in Joins(rows))
                {
                    context.DrawRectangle(effect != 0 ? Brush.Parse("#FFD600") : Brushes.White, null, button, 5, 5);
                    TransitionIcon.Draw(context, effect, button.Deflate(3), Brushes.Black);
                }
        }
        context.FillRectangle(Ui.Card, new Rect(0, 0, width, Ruler));
        Draw(context, "Layer Name", 11, Ui.Muted, new Point(NameX, 8), 100);
        Draw(context, "#", 11, Ui.Muted, new Point(NumberX, 8), 20);
        context.DrawLine(Grid, new Point(0, Ruler), new Point(width, Ruler));
        context.DrawLine(new Pen(Ui.Bg, 2), new Point(Outline, 0), new Point(Outline, Bounds.Height));
        using (context.PushClip(new Rect(Outline, 0, Math.Max(0, width - Outline), Bounds.Height)))
        {
            // A label every second, spread out when zoomed far out.
            var every = Math.Max(1, (int)Math.Ceiling(60 / _pixelsPerSecond));
            for (var s = (int)(_scroll / _pixelsPerSecond) / every * every; ; s += every)
            {
                var x = XOf(s * 1000L);
                if (x > width) break;
                context.DrawLine(new Pen(Ui.Line, 1), new Point(x, 20), new Point(x, Ruler));
                Draw(context, s < 60 ? $"{s:00}s" : $"{s / 60}:{s % 60:00}", 10, Ui.Muted, new Point(x + 3, 7), 44);
            }
            var head = XOf(Position);
            context.DrawLine(new Pen(Ui.Accent, 1), new Point(head, 12), new Point(head, Bounds.Height));
            context.DrawGeometry(Ui.Accent, null, Geometry.Parse(string.Create(CultureInfo.InvariantCulture,
                $"M{head - 6},10 L{head + 6},10 L{head + 6},18 L{head},25 L{head - 6},18 Z")));
        }
    }

    private long TimeAt(double x) => Math.Clamp((long)((x - Outline + _scroll - Left) / _pixelsPerSecond * 1000), 0, _timeline.TotalMs);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var at = e.GetPosition(this);
        var rows = Rows();
        var index = at.Y >= Ruler ? (int)((at.Y - Ruler + _scrollY) / RowHeight) : -1;
        var row = index >= 0 && index < rows.Count ? rows[index] : null;
        if (at.X < Outline)
        {
            if (row is null) { if (at.Y >= Ruler) Select(null); return; }
            if (at.X < SpeakerX - 3 && row.Shown is not null) EyeClicked?.Invoke(row.Id!.Value);
            else if (at.X >= SpeakerX - 3 && at.X < TagX - 3 && row.Audible is not null) SpeakerClicked?.Invoke(row.Id);
            // The main video's row stands for the clip under the playhead.
            else Select(row.Id ?? _timeline.ClipAt(Position)?.Clip.Id);
            return;
        }
        // The selected bar's handles come first: they reach a little outside it.
        if (row?.Bars.FirstOrDefault(b => b.Id == SelectedId) is { } chosen && EndAt(at, RectOf(chosen, index)) is var end and not Edge.Whole)
        {
            e.Pointer.Capture(this);
            BeginDrag(chosen, end, at.X);
            return;
        }
        if (at.Y > Ruler && Joins(rows).Where(j => j.Button.Contains(at)).Select(j => (long?)j.Id).FirstOrDefault() is { } join)
        {
            TransitionClicked?.Invoke(join);
            return;
        }
        e.Pointer.Capture(this);
        var hit = row?.Bars.FirstOrDefault(b => RectOf(b, index).Contains(at));
        if (hit is null)
        {
            _scrubbing = true;
            if (at.Y > Ruler) Select(null);
            Seeked?.Invoke(TimeAt(at.X));
        }
        else if (hit.Id == SelectedId && !hit.Clip) BeginDrag(hit, Edge.Whole, at.X);
        else Select(hit.Id);
        InvalidateVisual();
    }

    private void Select(long? id)
    {
        SelectedId = id;
        Selected?.Invoke(id);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_scrubbing) { Seeked?.Invoke(TimeAt(at.X)); return; }
        if (_drag is null)
        {
            // A sideways arrow over an end that can be dragged.
            var rows = Rows();
            var index = at.Y >= Ruler ? (int)((at.Y - Ruler + _scrollY) / RowHeight) : -1;
            var over = at.X >= Outline && index >= 0 && index < rows.Count
                && rows[index].Bars.FirstOrDefault(b => b.Id == SelectedId) is { } bar && EndAt(at, RectOf(bar, index)) != Edge.Whole;
            Cursor = over ? new Cursor(StandardCursorType.SizeWestEast) : Cursor.Default;
            return;
        }
        var delta = (long)((at.X - _pressedX) / _pixelsPerSecond * 1000);
        if (_edge == Edge.Whole)
            _dragStart = Math.Clamp(_drag.StartMs + delta, 0, Math.Max(0, _timeline.TotalMs - 100));
        else
        {
            // HLIB.Imaging.Editing keeps the ends inside the media.
            (_dragStart, _dragDuration, _dragSourceIn) = HLIB.Imaging.Editing.Trim(_edge == Edge.Start, delta, _drag.SourceMs, _drag.Speed,
                _drag.Clip, _drag.StartMs, _drag.DurationMs, _drag.SourceInMs);
            var show = _edge == Edge.Start ? _dragStart : _dragStart + _dragDuration - 40;
            Trimming?.Invoke(_drag.Id, _dragStart, _dragDuration, _dragSourceIn, Math.Max(0, show));
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _scrubbing = false;
        e.Pointer.Capture(null);
        if (_drag is not { } bar) return;
        _drag = null;
        if (_dragStart != bar.StartMs || _dragDuration != bar.DurationMs || _dragSourceIn != bar.SourceInMs)
            Retimed?.Invoke(bar.Id, _dragStart, _dragDuration, _dragSourceIn);
        InvalidateVisual();
    }

    private void ClampScrollY() =>
        _scrollY = Math.Clamp(_scrollY, 0, Math.Max(0, Rows().Count * RowHeight - Math.Max(0, Bounds.Height - Ruler)));

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var step = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            // Zoom around the pointer.
            var x = Math.Max(0, e.GetPosition(this).X - Outline);
            var seconds = (x + _scroll - Left) / _pixelsPerSecond;
            PixelsPerSecond *= step > 0 ? 1.2 : 1 / 1.2;
            _scroll = Math.Max(0, seconds * _pixelsPerSecond + Left - x);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Delta.Y == 0)
        {
            var end = Left + _timeline.TotalMs / 1000.0 * _pixelsPerSecond;
            _scroll = Math.Clamp(_scroll - step * 60, 0, Math.Max(0, end - (Bounds.Width - Outline) / 2));
        }
        else
        {
            _scrollY -= step * RowHeight;
            ClampScrollY();
        }
        InvalidateVisual();
        e.Handled = true;
    }
}
