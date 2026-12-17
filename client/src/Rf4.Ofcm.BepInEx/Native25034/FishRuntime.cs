using Rf4.Ofcm.Core;
using RF4.Client.Assets;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx;

// Artist assets contain only meshes, Unity animation clips and bones, never game
// assemblies. Attach the two RF4 behaviours to private runtime instances.
internal sealed partial class BepInExAssetService
{
    private readonly Dictionary<string,FishModelRoute> _swimmers = new(StringComparer.Ordinal);
    private readonly Dictionary<string,GameAsset> _rigged = new(StringComparer.Ordinal);
    private GameObject? _aquarium;

    internal void ClearSwimmers()
    {
        _swimmers.Clear();
        _ownedFish.Clear();
        _rigged.Clear();
        if (_aquarium) Object.Destroy(_aquarium);
        _aquarium=null;
    }

    private GameAsset RigFish(FishModelRoute route)
    {
        if (_rigged.TryGetValue(route.AssetId, out var ready) && ready) return ready;
        var prefab=(LoadAsset(route.AssetId) as Object)?.TryCast<GameObject>();
        if (!prefab || prefab!.name != route.RequestId || !prefab.activeSelf)
            throw new InvalidDataException($"Expected an active {route.RequestId} FishModel prefab.");
        if (!_aquarium)
        {
            _aquarium=new GameObject("OFCM fish templates");
            _aquarium.SetActive(false);
            Object.DontDestroyOnLoad(_aquarium);
        }
        var instance=Object.Instantiate(prefab, _aquarium!.transform, false);
        try
        {
            instance.name=route.RequestId;
            GameAsset result;
            if (route.Family)
            {
                if (!_fishFactoryReady)
                    throw new InvalidOperationException("Native fish factory unavailable.");
                var model=_swimmers.Values.Single(x => !x.Family && x.FishKey == route.FishKey);
                RigFish(model);
                var family=instance.AddComponent<FishFamilyAsset>();
                family.smallFishName=family.mediumFishName=family.largeFishName=model.RequestId;
                family.previewRotationEnabled=true;
                family.previewRotation=new Vector3(0,90,route.DorsalView ? -90 : 0);
                _ownedFish[family.Pointer]=family;
                result=family;
            }
            else
            {
                var a=instance.GetComponent<Animation>();
                var skin=instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (!a || !skin || !skin.sharedMesh || !(skin.sharedMesh.bounds.size.z > 0))
                    throw new InvalidDataException($"Missing skin or Animation: {route.RequestId}");
                AnimationClip Clip(string suffix)
                {
                    var clip=a.GetClip(route.FishKey+"_"+suffix);
                    if (!clip || clip.length<=0) throw new InvalidDataException("Missing swim clip: "+suffix);
                    return clip;
                }
                var fish=instance.AddComponent<FishAsset>();
                fish.idleAnimation=Clip("idle");
                fish.swimAnimation=Clip("swim");
                fish.accelerateAnimation=Clip("dart");
                fish.turnLeftAnimation=fish.turnRightAnimation=fish.swimAnimation;
                fish.shake1Animation=fish.shake2Animation=fish.shake3Animation=Clip("shake");
                fish.stuffedAnimation=Clip("hold");
                fish.useStuffedAnim=true;
                fish.overrideLengthAxis=true;
                // This interop build emits ldnull for Unity enum literals. Axis is a bit mask.
                fish.lengthAxis=(UnityEngine.Animations.Axis)4; // Axis.Z in Unity 2022.3
                fish.useRendererBounds=false;
                fish.applyLengthFactor=false;
                fish.lengthFactor=1;
                fish.previewRotationEnabled=true;
                fish.previewRotation=new Vector3(0,90,route.DorsalView ? -90 : 0);
                result=fish;
            }
            _rigged[route.AssetId]=result;
            _log.LogInfo($"OFCM fish runtime: {route.RequestId} -> {result.GetType().Name}");
            return result;
        }
        catch
        {
            Object.Destroy(instance);
            throw;
        }
    }

    internal bool EnsureMapFish(Rf4.Ofcm.Api.MapContentDefinition map)
    {
        foreach (var row in map.FishRoster)
        {
            var route=_swimmers.Values.FirstOrDefault(x=>x.Family && x.FishKey==row.FishKey);
            if (route==null) continue; // native family, resolved by RF4
            if (!_fishFactoryReady || !RigFish(route)) return false;
            if (!WaterRoutes.IsIndependent(map)) continue;
            // A display prefab can animate without any physics. It cannot be
            // handed to the live fight factory as a legacy-swim-v1 fish.
            var model=_swimmers.Values.Single(x=>!x.Family && x.FishKey==route.FishKey);
            var body=RigFish(model).gameObject.GetComponent<CapsuleCollider>();
            if (!body || !body.enabled || body.isTrigger || body.direction!=2 ||
                !(body.radius>0 && body.height>0))
                throw new InvalidDataException("鱼体缺少有效的纵向碰撞体："+row.FishKey);
        }
        return true;
    }
}
