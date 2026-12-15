using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public sealed class ProjectIndexTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);
    private readonly List<string> _warnings = [];

    private sealed class FakeSource(string name, Func<Action<string, Exception>, IReadOnlyList<RecentProject>> read) : IProjectSource
    {
        public int Reads;
        public string Name => name;
        public IReadOnlyList<RecentProject> Read(Action<string, Exception> problem)
        {
            Reads++;
            return read(problem);
        }
    }

    private static RecentProject P(string editor, string path, int minutesAgo) =>
        new(editor, Path.GetFileName(path), path, Now.AddMinutes(-minutesAgo), null);

    private static FakeSource Source(params RecentProject[] rows) => new("fake", _ => rows);

    private ProjectIndex Index(params IProjectSource[] sources) =>
        new(sources, _time, message => _warnings.Add(message));

    [Fact]
    public void AllEditorsAreMergedNewestFirst()
    {
        var index = Index(
            Source(P("VS Code", @"C:\a\alpha", 30), P("VS Code", @"C:\a\gamma", 5)),
            Source(P("Rider", @"C:\a\beta", 10)));

        index.Search("").Select(r => r.Name).ShouldBe(["gamma", "beta", "alpha"]);
    }

    [Fact]
    public void TheSameFolderInTwoEditorsGivesTwoRowsButOnceInOne()
    {
        var index = Index(
            Source(P("VS Code", @"C:\a\alpha", 30), P("VS Code", @"c:\A\ALPHA", 5)),
            Source(P("Rider", @"C:\a\alpha", 10)));

        var rows = index.Search("");

        rows.Count.ShouldBe(2);
        rows.Select(r => r.Editor).ShouldBe(["VS Code", "Rider"]);
        rows[0].LastUsed.ShouldBe(Now.AddMinutes(-5));
    }

    [Fact]
    public void EveryWordMustBeInTheNameOrThePathIgnoringCase()
    {
        var index = Index(Source(
            P("VS Code", @"C:\code\Ignis\plugins", 1),
            P("VS Code", @"C:\code\ignis-plugin-clip", 2),
            P("VS Code", @"C:\other\ignis", 3)));

        index.Search("ignis").Count.ShouldBe(3);
        index.Search("IGNIS plug").Select(r => r.Path).ShouldBe([@"C:\code\Ignis\plugins", @"C:\code\ignis-plugin-clip"]);
        index.Search("code clip").Select(r => r.Path).ShouldBe([@"C:\code\ignis-plugin-clip"]);
        index.Search("zzz").ShouldBeEmpty();
        index.Search("  ignis   other ").Select(r => r.Path).ShouldBe([@"C:\other\ignis"]);
    }

    [Fact]
    public void AnEmptySearchGivesTheTwentyNewestAndASearchAtMostFifty()
    {
        var rows = Enumerable.Range(0, 80).Select(i => P("VS Code", $@"C:\a\p{i:D2}", i)).ToArray();
        var index = Index(Source(rows));

        var all = index.Search("");
        all.Count.ShouldBe(20);
        all[0].Name.ShouldBe("p00");
        index.Search("p").Count.ShouldBe(50);
    }

    [Fact]
    public void TheListIsReadOnceFor30SecondsThenAgain()
    {
        var source = Source(P("VS Code", @"C:\a\alpha", 1));
        var index = Index(source);

        index.Search("");
        index.Search("a");
        _time.Advance(TimeSpan.FromSeconds(29));
        index.Search("");
        source.Reads.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(2));
        index.Search("");
        SpinWait.SpinUntil(() => source.Reads == 2, TimeSpan.FromSeconds(10)).ShouldBeTrue(); // the refresh runs in the background
        source.Reads.ShouldBe(2);
    }

    [Fact]
    public void AProblemIsLoggedOnceNotAtEveryRead()
    {
        var source = new FakeSource("fake", problem =>
        {
            problem("Rider2025.3\\options\\recentSolutions.xml", new IOException("locked"));
            return [P("Rider", @"C:\a\x", 1)];
        });
        var index = Index(source);

        index.Search("").Count.ShouldBe(1);
        _time.Advance(TimeSpan.FromMinutes(1));
        index.Search("").Count.ShouldBe(1);

        _warnings.ShouldHaveSingleItem().ShouldBe("Skipped Rider2025.3\\options\\recentSolutions.xml: IOException");
    }

    [Fact]
    public void ASourceThatThrowsIsSkippedAndLoggedOnceWithoutAMessage()
    {
        var bad = new FakeSource("Bad editor", _ => throw new InvalidOperationException("C:\\secret\\path in text"));
        var index = Index(bad, Source(P("VS Code", @"C:\a\alpha", 1)));

        index.Search("").Select(r => r.Name).ShouldBe(["alpha"]);
        _time.Advance(TimeSpan.FromMinutes(1));
        index.Search("");

        _warnings.ShouldHaveSingleItem().ShouldBe("Skipped Bad editor: InvalidOperationException");
    }

    [Fact]
    public async Task WarmingReadsTheSourcesOnceAndTheFirstQueryUsesThat()
    {
        var source = Source(P("VS Code", @"C:\a\alpha", 1));
        var index = Index(source);

        index.Warm();
        source.Reads.ShouldBe(1);

        index.Search("").Count.ShouldBe(1);
        source.Reads.ShouldBe(1);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AQueryDuringTheBuildWaitsForItAndTheSourcesAreReadOnce()
    {
        var entered = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var source = new FakeSource("slow", _ =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return [P("VS Code", @"C:\a\alpha", 1)];
        });
        var index = Index(source);

        var warm = Task.Run(index.Warm);
        entered.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();
        var query = Task.Run(() => index.Search(""));
        await Task.Delay(100);
        query.IsCompleted.ShouldBeFalse();

        release.Set();
        (await query).Count.ShouldBe(1);
        await warm;
        source.Reads.ShouldBe(1);
    }

    [Fact]
    public async Task AQueryIsAnsweredFromTheOldListWhileARefreshIsStuckOnTheDisk()
    {
        var entered = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var reads = 0;
        var source = new FakeSource("slow disk", _ =>
        {
            if (Interlocked.Increment(ref reads) > 1)
            {
                // The existence checks of the second read hang.
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(10));
            }

            return [P("VS Code", @"C:\a\alpha", 1)];
        });
        var index = Index(source);
        index.Search("").Count.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(31));
        var refresh = Task.Run(() => index.Search(""));
        entered.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();

        var query = Task.Run(() => index.Search("alpha"));
        (await Task.WhenAny(query, Task.Delay(2000))).ShouldBe(query);
        query.Result.Count.ShouldBe(1);
        source.Reads.ShouldBe(2);

        release.Set();
        (await refresh).Count.ShouldBe(1);
    }

    [Fact]
    public async Task AStaleListIsReturnedAtOnceAndRefreshedInTheBackground()
    {
        var entered = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var reads = 0;
        var source = new FakeSource("slow disk", _ =>
        {
            if (Interlocked.Increment(ref reads) == 1)
                return [P("VS Code", @"C:\a\old", 1)];
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return [P("VS Code", @"C:\a\new", 1)];
        });
        var index = Index(source);
        index.Search("").Single().Name.ShouldBe("old");

        _time.Advance(TimeSpan.FromSeconds(31));
        var first = Task.Run(() => index.Search(""));
        (await Task.WhenAny(first, Task.Delay(2000))).ShouldBe(first);
        first.Result.Single().Name.ShouldBe("old");
        entered.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue();

        // A second stale query does not start a second read.
        index.Search("").Single().Name.ShouldBe("old");
        source.Reads.ShouldBe(2);

        release.Set();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (index.Search("").Single().Name != "new" && DateTime.UtcNow < deadline)
            await Task.Delay(20);
        index.Search("").Single().Name.ShouldBe("new");
        source.Reads.ShouldBe(2);
    }
}