using System.Text.Json;

namespace Ignis.Plugin.RecentProjects;

/// <summary>One VS Code build: where it keeps its data (under %APPDATA%) and its program (under Programs or Program Files).</summary>
internal sealed record VsCodeFlavour(string Editor, string DataFolder, string InstallFolder, string ExeName)
{
    public static readonly VsCodeFlavour Code = new("VS Code", "Code", "Microsoft VS Code", "Code.exe");
    public static readonly VsCodeFlavour Insiders = new("VS Code Insiders", "Code - Insiders", "Microsoft VS Code Insiders", "Code - Insiders.exe");
    public static readonly VsCodeFlavour Cursor = new("Cursor", "Cursor", "cursor", "Cursor.exe");

    public static IReadOnlyList<VsCodeFlavour> All { get; } = [Code, Insiders, Cursor];
}

/// <summary>
/// The recently opened list of VS Code (and Insiders, and Cursor, which keep it the same way): the
/// <c>history.recentlyOpenedPathsList</c> row of <c>globalStorage\state.vscdb</c>, or <c>openedPathsList</c> in the
/// older <c>storage.json</c>. Neither file says when an entry was opened, only the order (newest first), so the entries
/// get times one minute apart, counted back from when the file was last written.
/// </summary>
internal sealed class VsCodeSource(Locations locations, VsCodeFlavour flavour) : IProjectSource
{
    private const string HistoryKey = "history.recentlyOpenedPathsList";

    public string Name => flavour.Editor;

    public IReadOnlyList<RecentProject> Read(Action<string, Exception> problem)
    {
        try
        {
            return ReadLists();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            problem(flavour.Editor + "'s recent list", ex);
            return [];
        }
    }

    private List<RecentProject> ReadLists()
    {
        var storage = Path.Combine(locations.AppData, flavour.DataFolder, "User", "globalStorage");
        if (!Directory.Exists(storage))
            return [];

        var db = Path.Combine(storage, "state.vscdb");
        var json = Path.Combine(storage, "storage.json");
        var launcher = ProjectPaths.FirstExisting(
            Path.Combine(locations.LocalAppData, "Programs", flavour.InstallFolder, flavour.ExeName),
            Path.Combine(locations.ProgramFiles, flavour.InstallFolder, flavour.ExeName));

        List<string> paths = [];
        var written = DateTime.UtcNow;
        var found = false;
        if (File.Exists(db))
        {
            var text = WinSqlite.ReadItem(db, HistoryKey);
            if (text is not null)
            {
                using var doc = JsonDocument.Parse(text);
                AddEntries(doc.RootElement, paths);
                written = File.GetLastWriteTimeUtc(db);
                found = true;
            }
        }

        if (!found && File.Exists(json))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(json));
            if (doc.RootElement.TryGetProperty("openedPathsList", out var list))
            {
                AddEntries(list, paths);
                AddOlder(list, "workspaces3", paths);
                AddOlder(list, "workspaces2", paths);
                AddOlder(list, "files3", paths);
            }
            written = File.GetLastWriteTimeUtc(json);
        }

        var seen = new HashSet<string>();
        var result = new List<RecentProject>();
        foreach (var path in paths)
        {
            if (!ProjectPaths.Exists(path) || !seen.Add(ProjectPaths.Key(path)))
                continue;
            var isWorkspace = path.EndsWith(".code-workspace", StringComparison.OrdinalIgnoreCase);
            result.Add(new RecentProject(
                flavour.Editor,
                ProjectPaths.NameOf(path, dropExtension: isWorkspace),
                path,
                new DateTimeOffset(written, TimeSpan.Zero).AddMinutes(-result.Count),
                launcher));
        }

        return result;
    }

    /// <summary>The list as the current versions write it: <c>entries</c> of folderUri, fileUri or workspace.configPath.</summary>
    private static void AddEntries(JsonElement root, List<string> paths)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("entries", out var entries)
            || entries.ValueKind != JsonValueKind.Array)
            return;
        foreach (var entry in entries.EnumerateArray())
            AddEntry(entry, paths);
    }

    private static void AddEntry(JsonElement entry, List<string> paths)
    {
        if (entry.ValueKind == JsonValueKind.String)
        {
            Add(entry.GetString(), paths);
            return;
        }

        if (entry.ValueKind != JsonValueKind.Object)
            return;
        Add(String(entry, "folderUri"), paths);
        Add(String(entry, "fileUri"), paths);
        Add(String(entry, "configURIPath"), paths);
        if (entry.TryGetProperty("workspace", out var workspace) && workspace.ValueKind == JsonValueKind.Object)
            Add(String(workspace, "configPath"), paths);
    }

    /// <summary>The lists of older versions: strings (a path or a URI) or objects like the entries.</summary>
    private static void AddOlder(JsonElement list, string name, List<string> paths)
    {
        if (!list.TryGetProperty(name, out var items) || items.ValueKind != JsonValueKind.Array)
            return;
        foreach (var item in items.EnumerateArray())
            AddEntry(item, paths);
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void Add(string? uriOrPath, List<string> paths)
    {
        if (ProjectPaths.FromUriOrPath(uriOrPath) is { } path)
            paths.Add(path);
    }
}
