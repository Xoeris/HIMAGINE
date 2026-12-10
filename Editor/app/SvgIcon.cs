using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Platform;

namespace HIMAGINE.Editor;

/// <summary>
/// Renders a monochrome SVG icon (24x24 viewBox, one or more &lt;path&gt; elements) from an Avalonia resource.
/// Stroke and "currentColor" fills follow the inherited Foreground, so icons react to hover/selected button states.
/// </summary>
public sealed class SvgIcon : Viewbox
{
    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<SvgIcon, string?>(nameof(Source));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<SvgIcon>();

    private readonly Canvas _canvas = new() { Width = 24, Height = 24 };

    public SvgIcon()
    {
        Child = _canvas;
        Width = 16;
        Height = 16;
        IsHitTestVisible = false;
    }

    public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <summary>Shorthand so code can set an icon by file name, e.g. "play".</summary>
    public string? Icon { set => Source = value is null ? null : $"avares://HIMAGINE/Assets/Icons/{value}.svg"; }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty) Load();
    }

    private void Load()
    {
        _canvas.Children.Clear();
        if (string.IsNullOrEmpty(Source)) return;
        using var stream = AssetLoader.Open(new Uri(Source));
        var doc = XDocument.Load(stream);
        var root = doc.Root!;
        double strokeWidth = double.TryParse((string?)root.Attribute("stroke-width"), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var sw) ? sw : 1.8;
        foreach (var el in root.Descendants().Where(e => e.Name.LocalName == "path"))
        {
            var path = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse((string)el.Attribute("d")!),
                StrokeThickness = strokeWidth,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round,
            };
            path.Bind(Shape.StrokeProperty, this.GetObservable(ForegroundProperty));
            if ((string?)el.Attribute("fill") == "currentColor")
                path.Bind(Shape.FillProperty, this.GetObservable(ForegroundProperty));
            _canvas.Children.Add(path);
        }
    }
}
