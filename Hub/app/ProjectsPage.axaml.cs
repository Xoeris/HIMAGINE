using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using HIMAGINE.Editor;
using HIMAGINE.Shared;

namespace HIMAGINE.Hub;

/// <summary>The dashboard: what you have, the list of projects, and when you worked on them.</summary>
public sealed partial class ProjectsPage : UserControl
{
    private sealed record Entry(string Id, Project Project, DateTime Modified, long Bytes);

    private static readonly IBrush Primary = Brush.Parse("#F0F0F5"), Secondary = Brush.Parse("#8B8B99"),
        Faint = Brush.Parse("#33333D"), Gold = Brush.Parse("#38BDF8");

    private Library _library = null!;
    private Action<string[]> _open = null!;
    private Action<string> _rename = null!;
    private Action<string, string> _delete = null!;
    private List<Entry> _entries = new();
    private string _shown = "?";

    public ProjectsPage()
    {
        InitializeComponent();
        Search.TextChanged += (_, _) => List();
        BtnNew.Click += (_, _) => _open(new[] { "--project", Library.NewId(), "--new" });
    }

    public void Attach(Library library, Action<string[]> open, Action<string> rename, Action<string, string> delete) =>
        (_library, _open, _rename, _delete) = (library, open, rename, delete);

    public void Show(List<(string Id, Project Project)> projects)
    {
        _entries = projects.Select(p =>
        {
            var folder = new DirectoryInfo(_library.Folder(p.Id));
            var modified = File.GetLastWriteTime(Path.Combine(folder.FullName, "project.json"));
            var bytes = folder.Exists ? folder.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
            return new Entry(p.Id, p.Project, modified, bytes);
        }).ToList();
        // Rebuilding on every window focus would lose the scroll position, so only when something changed.
        var state = string.Join('|', _entries.Select(e => $"{e.Id}{e.Project.Name}{e.Project.Saved}{e.Modified.Ticks}"));
        if (state == _shown) return;
        _shown = state;
        Stats();
        List();
        Formats();
        Activity();
    }

    private void Stats()
    {
        StatCount.Text = _entries.Count.ToString();
        StatWeek.Text = "+" + _entries.Count(e => e.Modified > DateTime.Now.AddDays(-7));
        var last = _entries.FirstOrDefault();
        StatLast.Text = last?.Project.Name ?? "None yet";
        StatLastAgo.Text = last is null ? "Create a new video" : Ago(last.Modified);
        StatLastLength.Text = last is null ? "—" : Length(last.Project.Timeline.TotalMs);
        StatSize.Text = Size(_entries.Sum(e => e.Bytes));
        StatLargest.Text = _entries.Count == 0 ? "—" : Size(_entries.Max(e => e.Bytes));
        Bars(CountBars, Enumerable.Range(0, 8).Select(i => (double)DaysAgo(7 - i).Count()).ToList());
        Bars(SizeBars, _entries.Take(8).Reverse().Select(e => (double)e.Bytes).ToList());
    }

    private IEnumerable<Entry> DaysAgo(int days) => _entries.Where(e => e.Modified.Date == DateTime.Today.AddDays(-days));

    /// <summary>The small chart in the corner of a card: eight bars, flat dashes where there is nothing.</summary>
    private static void Bars(Canvas canvas, List<double> values)
    {
        canvas.Children.Clear();
        var top = values.DefaultIfEmpty(0).Max();
        for (var i = 0; i < 8; i++)
        {
            var v = i < values.Count && top > 0 ? values[i] / top : 0;
            var bar = new Border { Width = 10, Height = Math.Max(3, v * 38), CornerRadius = new CornerRadius(2), Background = v > 0 ? Gold : Faint };
            Canvas.SetLeft(bar, i * 15);
            Canvas.SetTop(bar, 40 - bar.Height);
            canvas.Children.Add(bar);
        }
    }

    private void List()
    {
        var query = (Search.Text ?? "").Trim();
        var found = _entries.Where(e => e.Project.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        Rows.Children.Clear();
        foreach (var e in found) Rows.Children.Add(Row(e));
        ListCount.Text = found.Count == 1 ? "1 project" : $"{found.Count} projects";
        Empty.IsVisible = found.Count == 0;
        Empty.Text = _entries.Count == 0 ? "No projects yet. Create one with New Video." : "Nothing matches your search.";
    }

    private Control Row(Entry e)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("72,*,110,70,60,36") };
        var picture = new Border
        {
            Width = 60, Height = 34, CornerRadius = new CornerRadius(5), ClipToBounds = true, Background = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        if (File.Exists(_library.Thumbnail(e.Id)))
        {
            try
            {
                using var stream = File.OpenRead(_library.Thumbnail(e.Id));
                picture.Child = new Image { Source = new Bitmap(stream), Stretch = Stretch.UniformToFill };
            }
            catch (Exception x) when (x is IOException or ArgumentException) { }
        }
        var rename = new MenuItem { Header = "Rename" };
        rename.Click += (_, _) => _rename(e.Id);
        var delete = new MenuItem { Header = "Delete" };
        delete.Click += (_, _) => _delete(e.Id, e.Project.Name);
        var menu = new ContextMenu { ItemsSource = new[] { rename, delete } };
        var more = new Button
        {
            Content = "⋯", Background = Brushes.Transparent, Foreground = Secondary, FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(more, "Rename or delete");
        var cells = new Control[]
        {
            picture, Ui.Label(e.Project.Name, 13, Primary, bold: true), Ui.Label(Ago(e.Modified), 12, Secondary),
            Ui.Label(e.Project.Saved ? "Project" : "Draft", 12, e.Project.Saved ? Gold : Secondary),
            Ui.Label(Length(e.Project.Timeline.TotalMs), 12, Secondary), more,
        };
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        var row = new Button { Content = grid, ContextMenu = menu };
        row.Classes.Add("row");
        row.Click += (_, _) => _open(new[] { "--project", e.Id });
        more.Click += (_, args) => { args.Handled = true; menu.Open(row); };
        return row;
    }

    private void Formats()
    {
        Formats_.Children.Clear();
        Line("Landscape 16:9", _entries.Count(e => !e.Project.Portrait));
        Line("Portrait 9:16", _entries.Count(e => e.Project.Portrait));

        void Line(string name, int count)
        {
            var title = new DockPanel();
            var number = Ui.Label(count.ToString(), 12, Secondary);
            DockPanel.SetDock(number, Dock.Right);
            title.Children.Add(number);
            title.Children.Add(Ui.Label(name, 13, Primary));
            var bar = new ProgressBar
            {
                Value = _entries.Count == 0 ? 0 : 100.0 * count / _entries.Count, Maximum = 100, MinWidth = 0, Height = 6,
                Foreground = Gold, Background = Faint,
            };
            Formats_.Children.Add(new StackPanel { Spacing = 6, Children = { title, bar } });
        }
    }

    private void Activity()
    {
        Activity_.Children.Clear();
        var counts = Enumerable.Range(0, 14).Select(i => DaysAgo(13 - i).Count()).ToList();
        var top = Math.Max(1, counts.Max());
        for (var i = 0; i < 14; i++)
        {
            var day = DateTime.Today.AddDays(i - 13);
            var bar = new Border
            {
                Width = 22, Height = Math.Max(3, 120.0 * counts[i] / top), CornerRadius = new CornerRadius(4),
                Background = counts[i] > 0 ? Gold : Faint, HorizontalAlignment = HorizontalAlignment.Center,
            };
            ToolTip.SetTip(bar, $"{day:d MMM}: {counts[i]}");
            var label = Ui.Label(day.Day.ToString(), 10, Secondary);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var column = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom, Children = { bar, label } };
            Grid.SetColumn(column, i);
            Activity_.Children.Add(column);
        }
    }

    private static string Length(long ms) => $"{ms / 60000}:{ms / 1000 % 60:00}";

    private static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1048576.0:0.0} MB",
        _ => $"{bytes / 1073741824.0:0.0} GB",
    };

    private static string Ago(DateTime time)
    {
        var gone = DateTime.Now - time;
        return gone.TotalMinutes < 1 ? "Just now"
            : gone.TotalHours < 1 ? $"{(int)gone.TotalMinutes} min ago"
            : gone.TotalDays < 1 ? $"{(int)gone.TotalHours} h ago"
            : gone.TotalDays < 7 ? $"{(int)gone.TotalDays} d ago"
            : time.ToString("d MMM yyyy");
    }
}
