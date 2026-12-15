namespace Ignis.Plugin.RecentProjects;

/// <summary>One folder, solution or workspace an editor lists as recent.</summary>
/// <param name="Editor">The editor's name as shown to the user, such as "VS Code" or "Rider".</param>
/// <param name="Name">The folder or solution name.</param>
/// <param name="Path">A local path that exists.</param>
/// <param name="LastUsed">When the editor last had it open (see each source for what it can tell).</param>
/// <param name="Launcher">The editor's program, when it was found; null means the path is opened with Windows' own choice.</param>
internal sealed record RecentProject(string Editor, string Name, string Path, DateTimeOffset LastUsed, string? Launcher);

/// <summary>Where recent projects come from: one editor family, read from its own files.</summary>
internal interface IProjectSource
{
    /// <summary>For the log.</summary>
    string Name { get; }

    /// <summary>
    /// The editor's recent projects that still exist on this PC. An editor that is not installed gives none. A file that
    /// is damaged or locked throws <see cref="IOException"/> (or <see cref="System.Text.Json.JsonException"/> or
    /// <see cref="System.Xml.XmlException"/>), which the caller logs and skips.
    /// </summary>
    IReadOnlyList<RecentProject> Read();
}
