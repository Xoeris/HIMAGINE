namespace HIMAGINE.Shared;

/// <summary>Projects on this computer: one folder each, holding project.json, thumbnail.png and voiceovers.</summary>
public sealed class Library
{
    public string Root { get; }

    public Library(string? root = null)
    {
        Root = root
            ?? Environment.GetEnvironmentVariable("HIMAGINE_PROJECTS")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HIMAGINE", "projects");
    }

    public static string NewId() => DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4];

    public string Folder(string id) => Path.Combine(Root, id);
    public string Thumbnail(string id) => Path.Combine(Folder(id), "thumbnail.png");
    private string File_(string id) => Path.Combine(Folder(id), "project.json");

    public Project? Load(string id) => File.Exists(File_(id)) ? Project.FromJson(File.ReadAllText(File_(id))) : null;

    /// <summary>Writes through a temporary file, so a crash cannot leave half a project behind.</summary>
    public void Save(string id, Project project)
    {
        Directory.CreateDirectory(Folder(id));
        var temp = File_(id) + ".tmp";
        File.WriteAllText(temp, project.ToJson());
        File.Move(temp, File_(id), overwrite: true);
    }

    public void Delete(string id)
    {
        if (Directory.Exists(Folder(id))) Directory.Delete(Folder(id), recursive: true);
    }

    /// <summary>Every readable project, the most recently changed first.</summary>
    public List<(string Id, Project Project)> List()
    {
        var found = new List<(string, Project)>();
        if (!Directory.Exists(Root)) return found;
        foreach (var dir in Directory.GetDirectories(Root).OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "project.json"))))
        {
            var id = Path.GetFileName(dir);
            if (Load(id) is { } p) found.Add((id, p));
        }
        return found;
    }
}
