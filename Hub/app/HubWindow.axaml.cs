using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using HIMAGINE.Editor;
using HIMAGINE.Shared;

namespace HIMAGINE.Hub;

/// <summary>The home screen, in HENGINE Hub's design. The editor is its own program; the Hub starts it.</summary>
public sealed partial class HubWindow : Window
{
    private const double SidebarOpen = 220, SidebarClosed = 60;
    private readonly Library _library = new();
    private readonly DispatcherTimer _drift = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private DispatcherTimer? _sidebar;
    private bool _collapsed;
    private double _time;

    public HubWindow()
    {
        InitializeComponent();
        CaptionSpace.IsVisible = !OperatingSystem.IsMacOS();
        DragArea.PointerPressed += Drag;
        CaptionSpace.PointerPressed += Drag;
        PageProjects.Attach(_library, Open, Rename, Delete);
        BuildTemplates();
        EditorPath.Text = EditorLauncher.Find() ?? "Not found next to the Hub";
        BtnLaunch.IsEnabled = EditorLauncher.Find() is not null;
        var version = typeof(HubWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        EditorName.Text = $"HIMAGINE Editor {version}";
        AboutVersion.Text = $"Version {version}";
        ViewMenu.Items.Add(Xoeris.Shared.GlassBlur.Menu());
        AboutLibrary.Text = $"Projects are kept in {_library.Root}";
        // Coming back from the editor shows what it saved.
        Activated += (_, _) => { Reload(); _drift.Start(); };
        Deactivated += (_, _) => _drift.Stop();
        Closed += (_, _) => _drift.Stop();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Sheet.Current?.Cancel(); };
        _drift.Tick += (_, _) => Drift();
        _drift.Start();
        Reload();
    }

    private void Drag(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else BeginMoveDrag(e);
        e.Handled = true;
    }

    private void Drift()
    {
        var t = _time += 0.015;
        void Move(Ellipse blob, double x, double y) { Canvas.SetLeft(blob, x); Canvas.SetTop(blob, y); }
        Move(Blob1, -100 + Math.Sin(t * 0.7) * 400 + Math.Cos(t * 0.4) * 200, -100 + Math.Cos(t * 0.6) * 300 + Math.Sin(t * 0.3) * 150);
        Move(Blob2, 600 + Math.Sin(t * 0.5 + 2) * 350, 100 + Math.Cos(t * 0.8 + 1) * 400);
        Move(Blob3, 100 + Math.Cos(t * 0.6 + 4) * 500, 300 + Math.Sin(t * 0.7 + 3) * 250);
        Move(Blob4, 500 + Math.Sin(t * 0.4 + 5) * 450 + Math.Cos(t * 0.2 + 1) * 200, -50 + Math.Cos(t * 0.5 + 6) * 250);
        Move(Blob5, 300 + Math.Cos(t * 0.8 + 7) * 400, 200 + Math.Sin(t * 0.4 + 8) * 350 + Math.Cos(t * 0.5) * 150);
    }

    private void Reload()
    {
        var projects = _library.List();
        PageProjects.Show(projects);
        var recent = projects.Take(8).Select(p =>
        {
            var item = new MenuItem { Header = p.Project.Name };
            item.Click += (_, _) => Open("--project", p.Id);
            return item;
        }).ToList();
        if (recent.Count == 0) recent.Add(new MenuItem { Header = "No recent projects", IsEnabled = false });
        MenuRecent.ItemsSource = recent;
    }

    private void BuildTemplates()
    {
        Card("Landscape", "16:9, for YouTube and screens", 128, 72, "--landscape");
        Card("Portrait", "9:16, for Shorts, Reels and TikTok", 54, 96, "--portrait");
        Card("Match my video", "Takes the shape of the first video you add", 96, 96, null);

        void Card(string name, string detail, double width, double height, string? shape)
        {
            var column = new StackPanel { Spacing = 8 };
            column.Children.Add(new Panel
            {
                Height = 110,
                Children =
                {
                    new Border
                    {
                        Width = width, Height = height, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2),
                        BorderBrush = Brush.Parse("#38BDF8"), Background = Brush.Parse("#18140A"),
                    },
                },
            });
            column.Children.Add(Ui.Label(name, 15, Brush.Parse("#F0F0F5"), bold: true));
            var text = Ui.Label(detail, 12, Brush.Parse("#8B8B99"));
            text.TextWrapping = TextWrapping.Wrap;
            column.Children.Add(text);
            var card = new Button
            {
                Content = column, Width = 230, Height = 200, Padding = new Thickness(18), Margin = new Thickness(0, 0, 16, 16),
                Background = Brush.Parse("#242428"), CornerRadius = new CornerRadius(14),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top,
            };
            card.Click += (_, _) =>
            {
                var args = new List<string> { "--project", Library.NewId(), "--new" };
                if (shape is not null) args.Add(shape);
                Open(args.ToArray());
            };
            TemplateCards.Children.Add(card);
        }
    }

    private void Nav_Click(object? sender, RoutedEventArgs e)
    {
        var page = sender switch { Button b => b.CommandParameter as string, MenuItem m => m.CommandParameter as string, _ => null };
        foreach (var (name, nav, view) in new (string, Button, Control)[]
        {
            ("Projects", NavProjects, PageProjects), ("Editor", NavEditor, PageEditor),
            ("Templates", NavTemplates, PageTemplates), ("About", NavAbout, PageAbout),
        })
        {
            nav.Classes.Set("active", name == page);
            view.IsVisible = name == page;
        }
    }

    private void SidebarToggle_Click(object? sender, RoutedEventArgs e)
    {
        _collapsed = !_collapsed;
        var column = RootGrid.ColumnDefinitions[0];
        double from = column.Width.Value, to = _collapsed ? SidebarClosed : SidebarOpen;
        if (_collapsed) ShowLabels(false);
        _sidebar?.Stop();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _sidebar = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        _sidebar.Tick += (_, _) =>
        {
            var k = Math.Min(1, clock.ElapsedMilliseconds / 250.0);
            column.Width = new GridLength(from + (to - from) * (1 - Math.Pow(1 - k, 3)));
            if (k < 1) return;
            _sidebar!.Stop();
            if (!_collapsed) ShowLabels(true);
        };
        _sidebar.Start();
    }

    private void ShowLabels(bool visible)
    {
        foreach (var label in new[] { TxtMain, TxtProjects, TxtEditor, TxtTemplates, TxtAbout }) label.IsVisible = visible;
    }

    private void NewVideo_Click(object? sender, RoutedEventArgs e) => Open("--project", Library.NewId(), "--new");

    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();

    /// <summary>Naming a draft also saves it as a project.</summary>
    private void Rename(string id)
    {
        if (_library.Load(id) is not { } project) return;
        var input = new TextBox { Text = project.Name };
        new Sheet(Overlay, "Rename")
            .Content(input)
            .Button("Cancel")
            .Button("Save", () =>
            {
                var name = (input.Text ?? "").Trim();
                if (name.Length > 0 && _library.Load(id) is { } latest) _library.Save(id, latest with { Name = name, Saved = true });
                Reload();
            }, primary: true)
            .Show();
    }

    private void Delete(string id, string name)
    {
        new Sheet(Overlay, $"Delete “{name}”?")
            .Message("This removes the project and its voiceovers. Your videos and music stay where they are.")
            .Button("Cancel")
            .Button("Delete", () => { _library.Delete(id); Reload(); }, primary: true)
            .Show();
    }

    private void Open(params string[] args)
    {
        if (!EditorLauncher.Launch(args))
            new Sheet(Overlay, "Couldn't open the editor").Message("The HIMAGINE editor was not found next to this app.").Button("OK", primary: true).Show();
    }
}
