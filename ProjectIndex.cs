namespace Ignis.Plugin.RecentProjects;

/// <summary>
/// All the editors' recent projects, read when asked and kept for 30 seconds so typing in Ignis does not read the files
/// again at every key. A source that cannot be read is skipped and logged once; the others still answer.
/// </summary>
internal sealed class ProjectIndex(IReadOnlyList<IProjectSource> sources, TimeProvider time, Action<string> warn)
{
    internal const int EmptySearchRows = 20;
    internal const int SearchRows = 50;
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly HashSet<string> _warned = [];
    private IReadOnlyList<RecentProject> _all = [];
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    /// <summary>The projects whose name or path holds every word of <paramref name="text"/> (any case), newest first.</summary>
    public IReadOnlyList<RecentProject> Search(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var all = All();
        var matching = words.Length == 0
            ? all
            : all.Where(p => words.All(w =>
                p.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || p.Path.Contains(w, StringComparison.OrdinalIgnoreCase)));
        return matching.Take(words.Length == 0 ? EmptySearchRows : SearchRows).ToList();
    }

    /// <summary>
    /// Builds the list now (blocking), so the first search finds it ready. A search that comes while this runs waits
    /// for the same build: the lock lets only one read happen, so the sources are read once.
    /// </summary>
    public void Warm() => _ = All();

    private IReadOnlyList<RecentProject> All()
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (now - _readAt >= MaxAge)
            {
                _all = Merge(sources.SelectMany(ReadOne));
                _readAt = now;
            }

            return _all;
        }
    }

    private IEnumerable<RecentProject> ReadOne(IProjectSource source)
    {
        try
        {
            return source.Read((what, ex) => WarnOnce($"Skipped {what}: {ex.GetType().Name}"));
        }
        catch (Exception ex)
        {
            // Only the type: a message may hold a path.
            WarnOnce($"Skipped {source.Name}: {ex.GetType().Name}");
            return [];
        }
    }

    private void WarnOnce(string message)
    {
        if (_warned.Add(message))
            warn(message);
    }

    /// <summary>One row per editor and place (the newest time wins), newest first.</summary>
    private static List<RecentProject> Merge(IEnumerable<RecentProject> projects)
    {
        var byKey = new Dictionary<(string, string), RecentProject>();
        foreach (var project in projects)
        {
            var key = (project.Editor, ProjectPaths.Key(project.Path));
            if (!byKey.TryGetValue(key, out var known) || known.LastUsed < project.LastUsed)
                byKey[key] = project;
        }

        return byKey.Values.OrderByDescending(p => p.LastUsed).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
