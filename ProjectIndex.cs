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

    private readonly object _gate = new(); // guards _all and _readAt, held only to read or publish them
    private readonly object _build = new(); // one read of the sources at a time
    private readonly HashSet<string> _warned = [];
    private IReadOnlyList<RecentProject> _all = [];
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;
    private int _refreshing; // 1 while a background refresh is queued or running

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
    /// for the same build: the build lock lets only one read happen, so the sources are read once.
    /// </summary>
    public void Warm() => _ = All();

    private IReadOnlyList<RecentProject> All()
    {
        var (list, readAt) = Snapshot();
        if (time.GetUtcNow() - readAt < MaxAge)
            return list;

        // Reading the sources checks that each project still exists, and a slow disk can hold that for long. So once
        // a list exists, a stale one is returned at once and refreshed in the background (one read at a time). Only
        // before the first list exists is there nothing to use, and then queries wait for the one build.
        if (readAt != DateTimeOffset.MinValue)
        {
            RefreshInBackground();
            return list;
        }
        lock (_build)
            return Rebuild();
    }

    private void RefreshInBackground()
    {
        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0)
            return;
        _ = Task.Run(() =>
        {
            try
            {
                lock (_build)
                    Rebuild();
            }
            catch (Exception ex)
            {
                lock (_build)
                    WarnOnce($"Could not refresh the project list: {ex.GetType().Name}");
            }
            finally
            {
                Volatile.Write(ref _refreshing, 0);
            }
        });
    }

    private (IReadOnlyList<RecentProject> List, DateTimeOffset ReadAt) Snapshot()
    {
        lock (_gate)
            return (_all, _readAt);
    }

    /// <summary>Called holding <c>_build</c>, so one read runs at a time.</summary>
    private IReadOnlyList<RecentProject> Rebuild()
    {
        var (list, readAt) = Snapshot();
        var now = time.GetUtcNow();
        if (now - readAt < MaxAge)
            return list; // Another thread finished a read while this one waited.

        var fresh = Merge(sources.SelectMany(ReadOne));
        lock (_gate)
        {
            _all = fresh;
            _readAt = now;
        }

        return fresh;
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
