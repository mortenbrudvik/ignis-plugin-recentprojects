using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public sealed class VsCodeSourceTests : IDisposable
{
    private readonly Sandbox _box = new();
    public void Dispose() => _box.Dispose();

    private string StateDbPath(string appDir = "Code") =>
        _box.Under(_box.AppData, appDir, "User", "globalStorage", "state.vscdb");

    private string Json(params string[] entries) => "{\"entries\":[" + string.Join(",", entries) + "]}";

    private static string Folder(string path) => $"{{\"folderUri\":\"{Sandbox.FileUri(path)}\"}}";

    private IReadOnlyList<RecentProject> Read(VsCodeFlavour? flavour = null) =>
        new VsCodeSource(_box.Locations, flavour ?? VsCodeFlavour.Code).Read((what, ex) => _problems.Add(what + ": " + ex.GetType().Name));

    private readonly List<string> _problems = [];

    [Fact]
    public void FoldersAreListedNewestFirstWithTheEditorAndTheirNames()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(Folder(a), Folder(b))));

        var rows = Read();

        rows.Select(r => r.Name).ShouldBe(["alpha", "beta"]);
        rows.Select(r => r.Path).ShouldBe([a, b]);
        rows.ShouldAllBe(r => r.Editor == "VS Code");
        rows[0].LastUsed.ShouldBeGreaterThan(rows[1].LastUsed);
    }

    [Fact]
    public void AnEncodedDriveLetterUriBecomesAWindowsPath()
    {
        var a = _box.Project("alpha");
        // VS Code writes the colon of the drive as %3A, the drive letter in lower case and spaces as %20.
        var uri = "file:///" + char.ToLowerInvariant(a[0]) + "%3A" + a[2..].Replace('\\', '/').Replace(" ", "%20");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json($"{{\"folderUri\":\"{uri}\"}}")));

        Read().Select(r => r.Path).ShouldBe([a]);
    }

    [Fact]
    public void WorkspaceFilesAreListedWithTheirNameAndPlainFilesAreNot()
    {
        var ws = _box.File(_box.Under(_box.Root, "code", "mine.code-workspace"), "{}");
        var file = _box.File(_box.Under(_box.Root, "code", "notes.md"), "x");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(
            $"{{\"workspace\":{{\"id\":\"abc\",\"configPath\":\"{Sandbox.FileUri(ws)}\"}}}}",
            $"{{\"fileUri\":\"{Sandbox.FileUri(file)}\"}}")));

        var rows = Read();

        rows.Select(r => r.Name).ShouldBe(["mine"]);
        rows.Select(r => r.Path).ShouldBe([ws]);
    }

    [Fact]
    public void RemoteAndMissingEntriesAreLeftOut()
    {
        var a = _box.Project("alpha");
        var gone = _box.Under(_box.Root, "code", "gone");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(
            "{\"folderUri\":\"vscode-remote://ssh-remote%2Bbox/home/me/x\"}",
            "{\"folderUri\":\"vscode-vfs://github/o/r\"}",
            "{\"folderUri\":\"vscode-remote://wsl%2BUbuntu/home/me/y\",\"remoteAuthority\":\"wsl+Ubuntu\"}",
            Folder(gone),
            "{\"folderUri\":\"not a uri\"}",
            "{\"label\":\"nothing useful\"}",
            Folder(a))));

        Read().Select(r => r.Path).ShouldBe([a]);
    }

    [Fact]
    public void ThePathIsListedOnceEvenWhenTheListHasItTwice()
    {
        var a = _box.Project("alpha");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(Folder(a), Folder(a.ToUpperInvariant()))));

        Read().Count.ShouldBe(1);
    }

    [Fact]
    public void WithoutTheEditorThereAreNoRows()
    {
        Read().ShouldBeEmpty();
    }

    [Fact]
    public void ADatabaseWithoutTheKeyFallsBackToStorageJson()
    {
        var a = _box.Project("alpha");
        _box.StateDb(StateDbPath(), ("other", "x"));
        _box.File(_box.Under(_box.AppData, "Code", "User", "globalStorage", "storage.json"),
            "{\"openedPathsList\":{\"workspaces3\":[\"" + Sandbox.FileUri(a) + "\"],\"files3\":[]}}");

        Read().Select(r => r.Path).ShouldBe([a]);
    }

    [Fact]
    public void StorageJsonOfOlderVersionsIsReadWhenThereIsNoDatabase()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        _box.File(_box.Under(_box.AppData, "Code", "User", "globalStorage", "storage.json"),
            "{\"openedPathsList\":{\"workspaces3\":[\"" + a.Replace("\\", "\\\\") + "\"],"
            + "\"entries\":[{\"folderUri\":\"" + Sandbox.FileUri(b) + "\"}]}}");

        Read().Select(r => r.Path).Order().ShouldBe(new[] { a, b }.Order());
    }

    [Fact]
    public void ACorruptDatabaseIsReportedAndGivesNoRows()
    {
        _box.File(StateDbPath(), new string('x', 5000));

        Read().ShouldBeEmpty();
        _problems.ShouldBe(["VS Code's recent list: IOException"]);
    }

    [Fact]
    public void AnEntryListThatIsNotJsonIsReportedToo()
    {
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", "{not json"));

        Read().ShouldBeEmpty();
        _problems.ShouldHaveSingleItem().ShouldStartWith("VS Code's recent list: Json");
    }

    [Fact]
    public void InsidersAndCursorKeepTheirOwnFolders()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        _box.StateDb(StateDbPath("Code - Insiders"), ("history.recentlyOpenedPathsList", Json(Folder(a))));
        _box.StateDb(StateDbPath("Cursor"), ("history.recentlyOpenedPathsList", Json(Folder(b))));

        var insiders = Read(VsCodeFlavour.Insiders);
        var cursor = Read(VsCodeFlavour.Cursor);

        insiders.ShouldHaveSingleItem().Editor.ShouldBe("VS Code Insiders");
        cursor.ShouldHaveSingleItem().Editor.ShouldBe("Cursor");
        Read().ShouldBeEmpty();
    }

    [Fact]
    public void TheLauncherIsTheInstalledExeOrNull()
    {
        var a = _box.Project("alpha");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(Folder(a))));
        Read().Single().Launcher.ShouldBeNull();

        var exe = _box.Exe(_box.Under(_box.LocalAppData, "Programs", "Microsoft VS Code", "Code.exe"));
        Read().Single().Launcher.ShouldBe(exe);
    }

    [Fact]
    public void ASystemWideInstallIsFoundToo()
    {
        var a = _box.Project("alpha");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(Folder(a))));
        var exe = _box.Exe(_box.Under(_box.ProgramFiles, "Microsoft VS Code", "Code.exe"));

        Read().Single().Launcher.ShouldBe(exe);
    }

    [Fact]
    public void EachFolderGetsTheTimeOfItsWorkspaceStorage()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(Folder(a), Folder(b))));
        var tA = new DateTime(2025, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var tB = new DateTime(2025, 6, 1, 10, 0, 0, DateTimeKind.Utc);
        _box.WorkspaceStorage("Code", "h1", "folder", a, tA);
        _box.WorkspaceStorage("Code", "h2", "folder", b, tB);

        var rows = Read();

        // The list's order says alpha is newer, but the folders' own times say beta was used later: the times win.
        rows.Select(r => r.Name).ShouldBe(["beta", "alpha"]);
        rows[0].LastUsed.UtcDateTime.ShouldBe(tB);
        rows[1].LastUsed.UtcDateTime.ShouldBe(tA);
    }

    [Fact]
    public void AWorkspaceFilesTimeComesFromItsWorkspaceKeyAndAMissingStateFallsBackToTheFolder()
    {
        var ws = _box.File(_box.Under(_box.Root, "code", "mine.code-workspace"), "{}");
        var a = _box.Project("alpha");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(
            $"{{\"workspace\":{{\"id\":\"abc\",\"configPath\":\"{Sandbox.FileUri(ws)}\"}}}}", Folder(a))));
        var t = new DateTime(2025, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        _box.WorkspaceStorage("Code", "h1", "workspace", ws, t);
        _box.WorkspaceStorage("Code", "h2", "folder", a, null);
        var folderTime = new DateTime(2025, 2, 1, 10, 0, 0, DateTimeKind.Utc);
        Directory.SetLastWriteTimeUtc(_box.Under(_box.AppData, "Code", "User", "workspaceStorage", "h2"), folderTime);

        var rows = Read();

        rows.Single(r => r.Name == "mine").LastUsed.UtcDateTime.ShouldBe(t);
        rows.Single(r => r.Name == "alpha").LastUsed.UtcDateTime.ShouldBe(folderTime);
    }

    [Fact]
    public void FoldersWithoutAMatchAreOlderThanEveryMatchedOne()
    {
        var a = _box.Project("alpha");
        var b = _box.Project("beta");
        var c = _box.Project("gamma");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(Folder(a), Folder(b), Folder(c))));
        var t = new DateTime(2020, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        _box.WorkspaceStorage("Code", "h", "folder", c, t);

        var rows = Read();

        rows.Select(r => r.Name).ShouldBe(["gamma", "alpha", "beta"]);
        rows[1].LastUsed.ShouldBeLessThan(rows[0].LastUsed);
        rows[2].LastUsed.ShouldBeLessThan(rows[1].LastUsed);
    }

    [Fact]
    public void InsidersUsesItsOwnWorkspaceStorage()
    {
        var a = _box.Project("alpha");
        _box.StateDb(StateDbPath("Code - Insiders"), ("history.recentlyOpenedPathsList", Json(Folder(a))));
        var t = new DateTime(2025, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        _box.WorkspaceStorage("Code - Insiders", "h", "folder", a, t);

        Read(VsCodeFlavour.Insiders).Single().LastUsed.UtcDateTime.ShouldBe(t);
    }

    [Fact]
    public void NetworkWslAndOtherSharePathsAreNeverListedOrChecked()
    {
        var a = _box.Project("alpha");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(
            "{\"folderUri\":\"file://wsl%24/Ubuntu/home/me\"}",
            "{\"folderUri\":\"file://wsl.localhost/Ubuntu/home/me\"}",
            "{\"folderUri\":\"file://server/share/x\"}",
            "{\"folderUri\":\"file:////server/share/x\"}",
            Folder(a))));

        Read().Select(r => r.Path).ShouldBe([a]);
    }

    [Fact]
    public void OnlyWorkspaceFilesAreKeptOfTheSingleFiles()
    {
        var ws = _box.File(_box.Under(_box.Root, "code", "mine.code-workspace"), "{}");
        var file = _box.File(_box.Under(_box.Root, "code", "notes.md"), "x");
        _box.StateDb(StateDbPath(), ("history.recentlyOpenedPathsList", Json(
            $"{{\"fileUri\":\"{Sandbox.FileUri(file)}\"}}", $"{{\"fileUri\":\"{Sandbox.FileUri(ws)}\"}}")));

        Read().Select(r => r.Path).ShouldBe([ws]);
    }
}
