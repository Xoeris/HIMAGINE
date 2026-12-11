using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace HIMAGINE.Editor;

/// <summary>A blue number: drag sideways to change it, or click it and type.</summary>
internal sealed class ScrubValue : Border
{
    private readonly double _min, _max, _step;
    private readonly string _suffix;
    private readonly TextBlock _text;
    private double _value, _from, _pressedX;
    private bool _pressed, _dragged;

    /// <summary>The value while it is being dragged.</summary>
    public Action<double>? Preview { get; set; }
    /// <summary>The value settled on, and whether it was dragged there rather than typed.</summary>
    public Action<double, bool>? Commit { get; set; }

    public ScrubValue(double value, double min, double max, double step = 1, string suffix = "")
    {
        _value = value;
        _min = min;
        _max = max;
        _step = step;
        _suffix = suffix;
        _text = new TextBlock { Foreground = Ui.Hot, FontSize = 12, TextDecorations = TextDecorations.Underline, Text = Format(value) };
        Child = _text;
        MinWidth = 44;
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
    }

    private string Format(double v) => v.ToString("0.#", CultureInfo.InvariantCulture) + _suffix;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Child != _text || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressed = true;
        _dragged = false;
        _from = _value;
        _pressedX = e.GetPosition(this).X;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_pressed) return;
        var dx = e.GetPosition(this).X - _pressedX;
        if (!_dragged && Math.Abs(dx) < 3) return;
        _dragged = true;
        _value = Math.Clamp(_from + dx * _step, _min, _max);
        _text.Text = Format(_value);
        Preview?.Invoke(_value);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pressed) return;
        _pressed = false;
        e.Pointer.Capture(null);
        if (!_dragged) Type();
        else if (_value != _from) Commit?.Invoke(_value, true);
    }

    private void Type()
    {
        var box = new TextBox { Text = _value.ToString("0.#", CultureInfo.InvariantCulture), FontSize = 12, Width = 70, Padding = new Thickness(4, 0), MinHeight = 18 };
        var done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            Child = _text;
            if (keep && double.TryParse((box.Text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var typed))
            {
                var next = Math.Clamp(typed, _min, _max);
                if (next == _value) return;
                _value = next;
                _text.Text = Format(next);
                Commit?.Invoke(next, false);
            }
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Finish(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { Finish(false); e.Handled = true; }
        };
        box.LostFocus += (_, _) => Finish(true);
        Child = box;
        box.AttachedToVisualTree += (_, _) => { box.Focus(); box.SelectAll(); };
    }
}
