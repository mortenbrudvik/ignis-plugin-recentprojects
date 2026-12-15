using Ignis.Plugin.RecentProjects;

var locations = Locations.FromEnvironment();
var log = new PluginLog();
IProjectSource[] sources =
[
    .. VsCodeFlavour.All.Select(flavour => new VsCodeSource(locations, flavour)),
    new JetBrainsSource(locations),
    new VisualStudioSource(locations),
];
var plugin = new RecentProjectsPlugin(new ProjectIndex(sources, TimeProvider.System, log.Warn), log);

// The SDK type by its full name, so that a project named like it (PluginHost) still builds.
await global::Ignis.Plugins.Sdk.PluginHost.RunAsync(plugin);
