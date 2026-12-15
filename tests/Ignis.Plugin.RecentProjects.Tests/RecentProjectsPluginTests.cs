using System.Reflection;
using Ignis.Plugins.Protocol;
using Ignis.Plugins.Sdk;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public sealed class RecentProjectsPluginTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private readonly Sandbox _box = new();
    public void Dispose() => _box.Dispose();

    private sealed class Fixed(params RecentProject[] rows) : IProjectSource
    {
        public string Name => "fixed";
        public IReadOnlyList<RecentProject> Read(Action<string, Exception> problem) => rows;
    }

    private RecentProject P(string editor, string path, int minutesAgo, string? launcher = null) =>
        new(editor, Path.GetFileNameWithoutExtension(path), path, Now.AddMinutes(-minutesAgo), launcher);

    private static RecentProjectsPlugin Plugin(params RecentProject[] rows) =>
        new(new ProjectIndex([new Fixed(rows)], new FakeTimeProvider(Now), _ => { }));

    private static async Task<List<PluginResult>> Query(RecentProjectsPlugin plugin, string text)
    {
        var rows = new List<PluginResult>();
        await foreach (var row in plugin.QueryAsync(new PluginQuery(text, "proj", "typing"), CancellationToken.None))
            rows.Add(row);
        return rows;
    }

    /// <summary>The actions as they go to Ignis (their kind and target are not public in the SDK).</summary>
    private static IReadOnlyList<ActionDto> Wire(PluginResult row) =>
        ((ResultDto)typeof(PluginResult).GetMethod("ToDto", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(row, null)!).Actions!;

    [Fact]
    public async Task RowsShowTheNameTheEditorAndThePathNewestFirst()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        var rows = await Query(Plugin(P("VS Code", a, 10), P("Rider", b, 2)), "");

        rows.Select(r => r.Title).ShouldBe(["beta", "alpha"]);
        rows[0].Subtitle.ShouldBe($"Rider · {b}");
        rows[1].Subtitle.ShouldBe($"VS Code · {a}");
        rows[0].Score!.Value.ShouldBeGreaterThan(rows[1].Score!.Value);
        rows.Select(r => r.Id).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task TheQueryTextFiltersByNameAndPath()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        var rows = await Query(Plugin(P("VS Code", a, 10), P("Rider", b, 2)), "alp");

        rows.ShouldHaveSingleItem().Title.ShouldBe("alpha");
    }

    [Fact]
    public async Task WithNothingRecentAnEmptySearchSaysSoButATypedOneShowsNothing()
    {
        var plugin = Plugin();

        var empty = (await Query(plugin, "")).ShouldHaveSingleItem();
        empty.Title.ShouldBe("No recent projects found");
        empty.Actions.ShouldBeEmpty();
        (await Query(plugin, "x")).ShouldBeEmpty();
    }

    [Fact]
    public async Task AnEditorWithAProgramStartsItWithThePathAndOffersExplorerAndCopy()
    {
        var a = _box.Project("alpha");
        var exe = _box.Exe(_box.Under(_box.Root, "Code.exe"));
        var row = (await Query(Plugin(P("VS Code", a, 1, exe)), "")).Single();

        var actions = Wire(row);

        actions.Count.ShouldBe(3);
        actions[0].Kind.ShouldBe("launch");
        actions[0].Title.ShouldBe("Open in VS Code");
        actions[0].Command.ShouldBe(exe);
        actions[0].Args.ShouldBe([a]);
        actions[0].Default.ShouldBeTrue();
        actions[1].Kind.ShouldBe("open");
        actions[1].Title.ShouldBe("Show in Explorer");
        actions[1].Target.ShouldBe(a);
        actions[1].Shortcut.ShouldBe("Alt+O");
        actions[2].Kind.ShouldBe("copy");
        actions[2].Title.ShouldBe("Copy path");
        actions[2].Text.ShouldBe(a);
        actions[2].Shortcut.ShouldBe("Alt+C");
    }

    [Fact]
    public async Task ASolutionShowsItsFolderInExplorerNotTheFile()
    {
        var sln = _box.File(_box.Under(_box.Root, "code", "app", "app.sln"));
        var exe = _box.Exe(_box.Under(_box.Root, "rider64.exe"));
        var row = (await Query(Plugin(P("Rider", sln, 1, exe)), "")).Single();

        var actions = Wire(row);

        actions[0].Args.ShouldBe([sln]);
        actions[1].Target.ShouldBe(Path.GetDirectoryName(sln));
    }

    [Fact]
    public async Task WithoutDevenvASolutionOpensByAssociationAsOpenSolution()
    {
        var sln = _box.File(_box.Under(_box.Root, "code", "app", "app.sln"));
        var row = (await Query(Plugin(P("Visual Studio", sln, 1)), "")).Single();

        var actions = Wire(row);

        actions.Count.ShouldBe(3);
        actions[0].Kind.ShouldBe("open");
        actions[0].Title.ShouldBe("Open solution");
        actions[0].Target.ShouldBe(sln);
        actions[0].Default.ShouldBeTrue();
        actions[1].Title.ShouldBe("Show in Explorer");
        actions[1].Target.ShouldBe(Path.GetDirectoryName(sln));
    }

    [Fact]
    public async Task WithDevenvVisualStudioIsStartedWithThePathAsOneArgument()
    {
        var sln = _box.File(_box.Under(_box.Root, "code", "my app", "my app.sln"));
        var exe = _box.Exe(_box.Under(_box.Root, "devenv.exe"));
        var row = (await Query(Plugin(P("Visual Studio", sln, 1, exe)), "")).Single();

        var actions = Wire(row);

        actions[0].Kind.ShouldBe("launch");
        actions[0].Title.ShouldBe("Open in Visual Studio");
        actions[0].Command.ShouldBe(exe);
        actions[0].Args.ShouldBe([sln]);
    }

    [Fact]
    public async Task AVisualStudioFolderWithoutDevenvOpensInExplorer()
    {
        var folder = _box.Project("webapp");
        var row = (await Query(Plugin(P("Visual Studio", folder, 1)), "")).Single();

        var actions = Wire(row);

        actions[0].Kind.ShouldBe("open");
        actions[0].Title.ShouldBe("Open folder");
        actions[0].Target.ShouldBe(folder);
    }

    [Fact]
    public async Task WithoutAProgramTheFolderIsOpenedInExplorerAsTheDefault()
    {
        var a = _box.Project("alpha");
        var row = (await Query(Plugin(P("Rider", a, 1)), "")).Single();

        var actions = Wire(row);

        actions.Count.ShouldBe(2);
        actions[0].Kind.ShouldBe("open");
        actions[0].Title.ShouldBe("Open folder");
        actions[0].Target.ShouldBe(a);
        actions[0].Default.ShouldBeTrue();
        actions[0].Shortcut.ShouldBe("Alt+O");
        actions[1].Kind.ShouldBe("copy");
        actions[1].Shortcut.ShouldBe("Alt+C");
    }

    [Fact]
    public async Task TheShortcutsAreAllowedBySdkRule()
    {
        var a = _box.Project("alpha");
        var exe = _box.Exe(_box.Under(_box.Root, "Code.exe"));
        var row = (await Query(Plugin(P("VS Code", a, 1, exe)), "")).Single();

        Wire(row).Where(x => x.Shortcut is not null).ShouldAllBe(x => x.Shortcut!.StartsWith("Alt+"));
    }

    [Fact]
    public async Task StartingTheWarmUpReturnsAtOnceAndReadsTheSourcesOnce()
    {
        var gate = new ManualResetEventSlim();
        var source = new Counting(gate);
        var plugin = new RecentProjectsPlugin(new ProjectIndex([source], new FakeTimeProvider(Now), _ => { }));

        plugin.StartWarmUp();          // must not wait for the slow source
        source.Entered.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();
        gate.Set();
        (await Query(plugin, "")).Count.ShouldBe(1);
        source.Reads.ShouldBe(1);
    }

    private sealed class Counting(ManualResetEventSlim gate) : IProjectSource
    {
        public int Reads;
        public ManualResetEventSlim Entered { get; } = new();
        public string Name => "counting";
        public IReadOnlyList<RecentProject> Read(Action<string, Exception> problem)
        {
            Interlocked.Increment(ref Reads);
            Entered.Set();
            gate.Wait(TimeSpan.FromSeconds(10));
            return [new RecentProject("VS Code", "a", @"C:\a", Now, null)];
        }
    }
}
