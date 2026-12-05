namespace CSharPN.Visualizer.Services;

/// <summary>Addresses of the visualizer's JavaScript modules.</summary>
public static class ScriptModules
{
    // Changes with every build, so a browser never runs a cached module from an older build
    // against newer components (a hard reload does not always refetch imported modules).
    private static readonly string Version =
        typeof(ScriptModules).Assembly.ManifestModule.ModuleVersionId.ToString("N");

    /// <summary>The URL to import the module <paramref name="file"/> (in wwwroot) from.</summary>
    public static string Url(string file) => $"./_content/CSharPN.Visualizer/{file}?v={Version}";
}
