using System.Text.Json;
using System.Text.RegularExpressions;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed record PaperMedia(string SystemId, string Source, double Scale, double OffsetX, double OffsetY,
    string? Preview = null);
internal sealed record MapMedia(string Id, string Key, string Name, string NavigationKey,
    string Description, string Card, string Banner, string Hero, PaperMedia? Paper)
{
    internal const string Assets = "rf4_x64_Data/resources.assets";
    internal const string Charts = "rf4_x64_Data/Data/maps";
    private static bool Safe(string key) => Regex.IsMatch(key, @"\A[a-z][a-z0-9_]{2,254}\z");
    internal static MapMedia? Read(ModManifest owner,MapContentDefinition map)
    {
        using var doc = JsonDocument.Parse(map.DataJson);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("travel", out var t)) return null;
        string Error(string reason) => $"OFCM travel '{map.Id}': {reason}";
        string Str(JsonElement element,string key)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(key,out var e) ||
                e.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(e.GetString()))
                throw new InvalidDataException(Error($"missing {key}"));
            return e.GetString()!.Trim();
        }
        string FileOf(JsonElement el, string key) => PathSafety.ResolveExistingFile(owner.DirectoryPath,Str(el,key),key);
        double ReadNumber(JsonElement el,string field)
        {
            if (!el.TryGetProperty(field,out var v) || v.ValueKind!=JsonValueKind.Number || !v.TryGetDouble(out var n) || !double.IsFinite(n))
                throw new InvalidDataException(Error($"invalid {field}"));
            return n;
        }
        if (!map.Properties.TryGetValue("navigationKey",out var nav) || !Safe(nav) || !Safe(map.MapKey) ||
            nav == map.MapKey || map.MapKey != map.ServerLocationKey || map.MapKey != map.SceneName ||
            !(map.MapKey.StartsWith("level_ofcm_",StringComparison.Ordinal) ||
              (map.MapKey=="level_local_lostisle" && owner.Id=="com.rf4workshop.lostisle")))
            throw new InvalidDataException(Error("expected one managed location and a distinct navigationKey"));
        if (owner.Native?.ManagedScenes.Any(s=>s.SceneName==map.SceneName && s.SceneAssetPath==map.SceneAssetPath)!=true)
            throw new InvalidDataException(Error("no matching managed scene"));
        if (t.ValueKind!=JsonValueKind.Object || !t.TryGetProperty("minLevel",out var min) || min.ValueKind!=JsonValueKind.Number ||
            !min.TryGetInt32(out var level) || level is <1 or >255 || ReadNumber(t,"silver")!=0)
            throw new InvalidDataException(Error("requires minLevel and silver = 0"));
        if (!root.TryGetProperty("fishRoster",out var fish) || fish.ValueKind!=JsonValueKind.Array ||
            !root.TryGetProperty("waterRects",out var water) || water.ValueKind!=JsonValueKind.Array || water.GetArrayLength()==0)
            throw new InvalidDataException(Error("missing fishRoster or waterRects"));
        PaperMedia? paper=null;
        if (t.TryGetProperty("paperMap",out var p))
        {
            var id=Str(p,"systemId");
            var scale=ReadNumber(p,"scale");
            var x=ReadNumber(p,"offsetX");
            var y=ReadNumber(p,"offsetY");
            if (!Safe(id) || !id.StartsWith("papermap_",StringComparison.Ordinal) || scale<=0 || scale>2048 ||
                x<0 || x>=2048 || y<0 || y>=2048)
                throw new InvalidDataException(Error("invalid paperMap"));
            string? preview = p.TryGetProperty("preview",out _) ? FileOf(p,"preview") : null;
            paper=new PaperMedia(id,FileOf(p,"source"),scale,x,y,preview);
        }
        return new MapMedia(map.Id,map.MapKey,map.DisplayName,nav,Str(t,"description"),
            FileOf(t,"card"),FileOf(t,"banner"),FileOf(t,"hero"),paper);
    }
}
