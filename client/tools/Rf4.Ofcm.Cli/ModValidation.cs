using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

internal sealed record ModValidation(int Manifests, int Disabled, IReadOnlyList<ModManifest> Ordered,
    IReadOnlyList<OfcmIssue> Issues, IReadOnlyList<PlannedItem> Items, IReadOnlyList<PlannedFish> Fish,
    IReadOnlyList<PlannedBundle> Bundles, IReadOnlyList<GearModelRoute> GearModels, IReadOnlyList<PlannedMap> Maps, IReadOnlyList<PlannedWater> Waters,
    ContentIndex DeclaredContent, IReadOnlyDictionary<string, OfcmRuntimeRequirements> Runtime)
{
    public static ModValidation Inspect(string modsDirectory, string gameVersion)
    {
        var discovery = ModDiscovery.Discover(modsDirectory);
        var disabled = ModControlFile.LoadDisabledModIds(modsDirectory);
        var manifests = discovery.Manifests.Select(m => disabled.Contains(m.Id) ? m.WithEnabled(false) : m);
        var resolution = ContentPreflight.Inspect(
            new DependencyResolver().Resolve(manifests, gameVersion, OfcmApi.ParsedVersion));
        return new(discovery.Manifests.Count, disabled.Count, resolution.Ordered,
            discovery.Issues.Concat(resolution.Issues).ToList(), resolution.Items, resolution.Fish, resolution.Bundles,
            resolution.GearModels, resolution.Maps, resolution.Waters, resolution.DeclaredContent, resolution.Runtime);
    }

    private static object DescribeEnvironment(MapEnvironment env) => new {
        weatherTemplate = env.WeatherTemplate, oceanRenderer = env.OceanRenderer, waterRects = env.WaterRects,
        fog = env.Fog, fogDensity = env.FogDensity, ambientIntensity = env.AmbientIntensity,
        reflectionIntensity = env.ReflectionIntensity
    };

    public void Print(bool json = false)
    {
        if (json)
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                schema = 1, ok = Issues.Count == 0, manifests = Manifests, disabled = Disabled,
                order = Ordered.Select(mod => mod.Id),
                runtime = new
                {
                    apiVersion = OfcmApi.CurrentVersion,
                    client = RuntimeFeatures.Client,
                    server = RuntimeFeatures.Server,
                    requirements = Ordered.Select(mod => new
                    {
                        modId = mod.Id, apiVersion = mod.ApiVersion,
                        client = Runtime[mod.Id].Client, server = Runtime[mod.Id].Server
                    })
                },
                contentProviders = Ordered.Where(mod => mod.Client?.ContentProvider != null)
                    .Select(mod => new { modId = mod.Id, providerModId = mod.Client!.ContentProvider }),
                declaredContent = DeclaredContent.All.Select(row =>
                    new { modId = row.OwnerModId, contentId = row.Id, kind = row.Kind, runtimeId = row.RuntimeId }),
                nativeFiles = Ordered.SelectMany(mod => (mod.Native?.Files ?? Array.Empty<NativeClientFile>())
                    .Select(f => new { modId = mod.Id, path = f.Path.Replace('\\', '/'), mode = f.Mode,
                        merge = f.Merge, baseSha256 = f.BaseSha256 })).OrderBy(f => f.path, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(f => f.modId, StringComparer.Ordinal),
                bundles = Bundles.GroupBy(b => (b.ModId, b.File, b.Sha256, b.UnityVersion))
                    .Select(g => new { modId = g.Key.ModId, file = g.Key.File, sha256 = g.Key.Sha256,
                        unityVersion = g.Key.UnityVersion, declarations = g.Count(),
                        bundleNames = g.Select(b => b.BundleName).OfType<string>().Distinct(),
                        cabNames = g.SelectMany(b => b.CabNames).Distinct() }),
                gameBundles = Bundles.Where(b => b.GameBundle != null)
                    .GroupBy(b => b.GameBundle!).OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new { name = g.Key, path = GameBaseline.BundlePath(g.Key),
                        mods = g.Select(b => b.ModId).Distinct().OrderBy(id => id, StringComparer.Ordinal) }),
                waters = Waters,
                maps = Maps.Select(row => new { modId = row.ModId, contentId = row.Map.Id,
                    mapKey = row.Map.MapKey, sceneName = row.Map.SceneName, sceneAssetPath = row.Map.SceneAssetPath,
                    assetBundleFile = row.Map.AssetBundleFile, serverLocationKey = row.Map.ServerLocationKey,
                    serverTravel = MapRoutes.UsesServerTravel(row.Map), travelKey = MapRoutes.TravelKey(row.Map),
                    environment = DescribeEnvironment(MapEnvironment.ForMap(row.Map)),
                    mapViews = new { previewAssetId = MapViews.ForMap(row.Map).PreviewAssetId,
                        minimapAssetId = MapViews.ForMap(row.Map).MinimapAssetId, maskAssetId = MapViews.ForMap(row.Map).MaskAssetId },
                    sceneMedia = MapSceneMedia.ForMap(row.Map).Select(m => new {
                        id = m.Id, assetId = m.AssetId, anchorPath = m.AnchorPath, target = m.Target,
                        playOnEnter = m.PlayOnEnter, loop = m.Loop }),
                    sceneObjects = MapSceneObject.ForMap(row.Map).Select(obj =>
                        new { id = obj.Id, assetId = obj.AssetId, anchorPath = obj.AnchorPath }),
                    places = MapPlace.List(row.Map).Select(p =>
                        new { poiId = p.Id, kind = p.Kind, title = p.Title, spot = p.Spot, shopId = p.ShopId }),
                    spotSpawns = MapRoutes.SpotSpawns(row.Map).OrderBy(pair => pair.Key)
                        .Select(pair => new { spot = pair.Key, poiId = pair.Value.PoiId }),
                    thumbnailAssetId = row.Map.ThumbnailAssetId, dependencies = row.Map.Dependencies,
                    roster = row.Map.FishRoster.Select(f =>
                        new { fishKey = f.FishKey, providerModId = f.ProviderModId, weight = f.Weight }),
                    pointsOfInterest = row.Map.PointsOfInterest.Count, fishRoster = row.Map.FishRoster.Count }),
                gearModels = GearModels.Select(g => new { modId = g.ModId, gearId = g.GearId,
                    itemId = g.ItemId, systemId = g.SystemId, gearKind = g.GearKind, bundle = g.Bundle,
                    component = g.Component, brandBundle = g.BrandBundle, materialRenderer = g.MaterialRenderer,
                    materialSlot = g.MaterialSlot, mounts = g.Mounts.Select(m => new { itemId = m.ItemId, path = m.Path }),
                    modelAssetId = g.ModelAssetId, iconAssetId = g.IconAssetId,
                    materialAssetId = g.MaterialAssetId, textureAssetId = g.TextureAssetId, textureProperty = g.TextureProperty }),
                fish = Fish.Select(row => new { modId = row.ModId, contentId = row.ContentId,
                    fishKey = row.FishKey, modelAssetIds = row.ModelAssetIds,
                    mapKeys = row.MapKeys, weight = row.Weight, exportFish = row.ExportFish }),
                items = Items.Select(item => new { modId = item.ModId, contentId = item.ContentId, systemId = item.SystemId }),
                issues = Issues.Select(issue => new { stage = issue.Stage, modId = issue.ModId, message = issue.Message })
            }));
            return;
        }
        Console.WriteLine($"Manifests: {Manifests}");
        Console.WriteLine($"Disabled:  {Disabled}");
        Console.WriteLine($"Loadable:  {Ordered.Count}");
        foreach (var manifest in Ordered)
            Console.WriteLine($"  ORDER {manifest.Id} {manifest.Version}");
        foreach (var issue in Issues)
            Console.WriteLine($"  ISSUE {issue}");
    }
}
