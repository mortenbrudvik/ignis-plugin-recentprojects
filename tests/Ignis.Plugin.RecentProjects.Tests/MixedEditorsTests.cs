using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public sealed class MixedEditorsTests : IDisposable
{
    private readonly Sandbox _box = new();
    public void Dispose() => _box.Dispose();

    [Fact]
    public void PlainProjShowsTheGenuinelyNewestAcrossEditors()
    {
        var vsNew = _box.Project("vs-new");
        var vsOld = _box.Project("vs-old");
        var rider = _box.Project("rider-mid");
        var stale = _box.Project("rider-ancient");
        _box.StateDb(_box.Under(_box.AppData, "Code", "User", "globalStorage", "state.vscdb"), ("history.recentlyOpenedPathsList",
            "{\"entries\":[{\"folderUri\":\"" + Sandbox.FileUri(vsNew) + "\"},{\"folderUri\":\"" + Sandbox.FileUri(vsOld) + "\"}]}"));
        // The database was saved just now, but the folders were used long ago.
        _box.WorkspaceStorage("Code", "h1", "folder", vsNew, new DateTime(2025, 6, 10, 0, 0, 0, DateTimeKind.Utc));
        _box.WorkspaceStorage("Code", "h2", "folder", vsOld, new DateTime(2025, 1, 10, 0, 0, 0, DateTimeKind.Utc));
        var slash = (string p) => p.Replace('\\', '/');
        _box.File(_box.Under(_box.AppData, "JetBrains", "Rider2025.3", "options", "recentSolutions.xml"), $"""
            <application><component name="RiderRecentProjectsManager"><option name="additionalInfo"><map>
              <entry key="{slash(rider)}"><value><RecentProjectMetaInfo><option name="activationTimestamp" value="{new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()}" /></RecentProjectMetaInfo></value></entry>
              <entry key="{slash(stale)}"><value><RecentProjectMetaInfo><option name="activationTimestamp" value="{new DateTimeOffset(2020, 3, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds()}" /></RecentProjectMetaInfo></value></entry>
            </map></option></component></application>
            """);
        var index = new ProjectIndex(
            [new VsCodeSource(_box.Locations, VsCodeFlavour.Code), new JetBrainsSource(_box.Locations)],
            new FakeTimeProvider(DateTimeOffset.UtcNow), _ => { });

        index.Search("").Select(r => r.Name).ShouldBe(["vs-new", "rider-mid", "vs-old", "rider-ancient"]);
    }
}
