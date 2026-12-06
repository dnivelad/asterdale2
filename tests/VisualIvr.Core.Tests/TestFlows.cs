using System.Text.Json;
using VisualIvr.Core.Flows;

namespace VisualIvr.Core.Tests;

internal static class TestFlows
{
    /// <summary>Loads flows/demo.json from the repo, so the shipped demo is what gets tested.</summary>
    public static Flow LoadDemo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "flows", "demo.json")))
            dir = dir.Parent;
        if (dir is null)
            throw new FileNotFoundException("Could not find flows/demo.json above the test output folder.");
        return Flow.Load(Path.Combine(dir.FullName, "flows", "demo.json"));
    }

    /// <summary>Parses without validating, so validator tests can inspect bad flows.</summary>
    public static Flow Parse(string json) => JsonSerializer.Deserialize<Flow>(json, Flow.JsonOptions)!;
}
