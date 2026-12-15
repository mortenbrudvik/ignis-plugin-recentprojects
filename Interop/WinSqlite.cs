using System.Runtime.InteropServices;

namespace Ignis.Plugin.RecentProjects;

/// <summary>
/// Reads one value of an editor's SQLite file (VS Code's <c>state.vscdb</c>) through <c>winsqlite3.dll</c>, the SQLite
/// that ships with Windows 10 and 11. No package and no native library travels with the plugin, and the file is only
/// ever opened read-only (never created, never written, never repaired).
/// </summary>
internal static partial class WinSqlite
{
    private const int Ok = 0;
    private const int Row = 100;
    private const int OpenReadOnly = 0x1;
    private const int BusyTimeoutMs = 500;

    /// <summary>
    /// The text of <c>ItemTable.value</c> for <paramref name="key"/>, or null when there is no such row.
    /// Throws <see cref="IOException"/> when the file is missing, locked for too long or not a database.
    /// </summary>
    public static string? ReadItem(string path, string key)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("The database does not exist.", path);

        var rc = Open(path, out var db, OpenReadOnly, 0);
        try
        {
            if (rc != Ok)
                throw Failure("open", rc, db);
            _ = BusyTimeout(db, BusyTimeoutMs);

            rc = Prepare(db, "SELECT value FROM ItemTable WHERE key = ?1 LIMIT 1", -1, out var stmt, 0);
            if (rc != Ok)
                throw Failure("read", rc, db);
            try
            {
                rc = BindText(stmt, 1, key, -1, -1 /* SQLITE_TRANSIENT */);
                if (rc != Ok)
                    throw Failure("read", rc, db);
                rc = Step(stmt);
                if (rc != Row)
                {
                    if (rc == 101 /* SQLITE_DONE */)
                        return null;
                    throw Failure("read", rc, db);
                }

                var text = ColumnText(stmt, 0);
                if (text == 0)
                    return null;
                return Marshal.PtrToStringUTF8(text, ColumnBytes(stmt, 0));
            }
            finally
            {
                _ = Finalize(stmt);
            }
        }
        finally
        {
            if (db != 0)
                _ = Close(db);
        }
    }

    private static IOException Failure(string what, int code, nint db)
    {
        // Only SQLite's own message and code: nothing of the file's content.
        var message = db == 0 ? "no memory" : Marshal.PtrToStringUTF8(ErrMsg(db)) ?? "unknown";
        return new IOException($"SQLite could not {what} the database (code {code}: {message}).");
    }

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_open_v2", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Open(string filename, out nint db, int flags, nint vfs);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_close_v2")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Close(nint db);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_busy_timeout")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int BusyTimeout(nint db, int ms);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_errmsg")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ErrMsg(nint db);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_prepare_v2", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Prepare(nint db, string sql, int length, out nint stmt, nint tail);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_bind_text", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int BindText(nint stmt, int index, string value, int length, nint destructor);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_step")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Step(nint stmt);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_column_text")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint ColumnText(nint stmt, int column);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_column_bytes")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ColumnBytes(nint stmt, int column);

    [LibraryImport("winsqlite3", EntryPoint = "sqlite3_finalize")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int Finalize(nint stmt);
}
