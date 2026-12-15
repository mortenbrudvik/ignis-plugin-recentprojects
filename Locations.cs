namespace Ignis.Plugin.RecentProjects;

/// <summary>The folders the editors keep their lists and programs in. Tests give their own, so no real folder is read.</summary>
internal sealed record Locations(string AppData, string LocalAppData, string ProgramFiles, string ProgramFilesX86, string UserHome)
{
    public static Locations FromEnvironment() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
}
