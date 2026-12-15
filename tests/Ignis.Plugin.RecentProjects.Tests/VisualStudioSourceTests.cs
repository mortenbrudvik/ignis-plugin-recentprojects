using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public sealed class VisualStudioSourceTests : IDisposable
{
    private readonly Sandbox _box = new();
    private readonly List<string> _problems = [];
    public void Dispose() => _box.Dispose();

    private string Settings(string instance) =>
        _box.Under(_box.LocalAppData, "Microsoft", "VisualStudio", instance, "ApplicationPrivateSettings.xml");

    /// <summary>The element as Visual Studio writes it: the JSON list is the text of a value, escaped as XML.</summary>
    private static string SettingsXml(params (string Path, string Accessed)[] items)
    {
        var json = "[" + string.Join(",", items.Select(i =>
        {
            var p = i.Path.Replace("\\", "\\\\");
            return $"{{\"Key\":\"{p}\",\"Value\":{{\"LocalProperties\":{{\"FullPath\":\"{p}\",\"Type\":0,\"SourceControl\":null}},"
                + $"\"Remote\":null,\"IsFavorite\":false,\"LastAccessed\":\"{i.Accessed}\",\"IsLocal\":true,\"HasRemote\":false,\"IsSourceControlled\":false}}}}";
        })) + "]";
        var escaped = json.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <content>
              <indexing />
              <collection name="Other.Thing"><value name="value">[1,2]</value></collection>
              <collection name="CodeContainers.Offline"><value name="value">{escaped}</value><value name="machineLocal">False</value></collection>
            </content>
            """;
    }

    private IReadOnlyList<RecentProject> Read() =>
        new VisualStudioSource(_box.Locations).Read((what, ex) => _problems.Add(what));

    [Fact]
    public void SolutionsAreListedNewestAccessedFirst()
    {
        var a = _box.File(_box.Under(_box.Root, "code", "a", "a.sln"));
        var b = _box.File(_box.Under(_box.Root, "code", "b", "b.sln"));
        _box.File(Settings("17.0_1ace5537"), SettingsXml((a, "2024-03-21T21:07:29.0083744+00:00"), (b, "2024-05-30T11:00:39.4841154+00:00")));

        var rows = Read();

        rows.Select(r => r.Name).ShouldBe(["b", "a"]);
        rows.Select(r => r.Path).ShouldBe([b, a]);
        rows.ShouldAllBe(r => r.Editor == "Visual Studio" && r.Launcher == null);
        rows[0].LastUsed.ShouldBe(new DateTimeOffset(2024, 5, 30, 11, 0, 39, TimeSpan.Zero).AddTicks(4841154));
    }

    [Fact]
    public void FoldersAndMissingPathsAreHandled()
    {
        var folder = _box.Project("webapp");
        _box.File(Settings("17.0_1ace5537"), SettingsXml(
            (folder, "2024-05-30T11:00:39+00:00"), (@"C:\not\here\x.sln", "2025-05-30T11:00:39+00:00")));

        Read().ShouldHaveSingleItem().Name.ShouldBe("webapp");
    }

    [Fact]
    public void SeveralInstancesAreMergedAndAPathIsListedOnceWithItsNewestTime()
    {
        var a = _box.File(_box.Under(_box.Root, "code", "a", "a.sln"));
        var b = _box.File(_box.Under(_box.Root, "code", "b", "b.sln"));
        _box.File(Settings("16.0_aaaa1111"), SettingsXml((a, "2023-01-01T00:00:00+00:00")));
        _box.File(Settings("17.0_bbbb2222"), SettingsXml((a, "2024-01-01T00:00:00+00:00"), (b, "2023-06-01T00:00:00+00:00")));
        // An experimental instance is somebody's test bed, not their daily Visual Studio.
        _box.File(Settings("17.0_bbbb2222Exp"), SettingsXml((_box.File(_box.Under(_box.Root, "code", "c", "c.sln")), "2025-01-01T00:00:00+00:00")));

        var rows = Read();

        rows.Select(r => r.Name).ShouldBe(["a", "b"]);
        rows[0].LastUsed.Year.ShouldBe(2024);
    }

    [Fact]
    public void WithoutVisualStudioThereAreNoRows()
    {
        Read().ShouldBeEmpty();
        _problems.ShouldBeEmpty();
    }

    [Fact]
    public void ASettingsFileWithoutTheListGivesNoRowsAndNoProblem()
    {
        _box.File(Settings("17.0_1ace5537"), "<content><collection name=\"x\"><value name=\"value\">1</value></collection></content>");

        Read().ShouldBeEmpty();
        _problems.ShouldBeEmpty();
    }

    [Fact]
    public void ADamagedFileIsReportedAndTheOtherInstanceStillRead()
    {
        var a = _box.File(_box.Under(_box.Root, "code", "a", "a.sln"));
        _box.File(Settings("16.0_aaaa1111"), "<content><collection");
        _box.File(Settings("17.0_bbbb2222"), SettingsXml((a, "2024-01-01T00:00:00+00:00")));

        Read().ShouldHaveSingleItem().Name.ShouldBe("a");
        _problems.ShouldHaveSingleItem().ShouldContain("16.0_aaaa1111");
    }

    [Fact]
    public void ListedJsonThatIsBrokenIsReported()
    {
        _box.File(Settings("17.0_1ace5537"),
            "<content><collection name=\"CodeContainers.Offline\"><value name=\"value\">[{broken</value></collection></content>");

        Read().ShouldBeEmpty();
        _problems.ShouldHaveSingleItem();
    }

    [Fact]
    public void TheNewestInstalledDevenvIsTheLauncher()
    {
        var a = _box.File(_box.Under(_box.Root, "code", "a", "a.sln"));
        _box.File(Settings("17.0_1ace5537"), SettingsXml((a, "2024-03-21T21:07:29+00:00")));
        Read().Single().Launcher.ShouldBeNull();

        var oldExe = _box.Exe(_box.Under(_box.ProgramFiles, "Microsoft Visual Studio", "2019", "Community", "Common7", "IDE", "devenv.exe"));
        File.SetLastWriteTimeUtc(oldExe, new DateTime(2022, 1, 1));
        var exe = _box.Exe(_box.Under(_box.ProgramFiles, "Microsoft Visual Studio", "2022", "Professional", "Common7", "IDE", "devenv.exe"));
        File.SetLastWriteTimeUtc(exe, new DateTime(2024, 1, 1));

        Read().Single().Launcher.ShouldBe(exe);
    }

    [Fact]
    public void VisualStudio2019InProgramFilesX86IsFound()
    {
        var a = _box.File(_box.Under(_box.Root, "code", "a", "a.sln"));
        _box.File(Settings("16.0_1ace5537"), SettingsXml((a, "2024-03-21T21:07:29+00:00")));
        var exe = _box.Exe(_box.Under(_box.ProgramFilesX86, "Microsoft Visual Studio", "2019", "Community", "Common7", "IDE", "devenv.exe"));

        Read().Single().Launcher.ShouldBe(exe);
    }

    [Fact]
    public void TheNewestDevenvOfBothProgramFilesFoldersIsTheLauncher()
    {
        var a = _box.File(_box.Under(_box.Root, "code", "a", "a.sln"));
        _box.File(Settings("17.0_1ace5537"), SettingsXml((a, "2024-03-21T21:07:29+00:00")));
        var old = _box.Exe(_box.Under(_box.ProgramFilesX86, "Microsoft Visual Studio", "2019", "Community", "Common7", "IDE", "devenv.exe"));
        File.SetLastWriteTimeUtc(old, new DateTime(2022, 1, 1));
        var exe = _box.Exe(_box.Under(_box.ProgramFiles, "Microsoft Visual Studio", "2022", "Community", "Common7", "IDE", "devenv.exe"));
        File.SetLastWriteTimeUtc(exe, new DateTime(2024, 1, 1));

        Read().Single().Launcher.ShouldBe(exe);
    }
}