using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HIMAGINE.Shared;

namespace HIMAGINE.Hub;

public sealed partial class HubWindow : Window
{
    private readonly List<ImagineProjectInfo> _recent;
    private string _activeTab = "projects";

    public HubWindow()
    {
        InitializeComponent();
        _recent = ProjectStore.LoadRecent();

        NavProjects.Click += (_, _) => SelectTab("projects");
        NavTemplates.Click += (_, _) => SelectTab("templates");
        NavMedia.Click += (_, _) => SelectTab("media");
        NavSettings.Click += (_, _) => SelectTab("settings");

        BtnLaunchBlank.Click += (_, _) => LaunchNew("Untitled Composition", 1920, 1080, 60);
        BtnOpenEditor.Click += (_, _) => EditorLauncher.Launch(_recent.FirstOrDefault()?.Name ?? "HIMAGINE Studio");
        SearchBox.TextChanged += (_, _) => RenderCurrentTab();

        RenderCurrentTab();
    }

    private void SelectTab(string tab)
    {
        _activeTab = tab;
        SetNavState(NavProjects, tab == "projects");
        SetNavState(NavTemplates, tab == "templates");
        SetNavState(NavMedia, tab == "media");
        SetNavState(NavSettings, tab == "settings");
        RenderCurrentTab();
    }

    private static void SetNavState(Button btn, bool active)
    {
        btn.Classes.Clear();
        btn.Classes.Add(active ? "navButtonActive" : "navButton");
    }

    private void LaunchNew(string name, int w, int h, double fps)
    {
        var proj = new ImagineProjectInfo(name, $"{name}.himagine", w, h, fps, DateTime.UtcNow, "custom");
        _recent.Insert(0, proj);
        ProjectStore.SaveRecent(_recent);
        EditorLauncher.Launch(name, w, h, fps);
        RenderCurrentTab();
    }

    private void RenderCurrentTab()
    {
        ContentHost.Children.Clear();
        var query = (SearchBox.Text ?? "").Trim();

        switch (_activeTab)
        {
            case "templates":
                HeaderTitle.Text = "Studio Templates";
                HeaderSubtitle.Text = "Start from After Effects motion, DaVinci cinema grading, or CapCut mobile presets";
                foreach (var tpl in ProjectStore.Templates.Where(t => query.Length == 0 || t.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    ContentHost.Children.Add(BuildCard(
                        $"{tpl.Name}  ·  {tpl.Category}",
                        $"{tpl.Width}x{tpl.Height} @ {tpl.Fps:0}fps — {tpl.Description}",
                        "Create",
                        () => LaunchNew(tpl.Name, tpl.Width, tpl.Height, tpl.Fps)));
                }
                break;

            case "media":
                HeaderTitle.Text = "Media & LUT Library";
                HeaderSubtitle.Text = "Shared cinematic LUTs, motion presets, and audio stems";
                ContentHost.Children.Add(BuildCard("Xoeris FilmPrint 2383.cube", "DaVinci Resolve 3D LUT · Warm shadows, crisp highlights", "Inspect", () => { }));
                ContentHost.Children.Add(BuildCard("SpeedRamp Bezier Pack", "After Effects velocity presets · 0.15x slow-mo to 5x whip", "Inspect", () => { }));
                break;

            case "settings":
                HeaderTitle.Text = "Preferences";
                HeaderSubtitle.Text = "HLIB.Imaging GPU/CPU preview backend, cache paths, and export defaults";
                ContentHost.Children.Add(BuildCard("Native Compositor Engine", "HLIB.Imaging C ABI v0.1 · RGBA8 live preview + multi-track keyframes", "OK", () => { }));
                break;

            default:
                HeaderTitle.Text = "Recent Projects";
                HeaderSubtitle.Text = "After Effects motion, DaVinci Resolve grading, and CapCut speed-edit studio";
                foreach (var p in _recent.Where(r => query.Length == 0 || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
                {
                    ContentHost.Children.Add(BuildCard(
                        p.Name,
                        $"{p.Width}x{p.Height} @ {p.Fps:0}fps · {p.Path}",
                        "Open",
                        () => EditorLauncher.Launch(p.Name, p.Width, p.Height, p.Fps)));
                }
                break;
        }
    }

    private static Border BuildCard(string title, string subtitle, string actionLabel, Action onClick)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = SolidColorBrush.Parse("#F0F0F5") });
        text.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = SolidColorBrush.Parse("#888899") });
        grid.Children.Add(text);

        var btn = new Button { Content = actionLabel, VerticalAlignment = VerticalAlignment.Center };
        btn.Classes.Add("accentFlat");
        btn.Click += (_, _) => onClick();
        Grid.SetColumn(btn, 1);
        grid.Children.Add(btn);

        return new Border
        {
            Background = SolidColorBrush.Parse("#14141D"),
            BorderBrush = SolidColorBrush.Parse("#2E2E38"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14),
            Child = grid
        };
    }
}
