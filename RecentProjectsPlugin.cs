using System.Runtime.CompilerServices;
using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.RecentProjects;

/// <summary>Where the plugin's warnings go: the logger exists only once Ignis has started the plugin.</summary>
internal sealed class PluginLog
{
    public IPluginLogger? Logger { get; set; }

    public void Warn(string message) => Logger?.Warn(message);
}

/// <summary>
/// Recent Projects: <c>proj</c> lists the folders and solutions your editors opened lately, newest first, and
/// <c>proj words</c> narrows the list. Every action is one Ignis does itself (start the editor, open a folder, copy the
/// path), so the plugin answers only searches.
/// </summary>
internal sealed class RecentProjectsPlugin(ProjectIndex index, PluginLog? log = null) : IQueryHandler, IPluginStartup
{
    public Task StartAsync(PluginContext context, CancellationToken ct)
    {
        if (log is not null)
            log.Logger = context.Logger;
        StartWarmUp();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Builds the index in the background as the plugin starts, so the first <c>proj</c> is answered within Ignis's
    /// first-answer window. Start-up does not wait for it.
    /// </summary>
    internal void StartWarmUp() => _ = Task.Run(() =>
    {
        try
        {
            index.Warm();
        }
        catch (Exception ex)
        {
            log?.Warn("The first read of the recent lists failed: " + ex.GetType().Name);
        }
    });

    public async IAsyncEnumerable<PluginResult> QueryAsync(
        PluginQuery query, [EnumeratorCancellation] CancellationToken ct)
    {
        // The files are read here, on a pool thread, never on the one that answers Ignis.
        var projects = await Task.Run(() => index.Search(query.Text), ct).ConfigureAwait(false);

        if (projects.Count == 0)
        {
            if (string.IsNullOrWhiteSpace(query.Text))
            {
                yield return new PluginResult("empty", "No recent projects found")
                {
                    Subtitle = "Open a folder in VS Code, Visual Studio or a JetBrains IDE first",
                };
            }

            yield break;
        }

        for (var i = 0; i < projects.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var project = projects[i];
            yield return new PluginResult(project.Editor + "|" + project.Path, project.Name)
            {
                Subtitle = $"{project.Editor} · {project.Path}",
                // Ignis ranks results by score (0 to 100): this keeps the newest first.
                Score = Math.Max(0, 100 - i),
                Actions = ActionsOf(project),
            };
        }
    }

    internal static IReadOnlyList<PluginAction> ActionsOf(RecentProject project)
    {
        var path = project.Path;
        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path;
        var explorer = PluginAction.Open(folder, "Show in Explorer") with { Shortcut = "Alt+O" };
        var copy = PluginAction.Copy(path, "Copy path") with { Shortcut = "Alt+C" };

        if (project.Launcher is { } exe)
        {
            return
            [
                PluginAction.Launch(exe, [path], "Open in " + project.Editor) with { IsDefault = true },
                explorer,
                copy,
            ];
        }

        // Without devenv.exe a solution opens with the program Windows has chosen for it (not named: it may be another
        // program). Anything else without a program we found is shown in Explorer: another editor must not be given a
        // file only Visual Studio understands.
        if (project.Editor == VisualStudioSource.Editor && File.Exists(path))
            return [PluginAction.Open(path, "Open solution") with { IsDefault = true }, explorer, copy];

        return [PluginAction.Open(folder, "Open folder") with { IsDefault = true, Shortcut = "Alt+O" }, copy];
    }
}
