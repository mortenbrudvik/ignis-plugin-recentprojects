using Shouldly;

namespace Ignis.Plugin.RecentProjects.Tests;

public sealed class WinSqliteTests : IDisposable
{
    private readonly Sandbox _box = new();
    public void Dispose() => _box.Dispose();

    [Fact]
    public void ReadsTheValueOfAKey()
    {
        var db = _box.StateDb(_box.Under(_box.Root, "a.vscdb"), ("k1", "one"), ("history.x", "{\"entries\":[]} åäö"));

        WinSqlite.ReadItem(db, "history.x").ShouldBe("{\"entries\":[]} åäö");
        WinSqlite.ReadItem(db, "k1").ShouldBe("one");
    }

    [Fact]
    public void AMissingKeyIsNull()
    {
        var db = _box.StateDb(_box.Under(_box.Root, "a.vscdb"), ("k1", "one"));

        WinSqlite.ReadItem(db, "nope").ShouldBeNull();
    }

    [Fact]
    public void AMissingFileThrowsAndIsNotCreated()
    {
        var path = _box.Under(_box.Root, "none.vscdb");

        Should.Throw<IOException>(() => WinSqlite.ReadItem(path, "k"));
        File.Exists(path).ShouldBeFalse();
    }

    [Fact]
    public void ACorruptFileThrows()
    {
        var path = _box.File(_box.Under(_box.Root, "bad.vscdb"), new string('x', 5000));

        Should.Throw<IOException>(() => WinSqlite.ReadItem(path, "k"));
    }

    [Fact]
    public void ADatabaseKeptOpenForWritingByAnotherConnectionCanBeRead()
    {
        var db = _box.StateDb(_box.Under(_box.Root, "a.vscdb"), ("k", "v"));
        using var writer = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={db};Pooling=False");
        writer.Open();

        WinSqlite.ReadItem(db, "k").ShouldBe("v");
    }
}
