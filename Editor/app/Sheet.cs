using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HIMAGINE.Editor;

/// <summary>A dialog over the window, with a title, any content and a row of buttons.</summary>
internal sealed class Sheet
{
    private readonly Panel _host;
    private readonly Grid _layer = new();
    private readonly StackPanel _body = new() { Spacing = 12 };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };

    /// <summary>Runs when the dialog is dismissed by Escape or a click outside it.</summary>
    public Action? Cancelled { get; set; }
    /// <summary>False leaves only the buttons to close it.</summary>
    public bool Cancelable { get; set; } = true;

    public static Sheet? Current { get; private set; }

    public Sheet(Panel host, string title)
    {
        _host = host;
        _body.Children.Add(Ui.Label(title, 15, Ui.Bright, bold: true));
    }

    public Sheet Content(Control content) { _body.Children.Add(content); return this; }

    public Sheet Message(string text)
    {
        var label = Ui.Label(text, 12, Ui.Muted);
        label.TextWrapping = TextWrapping.Wrap;
        return Content(label);
    }

    public Sheet Button(string text, Action? click = null, bool primary = false, bool closes = true)
    {
        _buttons.Children.Add(Ui.Pill(text, () => { if (closes) Close(); click?.Invoke(); }, primary));
        return this;
    }

    public Sheet Show()
    {
        Current?.Cancel();
        var shade = new Border { Background = Brush.Parse("#99000000") };
        shade.PointerPressed += (_, _) => Cancel();
        _body.Children.Add(_buttons);
        var card = new Border
        {
            Background = Ui.Card, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(20, 16), Margin = new Thickness(16),
            Width = 440, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Child = _body, BoxShadow = BoxShadows.Parse("0 8 30 0 #80000000"),
        };
        _layer.Children.Add(shade);
        _layer.Children.Add(card);
        _layer.Classes.Add("glass-layer");
        _host.Children.Add(_layer);
        Current = this;
        return this;
    }

    public void Close()
    {
        _host.Children.Remove(_layer);
        if (Current == this) Current = null;
    }

    public void Cancel()
    {
        if (!Cancelable) return;
        Close();
        Cancelled?.Invoke();
    }
}
