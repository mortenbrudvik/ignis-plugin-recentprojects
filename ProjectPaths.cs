namespace Ignis.Plugin.RecentProjects;

/// <summary>Turns what an editor wrote into a path, and decides which are shown.</summary>
internal static class ProjectPaths
{
    /// <summary>
    /// The local path of a <c>file:</c> URI or of a plain Windows path; null for anything else (remote, WSL, virtual
    /// file systems, text that is no path). The path is full, with a capital drive letter.
    /// </summary>
    public static string? FromUriOrPath(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (!text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return FromPath(text);
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || !uri.IsFile)
            return null;

        // The drive's colon may be written %3A, which Uri.LocalPath does not turn back into a drive.
        var path = Uri.UnescapeDataString(uri.AbsolutePath).Replace('/', '\\').TrimStart('\\');
        return FromPath(uri.Host.Length > 0 ? @"\\" + uri.Host + "\\" + path : path);
    }

    /// <summary>A plain path (JetBrains and Visual Studio write those, JetBrains with forward slashes).</summary>
    public static string? FromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            return Path.IsPathFullyQualified(path) ? Normalize(path) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        if (full.Length > root.Length)
            full = full.TrimEnd('\\', '/');
        if (full.Length >= 2 && full[1] == ':' && char.IsLower(full[0]))
            full = char.ToUpperInvariant(full[0]) + full[1..];
        return full;
    }

    /// <summary>Two paths with the same key are the same place (Windows paths do not differ by case).</summary>
    public static string Key(string path) => path.ToUpperInvariant();

    public static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);

    /// <summary>The folder's name, or the file's name (without its extension when <paramref name="dropExtension"/>).</summary>
    public static string NameOf(string path, bool dropExtension = false)
    {
        var name = dropExtension ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path);
        return name.Length > 0 ? name : path;
    }

    /// <summary>The first of these programs that exists, or null.</summary>
    public static string? FirstExisting(params string[] candidates) => candidates.FirstOrDefault(File.Exists);
}
