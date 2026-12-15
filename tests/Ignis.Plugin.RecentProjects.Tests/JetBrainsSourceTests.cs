using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public sealed class JetBrainsSourceTests : IDisposable
{
    private readonly Sandbox _box = new();
    private readonly List<string> _problems = [];
    public void Dispose() => _box.Dispose();

    private string Options(string productFolder, string file) =>
        _box.Under(_box.AppData, "JetBrains", productFolder, "options", file);

    private static string Entry(string key, long activation, string extra = "") => $"""
        <entry key="{key}">
          <value>
            <RecentProjectMetaInfo frameTitle="x" {extra}>
              <option name="activationTimestamp" value="{activation}" />
              <option name="binFolder" value="$APPLICATION_HOME_DIR$/bin" />
              <option name="productionCode" value="RD" />
              <option name="projectOpenTimestamp" value="1" />
            </RecentProjectMetaInfo>
          </value>
        </entry>
        """;

    private static string Xml(string component, params string[] entries) => $"""
        <application>
          <component name="{component}">
            <option name="additionalInfo">
              <map>
        {string.Join("\n", entries)}
              </map>
            </option>
          </component>
        </application>
        """;

    private IReadOnlyList<RecentProject> Read() =>
        new JetBrainsSource(_box.Locations).Read((what, ex) => _problems.Add(what));

    private static string Slash(string path) => path.Replace('\\', '/');

    [Fact]
    public void ProjectsAreListedWithTheProductAndNewestActivationFirst()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        _box.File(Options("IntelliJIdea2024.3", "recentProjects.xml"),
            Xml("RecentProjectsManager", Entry(Slash(a), 1_700_000_000_000), Entry(Slash(b), 1_700_000_999_000)));

        var rows = Read();

        rows.Select(r => r.Name).ShouldBe(["beta", "alpha"]);
        rows.Select(r => r.Path).ShouldBe([b, a]);
        rows.ShouldAllBe(r => r.Editor == "IntelliJ IDEA");
        rows[0].LastUsed.ShouldBe(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_999_000));
    }

    [Fact]
    public void RiderSolutionsComeFromRecentSolutionsXml()
    {
        var sln = _box.File(_box.Under(_box.Root, "code", "app", "app.sln"));
        _box.File(Options("Rider2025.3", "recentSolutions.xml"),
            Xml("RiderRecentProjectsManager", Entry(Slash(sln), 5)));

        var row = Read().ShouldHaveSingleItem();

        row.Editor.ShouldBe("Rider");
        row.Name.ShouldBe("app");
        row.Path.ShouldBe(sln);
    }

    [Fact]
    public void UserHomeIsExpanded()
    {
        var home = Directory.CreateDirectory(_box.Under(_box.UserHome, "src", "proj1")).FullName;
        _box.File(Options("PyCharm2025.1", "recentProjects.xml"), Xml("RecentProjectsManager", Entry("$USER_HOME$/src/proj1", 5)));

        var row = Read().ShouldHaveSingleItem();

        row.Path.ShouldBe(home);
        row.Editor.ShouldBe("PyCharm");
    }

    [Fact]
    public void OnlyTheNewestVersionOfAProductIsRead()
    {
        var old = _box.Project("old");
        var cur = _box.Project("cur");
        _box.File(Options("Rider2024.3", "recentSolutions.xml"), Xml("RiderRecentProjectsManager", Entry(Slash(old), 5)));
        _box.File(Options("Rider2025.1", "recentSolutions.xml"), Xml("RiderRecentProjectsManager", Entry(Slash(cur), 5)));
        _box.File(Options("Rider2025.10", "recentSolutions.xml"), Xml("RiderRecentProjectsManager", Entry(Slash(cur), 6)));
        _box.File(Options("Rider2025.9", "recentSolutions.xml"), Xml("RiderRecentProjectsManager", Entry(Slash(old), 6)));

        // 2025.10 is newer than 2025.9: versions compare as numbers.
        Read().Select(r => r.Path).ShouldBe([cur]);
    }

    [Fact]
    public void ANewestVersionWithoutAListFallsBackToTheNewestThatHasOne()
    {
        var a = _box.Project("alpha");
        _box.File(Options("WebStorm2025.1", "recentProjects.xml"), Xml("RecentProjectsManager", Entry(Slash(a), 5)));
        Directory.CreateDirectory(_box.Under(_box.AppData, "JetBrains", "WebStorm2025.2", "options"));

        Read().ShouldHaveSingleItem().Path.ShouldBe(a);
    }

    [Fact]
    public void MissingPathsAndOtherFoldersAreLeftOut()
    {
        var a = _box.Project("alpha");
        _box.File(Options("GoLand2025.1", "recentProjects.xml"),
            Xml("RecentProjectsManager", Entry(Slash(a), 5), Entry("C:/definitely/not/here/xyz", 9)));
        Directory.CreateDirectory(_box.Under(_box.AppData, "JetBrains", "Shared"));
        Directory.CreateDirectory(_box.Under(_box.AppData, "JetBrains", "consentOptions"));
        Directory.CreateDirectory(_box.Under(_box.AppData, "JetBrains", "ReSharperPlatformVs17"));

        Read().Select(r => r.Path).ShouldBe([a]);
    }

    [Fact]
    public void TheOlderRecentPathsListIsReadInItsOrder()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        _box.File(Options("CLion2020.3", "recentProjects.xml"), $"""
            <application>
              <component name="RecentDirectoryProjectsManager">
                <option name="recentPaths">
                  <list>
                    <option value="{Slash(a)}" />
                    <option value="{Slash(b)}" />
                  </list>
                </option>
              </component>
            </application>
            """);

        var rows = Read();

        rows.Select(r => r.Path).ShouldBe([a, b]);
        rows[0].LastUsed.ShouldBeGreaterThan(rows[1].LastUsed);
    }

    [Fact]
    public void ADamagedFileIsReportedAndTheOtherProductsStillRead()
    {
        var a = _box.Project("alpha");
        _box.File(Options("Rider2025.3", "recentSolutions.xml"), "<application><component");
        _box.File(Options("GoLand2025.1", "recentProjects.xml"), Xml("RecentProjectsManager", Entry(Slash(a), 5)));

        Read().ShouldHaveSingleItem().Editor.ShouldBe("GoLand");
        _problems.ShouldHaveSingleItem().ShouldContain("recentSolutions.xml");
    }

    [Fact]
    public void WithoutJetBrainsThereAreNoRows()
    {
        Read().ShouldBeEmpty();
        _problems.ShouldBeEmpty();
    }

    [Fact]
    public void TheLauncherIsFoundInProgramFiles()
    {
        var a = _box.Project("alpha");
        _box.File(Options("Rider2025.3", "recentSolutions.xml"), Xml("RiderRecentProjectsManager", Entry(Slash(a), 5)));
        Read().Single().Launcher.ShouldBeNull();

        var exe = _box.Exe(_box.Under(_box.ProgramFiles, "JetBrains", "JetBrains Rider 2025.3", "bin", "rider64.exe"));

        Read().Single().Launcher.ShouldBe(exe);
    }

    [Fact]
    public void TheLauncherIsFoundInTheToolboxAndTheNewestBuildWins()
    {
        var a = _box.Project("alpha");
        _box.File(Options("Rider2025.3", "recentSolutions.xml"), Xml("RiderRecentProjectsManager", Entry(Slash(a), 5)));
        var oldExe = _box.Exe(_box.Under(_box.LocalAppData, "JetBrains", "Toolbox", "apps", "Rider", "ch-0", "251.1", "bin", "rider64.exe"));
        File.SetLastWriteTimeUtc(oldExe, new DateTime(2025, 1, 1));
        var newExe = _box.Exe(_box.Under(_box.LocalAppData, "JetBrains", "Toolbox", "apps", "Rider", "ch-0", "253.2", "bin", "rider64.exe"));
        File.SetLastWriteTimeUtc(newExe, new DateTime(2025, 11, 1));

        Read().Single().Launcher.ShouldBe(newExe);
    }

    [Fact]
    public void ALauncherOfAnotherProductIsNotUsed()
    {
        var a = _box.Project("alpha");
        _box.File(Options("Rider2025.3", "recentSolutions.xml"), Xml("RiderRecentProjectsManager", Entry(Slash(a), 5)));
        _box.Exe(_box.Under(_box.ProgramFiles, "JetBrains", "PyCharm 2025.1", "bin", "pycharm64.exe"));

        Read().Single().Launcher.ShouldBeNull();
    }

    [Fact]
    public void AnOutOfRangeTimestampDoesNotDropTheProduct()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        _box.File(Options("Rider2025.3", "recentSolutions.xml"), Xml("RiderRecentProjectsManager",
            Entry(Slash(a), 99_999_999_999_999_999), Entry(Slash(b), 1_700_000_000_000)));

        var rows = Read();

        rows.Select(r => r.Name).Order().ShouldBe(["alpha", "beta"]);
        rows.Single(r => r.Name == "beta").LastUsed.ShouldBe(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000));
        _problems.ShouldBeEmpty();
    }

    [Fact]
    public void TheDisplayNameIsTheRowsNameWhenThereIsOne()
    {
        var a = _box.Project("alpha");
        _box.File(Options("Rider2025.3", "recentSolutions.xml"),
            Xml("RiderRecentProjectsManager", Entry(Slash(a), 5, "displayName=\"My Nice App\"")));

        Read().Single().Name.ShouldBe("My Nice App");
    }
}
