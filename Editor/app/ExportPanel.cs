using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using HIMAGINE.Shared;
using HLIB.Imaging;
using XIME.UI;

namespace HIMAGINE.Editor;

/// <summary>The export settings, in a blurred panel that drops down under the title bar.</summary>
internal sealed class ExportPanel
{
    private const double PanelWidth = 400;

    private readonly Panel _host;
    private readonly Canvas _layer = new();
    private readonly TextBlock _resolutionNote = Note(), _bitrateNote = Note(), _size = Note();
    private readonly long _durationMs;
    private readonly Action<ExportOptions> _changed;
    private readonly Action _closed;
    private LinearProgressBar _bitrate = null!;
    private bool _following;

    public ExportOptions Options { get; private set; }
    public bool IsOpen => _host.Children.Contains(_layer);

    public ExportPanel(Panel host, ExportOptions options, long durationMs, Action<ExportOptions> changed, Action closed)
    {
        _host = host;
        Options = options;
        _durationMs = durationMs;
        _changed = changed;
        _closed = closed;
    }

    /// <summary>Opens under <paramref name="anchor"/>, its right edge near the anchor's.</summary>
    public void Show(Control anchor)
    {
        var below = anchor.TranslatePoint(new Point(anchor.Bounds.Width, anchor.Bounds.Height), _host) ?? new Point(_host.Bounds.Width, 40);
        var left = Math.Clamp(below.X - PanelWidth + 60, 8, Math.Max(8, _host.Bounds.Width - PanelWidth - 8));
        var top = below.Y + 8;

        var column = new StackPanel { Spacing = 6, Margin = new Thickness(20, 14, 20, 16) };
        column.Children.Add(Heading("Resolution", _resolutionNote));
        column.Children.Add(Steps(Options.ResolutionStep, ExportOptions.ResolutionName, v => Change(Options with { ResolutionStep = v })));
        column.Children.Add(Heading("Frame rate", Note("Higher is smoother")));
        column.Children.Add(Steps(Options.FrameRateStep, v => $"{Editing.FrameRate(v)}", v => Change(Options with { FrameRateStep = v })));

        var flow = new CheckBox { IsChecked = Options.OpticalFlow, MinWidth = 0 };
        flow.IsCheckedChanged += (_, _) => Change(Options with { OpticalFlow = flow.IsChecked == true });
        var flowRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(flow, Dock.Right);
        flowRow.Children.Add(flow);
        var flowText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        flowText.Children.Add(Ui.Label("Optical flow", 14, Ui.Bright));
        flowText.Children.Add(Note("Builds in-between frames from motion. Exports slower."));
        flowRow.Children.Add(flowText);
        column.Children.Add(flowRow);

        column.Children.Add(Heading("Bitrate (Mbps)", _bitrateNote));
        var bitrate = Steps(Options.MbpsStep, v => $"{Editing.Mbps(v)}", v => { if (!_following) Change(Options with { ChosenMbpsStep = v }); });
        _bitrate = (LinearProgressBar)((Panel)bitrate).Children[0];
        column.Children.Add(bitrate);
        _size.HorizontalAlignment = HorizontalAlignment.Center;
        _size.Margin = new Thickness(0, 10, 0, 0);
        column.Children.Add(_size);
        Refresh();

        // Avalonia has no backdrop filter, so the glass is a picture of the window, blurred, behind a dark tint.
        var height = Math.Max(100, _host.Bounds.Height - top - 8); // the most the panel can need
        var snapshot = new RenderTargetBitmap(new PixelSize((int)_host.Bounds.Width, (int)_host.Bounds.Height));
        snapshot.Render(_host);
        const double spill = 40; // keeps the blurred picture's soft edges outside the panel
        var picture = new Image
        {
            Source = new CroppedBitmap(snapshot, new PixelRect((int)Math.Max(0, left - spill), (int)Math.Max(0, top - spill),
                (int)Math.Min(PanelWidth + spill * 2, _host.Bounds.Width - Math.Max(0, left - spill)),
                (int)Math.Min(height + spill * 2, _host.Bounds.Height - Math.Max(0, top - spill)))),
            Stretch = Stretch.Fill, Effect = new BlurEffect { Radius = 36 },
        };
        var behind = new Canvas();
        picture.Width = ((CroppedBitmap)picture.Source).Size.Width;
        picture.Height = ((CroppedBitmap)picture.Source).Size.Height;
        Canvas.SetLeft(picture, Math.Max(0, left - spill) - left);
        Canvas.SetTop(picture, Math.Max(0, top - spill) - top);
        behind.Children.Add(picture);

        var glass = new Panel();
        glass.Children.Add(behind);
        glass.Children.Add(new Border { Background = Brush.Parse("#B8202022") });
        glass.Children.Add(new ScrollViewer { Content = column });
        var card = new Border
        {
            Child = new Border { Child = glass, CornerRadius = new CornerRadius(16), ClipToBounds = true },
            Width = PanelWidth, MaxHeight = height, CornerRadius = new CornerRadius(16),
            BorderBrush = Brush.Parse("#30FFFFFF"), BorderThickness = new Thickness(1), BoxShadow = BoxShadows.Parse("0 12 40 0 #A0000000"),
        };
        card.PointerPressed += (_, e) => e.Handled = true;

        // The dimmed area starts under the anchor, so Export and the resolution button stay in reach.
        var shade = new Border { Background = Brush.Parse("#66000000"), Width = _host.Bounds.Width, Height = Math.Max(0, _host.Bounds.Height - top + 4) };
        Canvas.SetTop(shade, top - 4);
        shade.PointerPressed += (_, _) => Close();
        Canvas.SetLeft(card, left);
        Canvas.SetTop(card, top);
        _layer.Children.Add(shade);
        _layer.Children.Add(card);
        _host.Children.Add(_layer);
    }

    public void Close()
    {
        if (!_host.Children.Remove(_layer)) return;
        _closed();
    }

    private void Change(ExportOptions next)
    {
        Options = next;
        Refresh();
        _changed(next);
    }

    private void Refresh()
    {
        _resolutionNote.Text = Options.ShortSide switch
        {
            480 => "Small files, soft picture",
            720 => "Standard definition for sharing",
            1080 => "Full HD, right for most videos",
            1440 => "Sharper than Full HD",
            _ => "Ultra HD, large files",
        };
        _bitrateNote.Text = $"Recommended for this video ({Editing.Mbps(Options.RecommendedMbpsStep)})";
        _size.Text = $"Estimated file size: {Editing.Bytes(_durationMs, Options.Mbps) / 1_000_000} MB";
        if (_bitrate is not null && Options.ChosenMbpsStep < 0)
        {
            _following = true;
            _bitrate.Value = Options.RecommendedMbpsStep;
            _following = false;
        }
    }

    private static TextBlock Note(string text = "")
    {
        var note = Ui.Label(text, 11, Ui.Muted);
        note.VerticalAlignment = VerticalAlignment.Center;
        return note;
    }

    private static Control Heading(string text, TextBlock note)
    {
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        note.HorizontalAlignment = HorizontalAlignment.Right;
        var title = Ui.Label(text, 14, Ui.Bright);
        DockPanel.SetDock(title, Dock.Left);
        row.Children.Add(title);
        row.Children.Add(note);
        return row;
    }

    /// <summary>A slider that stops on five values, with their names under it.</summary>
    private static Control Steps(int step, Func<int, string> name, Action<int> changed)
    {
        var slider = new LinearProgressBar
        {
            Minimum = 0, Maximum = Editing.Steps - 1, Value = step, Step = 1, Margin = new Thickness(0, 2),
            ValueFormat = v => name((int)Math.Round(v)),
        };
        slider.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) changed((int)Math.Round(slider.Value)); };
        // The names sit under the bar, not under the value written after it.
        var names = new Grid { ColumnDefinitions = new ColumnDefinitions("*,2*,2*,2*,*"), Margin = new Thickness(0, 0, 38, 0) };
        for (var i = 0; i < Editing.Steps; i++)
        {
            var label = Ui.Label(name(i), 10, Ui.Muted);
            label.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == Editing.Steps - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            Grid.SetColumn(label, i);
            names.Children.Add(label);
        }
        var box = new StackPanel();
        box.Children.Add(slider);
        box.Children.Add(names);
        return box;
    }
}
