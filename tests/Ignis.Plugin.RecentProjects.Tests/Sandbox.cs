using Microsoft.Data.Sqlite;

namespace Ignis.Plugin.RecentProjects.Tests;

/// <summary>A temp folder standing in for the user's profile: no test reads the real %APPDATA% or starts a program.</summary>
public sealed class Sandbox : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "ignis-proj-" + Guid.NewGuid().ToString("N"));
    public string AppData => Path.Combine(Root, "Roaming");
    public string LocalAppData => Path.Combine(Root, "Local");
    public string ProgramFiles => Path.Combine(Root, "Program Files");
    public string UserHome => Path.Combine(Root, "Home");

    public Sandbox()
    {
        foreach (var dir in new[] { AppData, LocalAppData, ProgramFiles, UserHome })
            Directory.CreateDirectory(dir);
    }

    internal Locations Locations => new(AppData, LocalAppData, ProgramFiles, UserHome);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Root, true); } catch (IOException) { }
    }

    /// <summary>A folder that exists (a project the user still has).</summary>
    public string Project(string relative)
    {
        var path = Path.Combine(Root, "code", relative);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>A file that exists, with its folders.</summary>
    public string File(string path, string content = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    /// <summary>A program that "is installed": an empty file, never run.</summary>
    public string Exe(string path) => File(path);

    public string Under(string root, params string[] parts) => Path.Combine([root, .. parts]);

    /// <summary>A VS Code state.vscdb with the given rows of ItemTable.</summary>
    public string StateDb(string path, params (string Key, string Value)[] rows)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE ItemTable (key TEXT UNIQUE ON CONFLICT REPLACE, value BLOB)";
            create.ExecuteNonQuery();
            foreach (var (key, value) in rows)
            {
                using var insert = connection.CreateCommand();
                insert.CommandText = "INSERT INTO ItemTable (key, value) VALUES ($k, $v)";
                insert.Parameters.AddWithValue("$k", key);
                insert.Parameters.AddWithValue("$v", value);
                insert.ExecuteNonQuery();
            }
        }
        return path;
    }

    public static string FileUri(string path) => new Uri(path).AbsoluteUri;
}
