using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using HIMAGINE.Shared;

namespace HIMAGINE.Editor;

/// <summary>The Project panel: the composition and every file and title in it.</summary>
public sealed partial class EditorWindow
{
    private sealed record Source(string Name, string Type, string Detail, string Color, long ItemId, string? Uri);

    private readonly StackPanel _sources = new();
    private readonly TextBox _search = new() { PlaceholderText = "Search project", FontSize = 12, Margin = new Thickness(10, 0, 10, 8) };
    private readonly TextBlock _details = Ui.Label("", 11, Ui.Muted);

    private Control BuildProjectPanel()
    {
        var panel = new DockPanel();
        var top = new StackPanel();
        top.Children.Add(Ui.Tab(Ui.Label("Project", bold: true)));
        _details.Margin = new Thickness(12, 0, 12, 8);
        _details.TextWrapping = TextWrapping.Wrap;
        top.Children.Add(_details);
        top.Children.Add(_search);
        top.Children.Add(SourceRow(Ui.Label("Name", 11, Ui.Muted), Ui.Label("Type", 11, Ui.Muted), null));
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 2) };
        footer.Children.Add(Ui.IconButton("add", "Import video", async () => await PickVideos()));
        footer.Children.Add(Ui.IconButton("music", "Import audio", async () => await PickMusic()));
        footer.Children.Add(Ui.IconButton("folder", "Import picture or video overlay", async () => await PickOverlay()));
        footer.Children.Add(Ui.IconButton("trash", "Delete selected", Delete));
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);

        panel.Children.Add(new ScrollViewer { Content = _sources, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        _search.TextChanged += (_, _) => BuildSources();
        return new Border { Child = panel, Background = Ui.Card };
    }

    private static Grid SourceRow(Control name, Control type, string? color)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("20,*,64"), Height = 22, Margin = new Thickness(10, 0) };
        if (color is not null)
            row.Children.Add(new Border { Width = 11, Height = 11, Background = Brush.Parse(color), HorizontalAlignment = HorizontalAlignment.Left });
        Grid.SetColumn(name, 1);
        Grid.SetColumn(type, 2);
        row.Children.Add(name);
        row.Children.Add(type);
        return row;
    }

    private IEnumerable<Source> Sources()
    {
        string Length(long ms) => TimelineView.Timecode(ms);
        var media = _timeline.Clips.Select(c => new Source(c.Name, "Video", Length(c.SourceDurationMs), "#8C7B55", c.Id, c.Uri))
            .Concat(_timeline.Layers.Where(l => l.Kind != LayerKind.TEXT).Select(l => l.Kind == LayerKind.VIDEO
                ? new Source(l.Name, "Video", Length(l.SourceDurationMs), "#4A5896", l.Id, l.Uri)
                : new Source(l.Name, "Picture", "Still", "#7A4E96", l.Id, l.Uri)))
            .Concat(_timeline.Audio.Select(a => new Source(a.Name, "Audio", Length(a.SourceDurationMs), "#2F7D63", a.Id, a.Uri)))
            .DistinctBy(s => s.Uri);
        return media.Concat(_timeline.Layers.Where(l => l.Kind == LayerKind.TEXT)
            .Select(l => new Source(l.Text.Replace('\n', ' '), "Text", Length(l.DurationMs), "#A33838", l.Id, null)));
    }

    private void BuildSources()
    {
        _sources.Children.Clear();
        var query = (_search.Text ?? "").Trim();
        var selectedUri = SelectedClip?.Uri ?? SelectedLayer?.Uri ?? SelectedAudio?.Uri;
        foreach (var s in Sources().Where(s => s.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
        {
            var selected = s.ItemId == _selected || (s.Uri is not null && s.Uri == selectedUri);
            var row = new Button
            {
                Content = SourceRow(Ui.Label(s.Name), Ui.Label(s.Type, 11, Ui.Muted), s.Color),
                Background = selected ? Ui.RowSelected : Brushes.Transparent, Padding = default, CornerRadius = default, MinHeight = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            ToolTip.SetTip(row, s.Uri ?? s.Name);
            row.Click += (_, _) => Select(s.ItemId);
            _sources.Children.Add(row);
        }
        var chosen = Sources().FirstOrDefault(s => s.ItemId == _selected || (s.Uri is not null && s.Uri == selectedUri));
        var (w, h) = Compositor.CanvasSize(_portrait);
        _details.Text = chosen is not null
            ? $"{chosen.Name}\n{chosen.Type}, {chosen.Detail}"
            : $"{_name}\n{w} × {h}, 30 fps, {TimelineView.Timecode(_timeline.TotalMs)}";
    }
}
