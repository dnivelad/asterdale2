namespace VisualIvr.Server;

/// <summary>Resolves config paths against the repository root (the folder holding VisualIvr.slnx), wherever the app is started from.</summary>
public static class RepoPaths
{
    private static readonly Lazy<string> Root = new(() =>
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "VisualIvr.slnx")))
                    return dir.FullName;
        }
        return Directory.GetCurrentDirectory();
    });

    public static string Resolve(string path) => Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(Root.Value, path));
}
