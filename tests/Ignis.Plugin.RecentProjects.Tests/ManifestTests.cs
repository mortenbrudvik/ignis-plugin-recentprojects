using System.Text.Json;
using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public class ManifestTests
{
    [Fact]
    public void ThePluginJson_IsTheDesignsManifest()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(FindPluginJson()));
        var root = doc.RootElement;

        root.GetProperty("id").GetString().ShouldBe("ignis.recentprojects");
        root.GetProperty("name").GetString().ShouldBe("Recent Projects");
        root.GetProperty("keyword").GetString().ShouldBe("proj");
        root.GetProperty("version").GetString().ShouldBe("1.0.1");
        root.GetProperty("protocolVersion").GetInt32().ShouldBe(1);
        root.GetProperty("minIgnisVersion").GetString().ShouldBe("2.2.0");
        root.GetProperty("author").GetString().ShouldBe("Morten Brudvik");
        root.GetProperty("description").GetString().ShouldBe(
            "Open folders and solutions you used recently in VS Code, Visual Studio and JetBrains IDEs. Type 'proj'.");
        // "open" is not a permission: Open of a folder or a file needs none. Only starting an editor needs "launch".
        root.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ShouldBe(["launch"]);
    }

    static string FindPluginJson()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "plugin.json");
            if (File.Exists(candidate) && File.Exists(Path.Combine(dir.FullName, "Ignis.Plugin.RecentProjects.csproj")))
                return candidate;
        }
        throw new FileNotFoundException("plugin.json of the repository");
    }
}
