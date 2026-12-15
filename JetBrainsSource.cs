using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Ignis.Plugin.RecentProjects;

/// <summary>What a JetBrains product is called, and its program. Anything not listed is shown with its folder's name.</summary>
internal sealed record JetBrainsProduct(string Editor, string ExeName);

/// <summary>
/// The recent projects of the JetBrains IDEs: <c>%APPDATA%\JetBrains\&lt;Product&gt;&lt;version&gt;\options\</c>
/// <c>recentProjects.xml</c> (and <c>recentSolutions.xml</c> for Rider), the newest version of each product that has one.
/// Each entry says when the project was last activated. The program is found in Program Files, in
/// <c>%LOCALAPPDATA%\Programs</c> or in the Toolbox's apps folder; when it is not, the project's path is opened with
/// Windows' own choice instead.
/// </summary>
internal sealed partial class JetBrainsSource(Locations locations) : IProjectSource
{
    private static readonly Dictionary<string, JetBrainsProduct> Products = new(StringComparer.OrdinalIgnoreCase)
    {
        ["IntelliJIdea"] = new("IntelliJ IDEA", "idea64.exe"),
        ["IdeaIC"] = new("IntelliJ IDEA Community", "idea64.exe"),
        ["PyCharm"] = new("PyCharm", "pycharm64.exe"),
        ["PyCharmCE"] = new("PyCharm Community", "pycharm64.exe"),
        ["WebStorm"] = new("WebStorm", "webstorm64.exe"),
        ["Rider"] = new("Rider", "rider64.exe"),
        ["CLion"] = new("CLion", "clion64.exe"),
        ["GoLand"] = new("GoLand", "goland64.exe"),
        ["DataGrip"] = new("DataGrip", "datagrip64.exe"),
        ["DataSpell"] = new("DataSpell", "dataspell64.exe"),
        ["PhpStorm"] = new("PhpStorm", "phpstorm64.exe"),
        ["RubyMine"] = new("RubyMine", "rubymine64.exe"),
        ["RustRover"] = new("RustRover", "rustrover64.exe"),
        ["Aqua"] = new("Aqua", "aqua64.exe"),
    };

    private static readonly string[] ListFiles = ["recentProjects.xml", "recentSolutions.xml"];

    [GeneratedRegex(@"^(?<product>[A-Za-z]+)(?<version>\d{4}\.\d+(\.\d+)?)$")]
    private static partial Regex ConfigFolder();

    public string Name => "JetBrains";

    public IReadOnlyList<RecentProject> Read(Action<string, Exception> problem)
    {
        var root = Path.Combine(locations.AppData, "JetBrains");
        if (!Directory.Exists(root))
            return [];

        var launchers = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RecentProject>();
        foreach (var (product, folder) in NewestFolderPerProduct(root))
        {
            var info = Products.GetValueOrDefault(product) ?? new JetBrainsProduct(product, "");
            var entries = new Dictionary<string, RecentProject>();
            foreach (var file in ListFiles.Select(f => Path.Combine(folder, "options", f)).Where(File.Exists))
            {
                try
                {
                    foreach (var (path, lastUsed, displayName) in ReadList(file))
                    {
                        var launcher = info.ExeName.Length == 0 ? null : FindLauncher(info.ExeName, launchers);
                        var project = new RecentProject(info.Editor, displayName ?? ProjectPaths.NameOf(path, dropExtension: File.Exists(path)), path, lastUsed, launcher);
                        var key = ProjectPaths.Key(path);
                        if (!entries.TryGetValue(key, out var known) || known.LastUsed < lastUsed)
                            entries[key] = project;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
                {
                    problem(Path.GetFileName(folder) + @"\options\" + Path.GetFileName(file), ex);
                }
            }

            result.AddRange(entries.Values);
        }

        return result.OrderByDescending(r => r.LastUsed).ToList();
    }

    /// <summary>For each product the newest version's folder that has a recent list, by version number (2025.10 is after 2025.9).</summary>
    private static IEnumerable<(string Product, string Folder)> NewestFolderPerProduct(string root)
    {
        var folders = new List<(string Product, Version Version, string Path)>();
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var match = ConfigFolder().Match(Path.GetFileName(dir));
            if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out var version))
                continue;
            if (!ListFiles.Any(f => File.Exists(Path.Combine(dir, "options", f))))
                continue;
            folders.Add((match.Groups["product"].Value, version, dir));
        }

        return folders.GroupBy(f => f.Product, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(f => f.Version).First())
            .Select(f => (f.Product, f.Path));
    }

    private IEnumerable<(string Path, DateTimeOffset LastUsed, string? DisplayName)> ReadList(string file)
    {
        var written = File.GetLastWriteTimeUtc(file);
        XDocument doc;
        using (var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
            doc = XDocument.Load(reader);

        var found = new List<(string, DateTimeOffset, string?)>();
        foreach (var entry in doc.Descendants("entry"))
        {
            if (entry.Attribute("key")?.Value is not { } key || ExpandPath(key) is not { } path || !ProjectPaths.Exists(path))
                continue;
            var stamp = Timestamp(entry, "activationTimestamp") ?? Timestamp(entry, "projectOpenTimestamp")
                ?? new DateTimeOffset(written, TimeSpan.Zero);
            var name = entry.Descendants("RecentProjectMetaInfo").FirstOrDefault()?.Attribute("displayName")?.Value;
            found.Add((path, stamp, string.IsNullOrWhiteSpace(name) ? null : name));
        }

        if (found.Count > 0)
            return found;

        // Older versions kept an ordered list of paths, newest first, without times.
        var older = doc.Descendants("option").Where(o => (string?)o.Attribute("name") == "recentPaths")
            .Descendants("option").Select(o => (string?)o.Attribute("value"));
        foreach (var value in older)
        {
            if (ExpandPath(value) is { } path && ProjectPaths.Exists(path))
                found.Add((path, new DateTimeOffset(written, TimeSpan.Zero).AddMinutes(-found.Count), null));
        }

        return found;
    }

    private static DateTimeOffset? Timestamp(XElement entry, string name)
    {
        var value = entry.Descendants("option").FirstOrDefault(o => (string?)o.Attribute("name") == name)?.Attribute("value")?.Value;
        // A value outside what a date can hold is no time at all (the next kind of time, or the file's, is used).
        const long LastValidMs = 253_402_300_799_999;
        return long.TryParse(value, out var ms) && ms > 0 && ms <= LastValidMs ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
    }

    private string? ExpandPath(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return ProjectPaths.FromPath(text.Replace("$USER_HOME$", locations.UserHome, StringComparison.Ordinal));
    }

    /// <summary>The newest build of the product's program, looked for once per read.</summary>
    private string? FindLauncher(string exeName, Dictionary<string, string?> cache)
    {
        if (cache.TryGetValue(exeName, out var known))
            return known;

        var candidates = new List<string>();
        void AddFrom(string root, int depth)
        {
            foreach (var dir in DirectoriesAt(root, depth))
            {
                var exe = Path.Combine(dir, "bin", exeName);
                if (File.Exists(exe))
                    candidates.Add(exe);
            }
        }

        AddFrom(Path.Combine(locations.ProgramFiles, "JetBrains"), 1);
        AddFrom(Path.Combine(locations.LocalAppData, "Programs"), 1);
        AddFrom(Path.Combine(locations.LocalAppData, "JetBrains", "Toolbox", "apps"), 3);

        return cache[exeName] = candidates.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    private static IEnumerable<string> DirectoriesAt(string root, int depth)
    {
        if (!Directory.Exists(root))
            return [];
        IEnumerable<string> level = [root];
        for (var i = 0; i < depth; i++)
            level = level.SelectMany(SafeSubdirectories).ToList();
        return level;
    }

    private static IEnumerable<string> SafeSubdirectories(string dir)
    {
        try
        {
            return Directory.GetDirectories(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
