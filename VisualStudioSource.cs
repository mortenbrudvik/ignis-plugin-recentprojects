using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace Ignis.Plugin.RecentProjects;

/// <summary>
/// The recent solutions and folders of Visual Studio (2019 and later): the <c>CodeContainers.Offline</c> value in
/// <c>%LOCALAPPDATA%\Microsoft\VisualStudio\&lt;version&gt;.0_&lt;id&gt;\ApplicationPrivateSettings.xml</c>, a JSON list with
/// each item's full path and when it was last accessed. Experimental instances (<c>...Exp</c>) are not read.
/// </summary>
internal sealed partial class VisualStudioSource(Locations locations) : IProjectSource
{
    public const string Editor = "Visual Studio";

    [GeneratedRegex(@"^\d+\.0_[0-9a-fA-F]+$")]
    private static partial Regex InstanceFolder();

    public string Name => Editor;

    public IReadOnlyList<RecentProject> Read(Action<string, Exception> problem)
    {
        var root = Path.Combine(locations.LocalAppData, "Microsoft", "VisualStudio");
        if (!Directory.Exists(root))
            return [];

        var launcher = FindDevenv();
        var byPath = new Dictionary<string, RecentProject>();
        foreach (var dir in Directory.EnumerateDirectories(root).Where(d => InstanceFolder().IsMatch(Path.GetFileName(d))))
        {
            var file = Path.Combine(dir, "ApplicationPrivateSettings.xml");
            if (!File.Exists(file))
                continue;
            try
            {
                foreach (var project in ReadFile(file, launcher))
                {
                    var key = ProjectPaths.Key(project.Path);
                    if (!byPath.TryGetValue(key, out var known) || known.LastUsed < project.LastUsed)
                        byPath[key] = project;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or JsonException)
            {
                problem(Path.GetFileName(dir) + @"\ApplicationPrivateSettings.xml", ex);
            }
        }

        return byPath.Values.OrderByDescending(p => p.LastUsed).ToList();
    }

    private static List<RecentProject> ReadFile(string file, string? launcher)
    {
        var json = FindList(file);
        if (json is null)
            return [];

        var result = new List<RecentProject>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return result;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("Value", out var value)
                || value.ValueKind != JsonValueKind.Object)
                continue;
            if (value.TryGetProperty("IsLocal", out var local) && local.ValueKind == JsonValueKind.False)
                continue;

            string? text = null;
            if (value.TryGetProperty("LocalProperties", out var props) && props.ValueKind == JsonValueKind.Object
                && props.TryGetProperty("FullPath", out var full) && full.ValueKind == JsonValueKind.String)
                text = full.GetString();
            if (text is null && item.TryGetProperty("Key", out var key) && key.ValueKind == JsonValueKind.String)
                text = key.GetString();

            if (ProjectPaths.FromPath(text) is not { } path || !ProjectPaths.Exists(path))
                continue;
            var accessed = value.TryGetProperty("LastAccessed", out var when) && when.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(when.GetString(), System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : DateTimeOffset.MinValue;
            result.Add(new RecentProject(Editor, ProjectPaths.NameOf(path, dropExtension: File.Exists(path)), path, accessed, launcher));
        }

        return result;
    }

    /// <summary>The text of the list, read as a stream: the settings file can be large and holds much else.</summary>
    private static string? FindList(string file)
    {
        using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.Name != "collection"
                || reader.GetAttribute("name") != "CodeContainers.Offline")
                continue;
            using var inner = reader.ReadSubtree();
            while (inner.Read())
            {
                if (inner.NodeType == XmlNodeType.Element && inner.Name == "value" && inner.GetAttribute("name") == "value")
                    return inner.ReadElementContentAsString();
            }

            return null;
        }

        return null;
    }

    /// <summary>
    /// The newest <c>devenv.exe</c> under <c>Microsoft Visual Studio\&lt;year&gt;\&lt;edition&gt;\Common7\IDE</c> in Program Files
    /// or Program Files (x86) (Community, Professional, Enterprise, Preview...), or null.
    /// </summary>
    private string? FindDevenv()
    {
        try
        {
            // Visual Studio 2022 and later are 64-bit (Program Files); 2019 and older are in Program Files (x86).
            return new[] { locations.ProgramFiles, locations.ProgramFilesX86 }
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(programFiles => Path.Combine(programFiles, "Microsoft Visual Studio"))
                .Where(Directory.Exists)
                .SelectMany(Directory.EnumerateDirectories)
                .SelectMany(Directory.EnumerateDirectories)
                .Select(edition => Path.Combine(edition, "Common7", "IDE", "devenv.exe"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
