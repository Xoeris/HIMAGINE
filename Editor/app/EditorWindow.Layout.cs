using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HIMAGINE.Shared;

namespace HIMAGINE.Editor;

/// <summary>
/// The window's arrangement, after EffectCraft: menus and tools on top; the Project panel, the composition viewer and
/// the Preview and Properties panels across the middle; the timeline along the bottom. The splitters resize them.
/// </summary>
public sealed partial class EditorWindow
{
    private readonly StageView _stage = new();
    private readonly TimelineView _lanes = new();
    private readonly Panel _overlay = new();
    private readonly TextBlock _title = Ui.Label("", bold: true);
    private readonly TextBlock _timelineTitle = Ui.Label("", bold: true);
    private readonly TextBlock _viewerTime = Ui.Label("", 13, Ui.Hot);
    private readonly TextBlock _bigTime = Ui.Label("", 20, Ui.Hot);
    private readonly TextBlock _message = Ui.Label("", 11, Ui.Muted);
    private readonly TextBlock _zoomLabel = Ui.Label("", 11, Ui.Muted);
    private readonly TextBlock _sizeLabel = Ui.Label("", 11, Ui.Muted);
    private readonly SvgIcon _playIcon = new() { Icon = "play", Width = 18, Height = 18, Foreground = Ui.Bright };
    private readonly CheckBox _snapping = new() { Content = "Snapping", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _loop = new() { Content = "Loop", FontSize = 12 };
    private readonly Slider _timeZoom = new() { Minimum = 8, Maximum = 300, Value = 90, Width = 180 };
    private readonly Dictionary<StageView.ToolKind, Button> _toolButtons = new();
    private Button _recordButton = null!;
    private Grid _middle = null!;
    private Control _projectPanel = null!, _rightColumn = null!;

    private void BuildLayout()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,4,300") };
        void Place(Control control, int row)
        {
            Grid.SetRow(control, row);
            root.Children.Add(control);
        }
        Place(BuildMenu(), 0);
        Place(BuildToolbar(), 1);

        _middle = new Grid { ColumnDefinitions = new ColumnDefinitions("290,4,*,4,310") };
        _projectPanel = BuildProjectPanel();
        _rightColumn = BuildRightColumn();
        var viewer = BuildViewer();
        Grid.SetColumn(viewer, 2);
        Grid.SetColumn(_rightColumn, 4);
        var left = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Ui.Bg, MinWidth = 4 };
        var right = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Ui.Bg, MinWidth = 4 };
        Grid.SetColumn(left, 1);
        Grid.SetColumn(right, 3);
        foreach (var c in new[] { _projectPanel, left, viewer, right, _rightColumn }) _middle.Children.Add(c);
        Place(_middle, 2);
        Place(new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Ui.Bg, MinHeight = 4 }, 3);
        Place(BuildTimelinePanel(), 4);

        _overlay.Background = Ui.Bg;
        _overlay.Children.Add(root);
        Content = _overlay;
        _stage.Snapping = !File.Exists(NoSnapFile);
        _snapping.IsChecked = _stage.Snapping;
        _snapping.IsCheckedChanged += (_, _) => SetSnapping(_snapping.IsChecked == true);
        SetTool(StageView.ToolKind.Select);
    }

    private static MenuItem Item(string header, Action click, string? keys = null)
    {
        var item = new MenuItem { Header = header, FontSize = 12 };
        if (keys is not null) item.InputGesture = KeyGesture.Parse(keys);
        item.Click += (_, _) => click();
        return item;
    }

    private static MenuItem Menu_(string header, params object[] items) => new() { Header = header, ItemsSource = items, FontSize = 12 };

    private Control BuildMenu() => new Menu
    {
        Background = Ui.Header,
        ItemsSource = new[]
        {
            Menu_("File",
                Item("Import video…", async () => await PickVideos(), "Ctrl+I"),
                Item("Import audio…", async () => await PickMusic()),
                Item("Import picture or video overlay…", async () => await PickOverlay()),
                new Separator(),
                Item("Save", AskSave, "Ctrl+S"),
                Item("Export MP4…", async () => await AskExport(), "Ctrl+M"),
                new Separator(),
                Item("Home", OpenHome),
                Item("Close", Close, "Ctrl+W")),
            Menu_("Edit",
                Item("Undo", Undo, "Ctrl+Z"),
                Item("Redo", Redo, "Ctrl+Y"),
                new Separator(),
                Item("Split at playhead", Split, "S"),
                Item("Duplicate", Duplicate, "Ctrl+D"),
                Item("Delete", Delete, "Delete")),
            Menu_("Composition",
                Item("Add video…", async () => await PickVideos()),
                Item("Colour adjustments", () => Select(null)),
                Item("Export MP4…", async () => await AskExport())),
            Menu_("Layer",
                Item("New text", AddText, "Ctrl+T"),
                Item("New overlay…", async () => await PickOverlay()),
                new Separator(),
                Item("Bring forward", () => Restack(1), "Ctrl+Up"),
                Item("Send backward", () => Restack(-1), "Ctrl+Down"),
                Item("Show or hide", ToggleHidden),
                Item("Mute or unmute", ToggleMute)),
            Menu_("Animation",
                Item("Add size keyframe", AddKeyframe),
                Item("Remove size keyframes", ClearKeyframes)),
            Menu_("Audio",
                Item("Add music…", async () => await PickMusic()),
                Item("Record voiceover", ToggleRecording)),
            Menu_("View",
                Item("Zoom viewer to fit", () => _stage.Zoom = null),
                Item("Zoom viewer to 100%", () => _stage.Zoom = 1),
                Item("Zoom timeline in", () => _lanes.PixelsPerSecond *= 1.5),
                Item("Zoom timeline out", () => _lanes.PixelsPerSecond /= 1.5),
                new Separator(),
                Item("Snapping magnet", () => _snapping.IsChecked = !_stage.Snapping)),
            Menu_("Window",
                Item("Show or hide Project panel", () => TogglePanel(_projectPanel, 0, 290)),
                Item("Show or hide Preview and Properties", () => TogglePanel(_rightColumn, 4, 310))),
            Menu_("Help", Item("Keyboard shortcuts", ShowShortcuts)),
        },
    };

    private void TogglePanel(Control panel, int column, double width)
    {
        panel.IsVisible = !panel.IsVisible;
        _middle.ColumnDefinitions[column].Width = new GridLength(panel.IsVisible ? width : 0);
    }

    private void ShowShortcuts() => new Sheet(_overlay, "Keyboard shortcuts")
        .Message("Space  play or pause\nV, H, Z, W  selection, hand, zoom and rotate tools\nS  split at the playhead\n"
            + "Ctrl+T  new text\nCtrl+D  duplicate\nDelete  delete\nCtrl+Z, Ctrl+Y  undo, redo\nLeft, Right  one frame (Shift: one second)\n"
            + "Home, End  start, end\nCtrl+wheel on the timeline  zoom time")
        .Button("Close", primary: true)
        .Show();

    private static Control Divider() => new Border { Width = 1, Height = 18, Background = Ui.Line, Margin = new Thickness(6, 0) };

    private Control BuildToolbar()
    {
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        tools.Children.Add(new Image
        {
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://HIMAGINE/Assets/app-icon.png"))),
            Width = 26, Height = 26, Margin = new Thickness(0, 0, 6, 0),
        });
        tools.Children.Add(Ui.IconButton("home", "Home", OpenHome));
        tools.Children.Add(Divider());
        void Mode(StageView.ToolKind kind, string icon, string tip)
        {
            var b = Ui.IconButton(icon, tip, () => SetTool(kind));
            _toolButtons[kind] = b;
            tools.Children.Add(b);
        }
        Mode(StageView.ToolKind.Select, "select", "Selection tool (V)");
        Mode(StageView.ToolKind.Hand, "hand", "Hand tool (H)");
        Mode(StageView.ToolKind.Zoom, "search", "Zoom tool (Z)");
        Mode(StageView.ToolKind.Rotate, "rotate", "Rotate tool (W)");
        tools.Children.Add(Divider());
        tools.Children.Add(Ui.IconButton("text", "New text (Ctrl+T)", AddText));
        tools.Children.Add(Ui.IconButton("layers", "New overlay", async () => await PickOverlay()));
        tools.Children.Add(Ui.IconButton("film", "Add video", async () => await PickVideos()));
        tools.Children.Add(Ui.IconButton("music", "Add music", async () => await PickMusic()));
        _recordButton = Ui.IconButton("mic", "Record voiceover", ToggleRecording);
        tools.Children.Add(_recordButton);
        tools.Children.Add(Ui.IconButton("scissors", "Split at playhead (S)", Split));
        tools.Children.Add(Divider());
        tools.Children.Add(_snapping);

        var bar = new DockPanel { Margin = new Thickness(8, 4) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(_message);
        actions.Children.Add(Ui.Pill("Save", AskSave));
        actions.Children.Add(Ui.Pill("Export", async () => await AskExport(), primary: true));
        DockPanel.SetDock(actions, Dock.Right);
        bar.Children.Add(actions);
        bar.Children.Add(tools);
        return new Border { Child = bar, Background = Ui.Header, BorderBrush = Ui.Bg, BorderThickness = new Thickness(0, 0, 0, 4) };
    }

    private void SetTool(StageView.ToolKind kind)
    {
        _stage.Tool = kind;
        foreach (var (k, b) in _toolButtons) b.Background = k == kind ? Ui.Accent : Brushes.Transparent;
    }

    private Control BuildViewer()
    {
        var panel = new DockPanel();
        var header = Ui.Tab(_title);
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(10, 4) };
        var fit = Ui.Pill("Fit", () => _stage.Zoom = null);
        fit.Padding = new Thickness(10, 2);
        footer.Children.Add(fit);
        _zoomLabel.MinWidth = 40;
        footer.Children.Add(_zoomLabel);
        footer.Children.Add(_viewerTime);
        footer.Children.Add(_sizeLabel);
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);

        panel.Children.Add(new Border { Child = _stage, Background = Ui.TimelineBg });
        _stage.ZoomChanged += UpdateZoomLabel;
        _stage.SizeChanged += (_, _) => UpdateZoomLabel();
        return new Border { Child = panel, Background = Ui.Card };
    }

    private void UpdateZoomLabel() => _zoomLabel.Text = $"{_stage.Scale * 100:0}%";

    private Control BuildRightColumn()
    {
        var column = new Grid { RowDefinitions = new RowDefinitions("Auto,4,*") };

        var preview = new StackPanel();
        preview.Children.Add(Ui.Tab(Ui.Label("Preview", bold: true)));
        var transport = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        transport.Children.Add(Ui.IconButton("rewind", "Go to start (Home)", () => { Pause(); Seek(0); }));
        transport.Children.Add(Ui.IconButton("prev", "Previous frame (Left)", () => { Pause(); Seek(_position - 33); }));
        var play = Ui.IconButton("play", "Play or pause (Space)", TogglePlay);
        play.Content = _playIcon;
        transport.Children.Add(play);
        transport.Children.Add(Ui.IconButton("next", "Next frame (Right)", () => { Pause(); Seek(_position + 33); }));
        transport.Children.Add(Ui.IconButton("end", "Go to end (End)", () => { Pause(); Seek(_timeline.TotalMs); }));
        preview.Children.Add(transport);
        _loop.Margin = new Thickness(14, 4, 14, 8);
        preview.Children.Add(_loop);
        column.Children.Add(new Border { Child = preview, Background = Ui.Card });

        var properties = new DockPanel();
        var header = Ui.Tab(_propertiesTitle);
        DockPanel.SetDock(header, Dock.Top);
        properties.Children.Add(header);
        properties.Children.Add(new ScrollViewer { Content = _properties, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var card = new Border { Child = properties, Background = Ui.Card };
        Grid.SetRow(card, 2);
        column.Children.Add(card);
        return column;
    }

    private Control BuildTimelinePanel()
    {
        var panel = new DockPanel();
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20 };
        header.Children.Add(Ui.Tab(_timelineTitle));
        header.Children.Add(_bigTime);
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(TimelineView.Outline, 0, 0, 0), Height = 34 };
        footer.Children.Add(Ui.Label("Zoom", 11, Ui.Muted));
        footer.Children.Add(_timeZoom);
        _timeZoom.VerticalAlignment = VerticalAlignment.Center;
        _timeZoom.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) _lanes.PixelsPerSecond = _timeZoom.Value; };
        _lanes.ZoomChanged += () => _timeZoom.Value = _lanes.PixelsPerSecond;
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);

        panel.Children.Add(_lanes);
        return new Border { Child = panel, Background = Ui.Card };
    }

    private void ShowTime()
    {
        _viewerTime.Text = _bigTime.Text = TimelineView.Timecode(_position);
    }
}
