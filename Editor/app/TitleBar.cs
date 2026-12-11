using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace HIMAGINE.Editor;

/// <summary>
/// HENGINE's title bar for HIMAGINE: the window draws into the system's title bar, with the wordmark and the menu on
/// the left, the rest of the bar for dragging, and the caption buttons from Chrome.axaml at the right.
/// </summary>
internal static class TitleBar
{
    public const double Height = 37.5;
    private const double CaptionButtons = 138;

    public static Control Build(Window window, string assembly, Control? menu = null)
    {
        window.WindowDecorations = WindowDecorations.Full;
        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaTitleBarHeightHint = Height;

        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 1, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(OperatingSystem.IsMacOS() ? 78 : 14, 0, 10, 0), IsHitTestVisible = false,
        };
        brand.Children.Add(new Image { Source = new Bitmap(AssetLoader.Open(new Uri($"avares://{assembly}/Assets/logo-mark.png"))), Height = 15 });
        brand.Children.Add(new TextBlock
        {
            Text = "IMAGINE", FontSize = 14, FontWeight = FontWeight.Black, FontStyle = FontStyle.Italic,
            Foreground = Brush.Parse("#FFDE00"), VerticalAlignment = VerticalAlignment.Center,
        });

        var bar = new DockPanel { Height = Height };
        var captionSpace = Draggable(window, new Border { Width = CaptionButtons, IsVisible = !OperatingSystem.IsMacOS() });
        DockPanel.SetDock(captionSpace, Dock.Right);
        bar.Children.Add(captionSpace);
        DockPanel.SetDock(brand, Dock.Left);
        bar.Children.Add(brand);
        if (menu is not null)
        {
            menu.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(menu, Dock.Left);
            bar.Children.Add(menu);
        }
        bar.Children.Add(Draggable(window, new Border()));
        return new Border
        {
            Child = bar, Background = Brush.Parse("#181818"), BorderBrush = Brush.Parse("#2B2B2B"),
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
    }

    /// <summary>Empty title bar: drag to move, double-click to maximize.</summary>
    private static Border Draggable(Window window, Border area)
    {
        area.Background = Brushes.Transparent;
        WindowDecorationProperties.SetElementRole(area, Avalonia.Input.WindowDecorationsElementRole.TitleBar);
        area.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(window).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else window.BeginMoveDrag(e);
            // Handled here, so the system does not act on the same click a second time.
            e.Handled = true;
        };
        return area;
    }
}
