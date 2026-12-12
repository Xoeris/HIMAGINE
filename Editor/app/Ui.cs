using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HIMAGINE.Editor;

/// <summary>The colours and few widgets the apps are built from: flat dark panels with a blue accent, after EffectCraft.</summary>
internal static class Ui
{
    public static readonly IBrush Accent = Brush.Parse("#38BDF8");
    public static readonly IBrush Hot = Brush.Parse("#3D8FF5");
    public static readonly IBrush Bg = Brush.Parse("#121212");
    public static readonly IBrush Header = Brush.Parse("#1F1F1F");
    public static readonly IBrush Card = Brush.Parse("#232323");
    public static readonly IBrush RowAlt = Brush.Parse("#272727");
    public static readonly IBrush RowSelected = Brush.Parse("#3A3A3A");
    public static readonly IBrush TimelineBg = Brush.Parse("#1B1B1B");
    public static readonly IBrush Field = Brush.Parse("#171717");
    public static readonly IBrush Line = Brush.Parse("#3A3A3A");
    public static readonly IBrush Text = Brush.Parse("#C8C8C8");
    public static readonly IBrush Bright = Brush.Parse("#E3E3E3");
    public static readonly IBrush Muted = Brush.Parse("#9A9A9A");

    public static TextBlock Label(string text, double size = 12, IBrush? brush = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = brush ?? Text, VerticalAlignment = VerticalAlignment.Center,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    public static Button Pill(string text, Action click, bool primary = false)
    {
        var b = new Button
        {
            Content = text, FontSize = 12, CornerRadius = new CornerRadius(4), Padding = new Thickness(14, 5),
            Background = primary ? Accent : Brush.Parse("#333333"), Foreground = primary ? Brushes.White : Bright,
        };
        b.Click += (_, _) => click();
        return b;
    }

    public static Button IconButton(string icon, string tip, Action click, IBrush? brush = null)
    {
        var b = new Button
        {
            Content = new SvgIcon { Icon = icon, Width = 16, Height = 16, Foreground = brush ?? Text },
            Background = Brushes.Transparent, Padding = new Thickness(6), CornerRadius = new CornerRadius(4), MinHeight = 0, MinWidth = 0,
        };
        ToolTip.SetTip(b, tip);
        Avalonia.Automation.AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>A panel's title, underlined the way the active tab is.</summary>
    public static Control Tab(TextBlock title)
    {
        title.Foreground = Bright;
        return new Border
        {
            Child = title, BorderBrush = Bright, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 2),
            Margin = new Thickness(14, 8), HorizontalAlignment = HorizontalAlignment.Left,
        };
    }
}
