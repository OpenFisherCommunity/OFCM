using System.Text.Json;

namespace Rf4.Ofcm.Core;

/// <summary>One active contribution to the game. An empty key means an exclusive file.</summary>
public sealed record NativeResourceClaim(string Container, string Key, string Kind, string OwnerModId, string ContentId);

internal sealed class NativeResourceRegistry
{
    internal const string Global = "rf4_x64_Data/globalgamemanagers";
    private readonly Dictionary<string, Dictionary<string, NativeResourceClaim>> _files = new(StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyList<NativeResourceClaim> Snapshot() =>
        _files.Values.SelectMany(f => f.Values)
            .OrderBy(x => x.Container, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase).ToArray();

    // Bundle names used in override declarations and native deployment paths share an identity.
    internal static string Normalize(string value)
    {
        string path = value.Trim().Replace('\\','/');
        var words = path.Split('/',StringSplitOptions.RemoveEmptyEntries).Where(x => x != ".").ToArray();
        if (words.Length == 0 || words.Any(x => x == ".." || x.Contains(':') || x.EndsWith(' ') || x.EndsWith('.')))
            throw new InvalidDataException($"Invalid resource path '{value}'.");
        return string.Join("/",words);
    }

    private static string Bundle(string value)
    {
        string path = Normalize(value);
        return path.ToLowerInvariant() switch {
            "maps" or "data/maps" => MapMedia.Charts,
            "resources" or "resources.assets" => MapMedia.Assets,
            "globalgamemanagers" => Global,
            _ => path
        };
    }

    private void Add(string file, string key, string kind, string owner, string id)
    {
        var current = new NativeResourceClaim(file,key,kind,owner,id);
        if (!_files.TryGetValue(file, out var items))
            _files.Add(file,items = new(StringComparer.OrdinalIgnoreCase));
        if (items.TryGetValue("",out var other) || items.TryGetValue(key,out other) ||
            (key == "" && (other = items.Values.FirstOrDefault()) != null))
        {
            string path = key.Length == 0 ? other!.Key : key;
            string reason = key.Length == 0 && other!.Key.Length == 0
                ? "Whole file is already claimed"
                : key.Length == 0 || other!.Key.Length == 0
                    ? "Map media cannot be combined with a whole-file patch"
                    : "Resource entry is already claimed";
            throw new InvalidDataException(
                $"{reason}: '{file}' [{path}] — {other!.OwnerModId} ({other.ContentId}) / {owner} ({id}).");
        }
        items.Add(key,current);
    }

    internal void Native(ModManifest manifest)
    {
        if (manifest.Native is not { } native) return;
        foreach (var file in native.Files)
            Add(Normalize(file.Path),"","file",manifest.Id,file.Id);
        foreach (var scene in native.ManagedScenes)
            Add(Global,"BuildSettings/"+Normalize(scene.SceneAssetPath),"scene",manifest.Id,scene.SceneName);
    }

    internal void Asset(ModManifest manifest, JsonElement entry)
    {
        static string Field(JsonElement row,string field) =>
            row.TryGetProperty(field,out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()!.Trim() : "";
        string bundle = Field(entry,"sourceBundle"), key = Field(entry,"sourceAssetId");
        if (bundle.Length == 0 && key.Length == 0) return;
        string id = Field(entry,"id");
        if (bundle.Length == 0 || key.Length == 0)
            throw new InvalidDataException($"Asset '{id}' must declare both sourceBundle and sourceAssetId.");
        Add(Bundle(bundle),Normalize(key),"override",manifest.Id,id);
    }

    internal void Map(string owner, MapMedia row)
    {
        void Entry(string path, string key, string kind) => Add(path,key,kind,owner,row.Id);
        void Text(string key) => Entry(MapMedia.Assets,"zh_CN/items/"+key,"text");
        void Art(string key,string kind)
        {
            Entry(MapMedia.Assets,key,kind);
            Entry(Global,key,"resource-link");
        }
        Text(row.Key);
        Text(row.NavigationKey);
        Art("previews/"+row.Key,"travel-card");
        Art("ui/textures/banner_"+row.Key,"travel-banner");
        Art("ui/textures/"+row.Key+"_0","travel-hero");
        if (row.Paper is not { } chart) return;
        Text(chart.SystemId);
        if (chart.Preview != null) Art("previews/"+chart.SystemId,"paper-preview");
        Entry(MapMedia.Charts,"assets/gfx/maps/"+chart.SystemId+".prefab","paper-map");
    }
}
