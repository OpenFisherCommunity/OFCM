using RF4.Client;
using RF4.Client.FishingScene;
using RF4.Client.Water;
using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

// Resolve only systems belonging to the destination scene.
internal sealed class NativeWaterShell
{
    internal Terrain Terrain { get; }
    internal Component[] Surfaces { get; }
    internal Component? Simple { get; }
    internal Component? Crest { get; }
    internal WaterbodyController? Controller { get; }
    private NativeWaterShell(Terrain terrain, Component[] systems)
    {
        Terrain=terrain;
        Surfaces=systems;
        Simple=systems.FirstOrDefault(c=>c.TryCast<Water2>() || c.TryCast<Water4_Interface>());
        Crest=systems.FirstOrDefault(c=>c!=Simple);
        Controller=systems.Select(c=>c.GetComponentInParent<WaterbodyController>(true)).FirstOrDefault(c=>c);
    }

    internal static NativeWaterShell Resolve(GameObject[] roots)
    {
        var terrains=roots.SelectMany(g=>g.GetComponentsInChildren<Terrain>(true)).ToArray();
        var selected=deghjmihlcf.benagjaidpl;
        var terrain=terrains.FirstOrDefault(t=>t==selected) ?? terrains.FirstOrDefault(t=>t.isActiveAndEnabled) ?? terrains.FirstOrDefault();
        if (!terrain) throw new InvalidDataException("当前场景缺少钓场地形");
        var layers=roots.SelectMany(g=>g.GetComponentsInChildren<Water2>(true).Select(c => (Component)c)
            .Concat(g.GetComponentsInChildren<Water4_Interface>(true))
            .Concat(g.GetComponentsInChildren<Water5_Interface>(true))
            .Concat(g.GetComponentsInChildren<Water5_Interface49>(true)))
            .Where(c=>c.GetComponent<BoxCollider>()?.isTrigger == true).ToArray();
        if (layers.Length==0) throw new InvalidDataException("当前场景缺少水面组件");
        return new NativeWaterShell(terrain!,layers);
    }


}
