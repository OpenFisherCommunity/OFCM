using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed partial class NativeWaterTravel
{
    // 25034: profile login and fnnjdejhppp both look up this definition.
    // Publish before either lookup even on a first-frame cold restore.
    private readonly Dictionary<string,IntPtr> _registered = new(StringComparer.Ordinal);
    private IntPtr _placeTable;
    private bclgkokfeng? _places;
    private static void BeforePlace(bnelocfjope __instance,string __0)
    {
        if (_current is not { } self || string.IsNullOrEmpty(__0) ||
            !self._byKey.TryGetValue(__0,out var map) || !WaterRoutes.IsIndependent(map)) return;
        try { self.Register(map, __instance.nnkfohdfjlm); }
        catch(Exception ex) { self.Report("place registration",ex); }
    }

    private bool Register(MapContentDefinition map,bclgkokfeng? catalog)
    {
        if (catalog?.fahneopaleo is not { } table) return false;
        if (table.Pointer!=_placeTable) { _registered.Clear(); _placeTable=table.Pointer; _places=catalog; }
        var key=map.MapKey;
        if (table.ContainsKey(key))
            return _registered.TryGetValue(key,out var ours) && ours==table[key]?.Pointer;
        var place=new cgfegllkfea
        {
            nhjofmmmngl=key,
            dlmaaeecbci=int.Parse(map.Properties.GetValueOrDefault("minLevel","1")),
            fkjpeoodkfh=(lkbioeollij)3,
            hegnfgoaklb=map.PointsOfInterest.FirstOrDefault(p=>p.Kind=="market")?.Properties.GetValueOrDefault("marketId"),
            pplllgiekeh=new ngjmmdpoggf(),
            bohnpnhcgkh=new Il2CppStringArray(0),
            aknbobdjjnk=new Il2CppStringArray(0),
            obifdihmcfn=new Il2CppStructArray<int>(Ratings(map)),
            jbandpaaagm=new Il2CppReferenceArray<mmphincpfjn>(0)
        };
        table[key]=place;
        _registered[key]=place.Pointer;
        _log($"Water registered: {key}, level {place.dlmaaeecbci}.");
        return true;
    }

    private static int[] Ratings(MapContentDefinition map)
    {
        var ratings=map.Properties.GetValueOrDefault("techniqueRatings","0,0,0,0").Split(',');
        return ratings.Length==4 && ratings.All(t=>int.TryParse(t,out var n) && n is >=0 and <=10)
            ? ratings.Select(int.Parse).ToArray() : new int[4];
    }

    private void RemovePlaces()
    {
        if (_places?.fahneopaleo is { } t && t.Pointer==_placeTable)
            foreach (var (key,ptr) in _registered)
                if (t.ContainsKey(key) && t[key]?.Pointer==ptr) t.Remove(key);
        _registered.Clear();
        _places=null;
    }
}
