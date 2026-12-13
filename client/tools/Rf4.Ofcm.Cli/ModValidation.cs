using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

internal sealed record ModValidation(int Manifests, int Disabled, IReadOnlyList<ModManifest> Ordered,
    IReadOnlyList<OfcmIssue> Issues)
{
    public static ModValidation Inspect(string modsDirectory, string gameVersion)
    {
        var discovery = ModDiscovery.Discover(modsDirectory);
        var disabled = ModControlFile.LoadDisabledModIds(modsDirectory);
        var manifests = discovery.Manifests.Select(m => disabled.Contains(m.Id) ? m.WithEnabled(false) : m);
        var resolution = new DependencyResolver().Resolve(manifests, gameVersion, OfcmApi.ParsedVersion);
        return new(discovery.Manifests.Count, disabled.Count, resolution.Ordered,
            discovery.Issues.Concat(resolution.Issues).ToList());
    }

    public void Print()
    {
        Console.WriteLine($"Manifests: {Manifests}");
        Console.WriteLine($"Disabled:  {Disabled}");
        Console.WriteLine($"Loadable:  {Ordered.Count}");
        foreach (var manifest in Ordered)
            Console.WriteLine($"  ORDER {manifest.Id} {manifest.Version}");
        foreach (var issue in Issues)
            Console.WriteLine($"  ISSUE {issue}");
    }
}
