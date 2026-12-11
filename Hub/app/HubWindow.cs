using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HIMAGINE.Editor;
using HIMAGINE.Shared;

namespace HIMAGINE.Hub;

/// <summary>The home screen: start a new video, or pick up a draft or a saved project.</summary>
public sealed class HubWindow : Window
{
    private readonly Library _library = new();
    private readonly StackPanel _content = new() { Spacing = 18, Margin = new Thickness(32, 24) };
    private readonly Panel _overlay = new() { Background = Ui.Bg };
    private string _shown = "?";
    private static readonly Uri LogoUri = new("avares://HIMAGINEHub/Assets/app-icon.png");
    private readonly Bitmap _logo = new(AssetLoader.Open(LogoUri));

    public HubWindow()
    {
        Title = "HIMAGINE";
        Icon = new WindowIcon(AssetLoader.Open(LogoUri));
        Width = 1040;
        Height = 700;
        MinWidth = 560;
        MinHeight = 420;
        var page = new DockPanel();
        var bar = TitleBar.Build(this, "HIMAGINEHub");
        DockPanel.SetDock(bar, Dock.Top);
        page.Children.Add(bar);
        page.Children.Add(new ScrollViewer { Content = _content });
        _overlay.Children.Add(page);
        Content = _overlay;
        // Coming back from the editor shows what it saved.
        Activated += (_, _) => Reload();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Sheet.Current?.Cancel(); };
        Reload();
    }

    private void Reload(bool force = false)
    {
        var projects = _library.List();
        var state = string.Join('|', projects.Select(p => p.Id + p.Project.Name + p.Project.Saved +
            File.GetLastWriteTimeUtc(_library.Thumbnail(p.Id)).Ticks));
        if (!force && state == _shown) return;
        _shown = state;
        _content.Children.Clear();
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        heading.Children.Add(new Image { Source = _logo, Width = 52, Height = 52 });
        var wordmark = new Image
        {
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://HIMAGINEHub/Assets/wordmark.png"))),
            Height = 30, VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapInterpolationMode(wordmark, BitmapInterpolationMode.HighQuality);
        heading.Children.Add(wordmark);
        _content.Children.Add(heading);
        var start = Ui.Pill("+  New video", () => Open("--project", Library.NewId(), "--new"), primary: true);
        start.FontSize = 16;
        start.Padding = new Thickness(28, 12);
        start.CornerRadius = new CornerRadius(6);
        _content.Children.Add(start);
        Section("Drafts", projects.Where(p => !p.Project.Saved).ToList());
        Section("Projects", projects.Where(p => p.Project.Saved).ToList());
        if (projects.Count == 0)
            _content.Children.Add(Ui.Label("Your drafts and saved projects will appear here.", 13, Ui.Muted));
    }

    private void Section(string title, List<(string Id, Project Project)> projects)
    {
        if (projects.Count == 0) return;
        _content.Children.Add(Ui.Label(title, 17, bold: true));
        var wrap = new WrapPanel();
        foreach (var (id, project) in projects) wrap.Children.Add(Card(id, project));
        _content.Children.Add(wrap);
    }

    private Control Card(string id, Project project)
    {
        var picture = new Border { Height = 118, Background = Brushes.Black, CornerRadius = new CornerRadius(12), ClipToBounds = true };
        if (File.Exists(_library.Thumbnail(id)))
        {
            try
            {
                using var stream = File.OpenRead(_library.Thumbnail(id));
                picture.Child = new Image { Source = new Bitmap(stream), Stretch = Stretch.Uniform };
            }
            catch (Exception e) when (e is IOException or ArgumentException) { }
        }
        var column = new StackPanel { Spacing = 6 };
        column.Children.Add(picture);
        column.Children.Add(Ui.Label(project.Name, 13, bold: true));
        column.Children.Add(Ui.Label(TimelineLength(project.Timeline.TotalMs), 11, Ui.Muted));
        var card = new Button
        {
            Content = column, Width = 210, Padding = new Thickness(8), Margin = new Thickness(0, 0, 14, 14),
            Background = Ui.Card, CornerRadius = new CornerRadius(8), HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        card.Click += (_, _) => Open("--project", id);
        var rename = new MenuItem { Header = "Rename" };
        rename.Click += (_, _) => Rename(id);
        var delete = new MenuItem { Header = "Delete" };
        delete.Click += (_, _) => Delete(id, project.Name);
        card.ContextMenu = new ContextMenu { ItemsSource = new[] { rename, delete } };
        ToolTip.SetTip(card, "Right-click to rename or delete");
        return card;
    }

    private static string TimelineLength(long ms) => $"{ms / 60000}:{ms / 1000 % 60:00}";

    /// <summary>Naming a draft also saves it as a project.</summary>
    private void Rename(string id)
    {
        if (_library.Load(id) is not { } project) return;
        var input = new TextBox { Text = project.Name };
        new Sheet(_overlay, "Rename")
            .Content(input)
            .Button("Cancel")
            .Button("Save", () =>
            {
                var name = (input.Text ?? "").Trim();
                if (name.Length > 0 && _library.Load(id) is { } latest) _library.Save(id, latest with { Name = name, Saved = true });
                Reload(force: true);
            }, primary: true)
            .Show();
    }

    private void Delete(string id, string name)
    {
        new Sheet(_overlay, $"Delete “{name}”?")
            .Message("This removes the project and its voiceovers. Your videos and music stay where they are.")
            .Button("Cancel")
            .Button("Delete", () => { _library.Delete(id); Reload(force: true); }, primary: true)
            .Show();
    }

    private void Open(params string[] args)
    {
        if (!EditorLauncher.Launch(args))
            new Sheet(_overlay, "Couldn't open the editor").Message("The HIMAGINE editor was not found next to this app.").Button("OK", primary: true).Show();
    }
}
