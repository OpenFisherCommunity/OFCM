using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using RF4.Client.Assets;
using RF4.Client.UI.HUD;
using RF4.Client.FishingScene;

[assembly: System.Reflection.AssemblyMetadata("OFCM.WaterFeature", "nativeShelf")]

namespace Rf4.Ofcm.BepInEx;

// Per-scene services. GameLevelLoader owns both loading and unloading.
internal sealed partial class IslandWorld : IDisposable
{
    private readonly List<Action> _undo = new();
    private readonly Action<string> _log;
    private readonly Scene _scene;
    private readonly GameObject _root;
    private readonly MapContentDefinition _map;
    private bool _disposed;
    internal int Handle => _scene.handle;
    internal PaperMapAsset? Chart { get; private set; }
    internal PaperMapAsset? Minimap { get; private set; }
    internal WaterChart Bounds { get; }
    private readonly string? _paperId;
    // 0x69a960 searches the current character's backpack (+0x130).
    // Only an actual backpack GUID qualifies, never a catalog entry or a
    // shop display model. A paper for another level cannot reveal this one.
    internal bool OwnsPaper(ibaammebeej? backpack)
    {
        if (_paperId == null) return true; // pre-services chart packs
        if (_paperId.Length == 0 || backpack?.dpfhncmoaen() is not { } ids ||
            backpack.dnbnpcggipg?.dodebooapfn is not { } items) return false;
        foreach (var id in ids)
        {
            if (!items.ContainsKey(id)) continue;
            var paper = items[id]?.TryCast<bdbnjcdfchd>();
            if (paper != null && paper.chfafilgifj == _paperId && paper.dhaenhabecc == WaterRoutes.Location(_map))
                return true;
        }
        return false;
    }
    private NativeWaterWeather? _weather;
    private NativeWaterShell? _water;
    private Camera? _view;
    private bool _occlusion;
    private WaterFleet? _fleet;
    internal bool Driving => _fleet?.Occupied==true;
    internal void BindFleet(Vector3 landing, IModRpcTransport rpc, string owner, Action<string> say)
    {
        // A failed native seat adapter must never dispose the map, its
        // charts, market, or weather. Publish only a fully initialized fleet.
        WaterFleet? fleet=null;
        try
        {
            fleet=new WaterFleet(_map,Bounds,_root,landing,rpc,owner,say,_log);
            if (_water != null) fleet.WatchSurface(_water);
            _fleet=fleet;
        }
        catch(Exception ex)
        {
            try { fleet?.Dispose(); } catch(Exception cleanup) { _log("Fleet cleanup: "+cleanup); }
            _log("Water vehicle setup failed: "+ex);
            say("载具初始化失败，纸图、步行和垂钓仍可使用。");
        }
    }
    internal void Tick(bool ready)
    {
        if (!_view || !_view!.isActiveAndEnabled) BindView();
        _weather?.Tick();
        _fleet?.Tick(ready);
    }

    internal IslandWorld(MapContentDefinition map, Scene scene, GameObject root,
        IAssetService assets, Action<string> log)
    {
        _scene=scene; _map=map; _root=root; _log=log;
        Bounds=WaterRoutes.Describe(map);
        _paperId=WaterRoutes.Services(map)?.PaperItemId;
        if (!scene.IsValid() || !scene.isLoaded || scene.name!=map.SceneName ||
            scene.handle!=root.scene.handle || !string.Equals(scene.path,map.SceneAssetPath,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("水域场景与数据包声明不一致");
        _bed=root.GetComponentInChildren<Terrain>(true);
        if (!_bed) throw new InvalidDataException("缺少独立湖底");
        // Both 25034 widgets receive X/Z relative to benagjaidpl (0x790670).
        // Chart bounds and markers in content packs use absolute world metres.
        var origin=_bed.transform.position;
        PaperMapAsset BindChart(string id, string name)
        {
            var texture=(assets.LoadAsset(id) as UnityEngine.Object)?.TryCast<Texture2D>();
            if (!texture || texture!.width<=0 || texture.height<=0 ||
                Math.Abs(texture.width/Bounds.Width-texture.height/Bounds.Height)>.0001)
                throw new InvalidDataException("水域图比例错误："+id);
            var holder=new GameObject(name);
            holder.SetActive(false);
            holder.transform.SetParent(root.transform,false);
            var sheet=holder.AddComponent<PaperMapAsset>();
            sheet.texturePapermap=texture;
            var scale=(float)(texture.width/Bounds.Width);
            sheet.texturePapermapScale=scale;
            sheet.texturePapermapOffset=new Vector2(texture.width*.5f-(float)(Bounds.X-origin.x)*scale,
                texture.height*.5f-(float)(Bounds.Z-origin.z)*scale);
            return sheet;
        }

        Chart=BindChart(Bounds.AssetId,"OFCM water chart");
        // The HUD can omit a printed sheet's fold, cartouche and inset.
        // Each texture may have its own resolution but shares world bounds.
        var hud=map.Properties.GetValueOrDefault("minimapAssetId");
        Minimap=hud==null || hud==Bounds.AssetId ? Chart : BindChart(hud,"OFCM navigation");
        foreach(var point in map.PointsOfInterest)
        {
            var marker=root.transform.Find(point.Id);
            var position=new Vector3((float)point.PositionX,(float)point.PositionY,(float)point.PositionZ);
            // Travel-only spawns can be defined entirely by map coordinates.
            if (!WaterMarker.Matches(point.Kind, marker ? (marker.position-position).sqrMagnitude : null))
                throw new InvalidDataException("地图标记和坐标不符："+point.Id);
        }
    }

    private readonly Terrain _bed;
    internal void Activate()
    {
        if (SceneManager.GetActiveScene().handle != _scene.handle)
            throw new InvalidOperationException("水域尚未激活");
        var shell=NativeWaterShell.Resolve(_scene.GetRootGameObjects());
        if (shell.Terrain != _bed)
            throw new InvalidDataException("活动地形与水域场景不一致");
        _undo.Add(RestoreView);
        BindView();
        BindSurface(shell);
        BindPerimeter();
        BindCounters();
        BindLamps();
        if (WaterClimate.Read(_map) is { } climate)
        {
            _weather = new NativeWaterWeather(climate, _log);
            _weather.BindSurfaces(_root);
            _undo.Add(_weather.Dispose);
            _weather.Tick();
        }
        Physics.SyncTransforms();
        _log($"Independent water ready: {_map.Id}, scene={_scene.name}, terrain={_bed.name}.");
    }

    // Generated outdoor scenes have no baked visibility cells.
    private void BindView()
    {
        var camera = Camera.main;
        if (!camera || camera.name != "p_cam_fp" || camera == _view) return;
        RestoreView();
        _view = camera;
        _occlusion = camera.useOcclusionCulling;
        if (_occlusion) camera.useOcclusionCulling = false;
        _log($"Water view: {camera.name}, occlusion={_occlusion}, far={camera.farClipPlane:F0} m.");
    }

    private void RestoreView()
    {
        if (_view && _occlusion) _view!.useOcclusionCulling = true;
        _view = null;
    }

    // Re-register one rectangle per renderer so changing the water quality
    // in-game doesn't bring the original lake's bounds back. WaterBounds
    // caches its world box and registers it with WaterTextures on OnEnable.
    private void BindSurface(NativeWaterShell water)
    {
        _water = water;
        var grid = WaterDepthGrid.Read(_map, Bounds);
        var optics = WaterOptics.Read(_map.DataJson);
        foreach(var layer in water.Surfaces)
        {
            var parent = layer.transform;
            var system = parent.name;
            BindWaterTrigger(parent, grid);
            if (layer == water.Simple) BindSimpleSurface(parent, optics);
            else
            {
                if (grid != null && parent.GetComponentInChildren<CrestOldRF4.OceanDepthCache>(true))
                    BindSeaFloor(parent, grid);
                if (optics != null && (parent.GetComponent<CrestOldRF4.OceanRenderer>() || parent.GetComponent<Crest.OceanRenderer>()))
                    BindOceanOptics(parent, optics);
            }
            var areas=parent.GetComponentsInChildren<RF4.Client.WaterBounds>(true)
                .Where(area=>area.gameObject.activeSelf).ToArray();
            if(areas.Length==0)
            {
                var coverage=new GameObject("OFCM navigation bounds");
                coverage.SetActive(false);
                coverage.transform.SetParent(parent,false);
                _undo.Add(()=>{ if (coverage) { coverage.SetActive(false); UnityEngine.Object.Destroy(coverage); } });
                areas=new[]{coverage.AddComponent<RF4.Client.WaterBounds>()};
            }
            for(int i=0;i<areas.Length;i++)
            {
                var shape=areas[i];
                var obj=shape.gameObject;
                var tx=shape.transform;
                var position=tx.localPosition;
                var scale=tx.localScale;
                var rotation=tx.localRotation;
                _undo.Add(()=>{
                    if(!obj) return;
                    obj.SetActive(false);
                    tx.localPosition=position;
                    tx.localScale=scale;
                    tx.localRotation=rotation;
                    obj.SetActive(true);
                });
                obj.SetActive(false);
                if(i!=0) continue;
                tx.position=new Vector3((float)Bounds.X,0,(float)Bounds.Z);
                tx.rotation=Quaternion.identity;
                var stretch=tx.parent.lossyScale;
                // Crest's WaterBody shares this transform with WaterBounds.
                // Set it once before both components cache their visual extent.
                tx.localScale=new Vector3(SurfaceWidth/Mathf.Abs(stretch.x),scale.y,
                    SurfaceHeight/Mathf.Abs(stretch.z));
                obj.SetActive(true);
                _log($"Water bounds: {system} active={obj.activeInHierarchy} size={shape.ifohcoedapi.size}.");
            }
        }
    }

    // The authored chart defines travel, not the last terrain vertex.
    // Keep the extra shore outside the chart for sight lines. Each solid
    // starts at the chart edge and extends outwards, including the corners.
    private void BindPerimeter()
    {
        const float thickness = 3f;
        float width = (float)Bounds.Width, depth = (float)Bounds.Height;
        float bottom = Mathf.Min(-8f, _bed.transform.position.y - 2f);
        float top = Mathf.Max(12f, _bed.transform.position.y + _bed.terrainData.size.y + 6f);
        var limits = new GameObject("OFCM perimeter");
        limits.SetActive(false);
        limits.layer = _bed.gameObject.layer;
        limits.transform.position = WaterCentre + Vector3.up * ((top + bottom) * .5f);
        limits.transform.SetParent(_root.transform, true);
        _undo.Add(() =>
        {
            if (!limits) return;
            limits.SetActive(false);
            UnityEngine.Object.Destroy(limits);
        });
        void Wall(float x, float z, float sx, float sz)
        {
            var wall = limits.AddComponent<BoxCollider>();
            wall.center = new Vector3(x, 0, z);
            wall.size = new Vector3(sx, top - bottom, sz);
        }
        foreach (float side in new[] { -.5f, .5f })
        {
            Wall(side * (width + thickness), 0, thickness, depth + 2 * thickness);
            Wall(0, side * (depth + thickness), width, thickness);
        }
        limits.SetActive(true);
        _log($"Water perimeter: {width}x{depth} m, center={WaterCentre}.");
    }

    private void BindCounters()
    {
        using var data = System.Text.Json.JsonDocument.Parse(_map.DataJson);
        var hasFares = data.RootElement.TryGetProperty("waterRuntime", out var water) &&
            water.TryGetProperty("services", out var services) && services.TryGetProperty("ticketItemIds", out _);
        foreach(var point in _map.PointsOfInterest)
        {
            if (point.Kind is not ("shop" or "market" or "workshop")) continue;
            var marker=_root.transform.Find(point.Id);
            var go=new GameObject("Counter_"+point.Id);
            go.SetActive(false);
            go.transform.SetParent(marker,false);
            go.layer=16;
            var box=go.AddComponent<BoxCollider>();
            box.size=point.Interaction=="boatstation" ? new Vector3(2.15f,2.35f,.56f) : new Vector3(1.32f,2.2f,.32f);
            box.center=new Vector3(0,.96f,0);
            if (point.Kind=="shop")
            {
                // Paid waters use a scoped Shop for the paper chart and legacy fares.
                var office = point.Interaction == "administration" && !hasFares;
                Shop shop=office ? go.AddComponent<Administration>() : go.AddComponent<Shop>();
                shop.storeID=point.Properties.GetValueOrDefault("nativeShelf") ??
                    point.Properties.GetValueOrDefault("shopId") ??
                    (point.Interaction=="fishing" ? "fishing_store_01" : throw new InvalidDataException("缺少商店货架"));
                shop.storeType=NativeCounter.For(point.Interaction).Scene;
                if (point.Interaction == "administration") shop.disableReturns=true;
            }
            else if (point.Kind=="workshop" && point.Interaction=="repair")
            {
                go.AddComponent<Workshop>().workshopID=WaterRoutes.WorkshopId(_map,point.Id);
            }
            else if (point.Kind=="market" && point.Interaction=="fishmarket")
            {
                go.AddComponent<FishMarket>().marketID=point.Properties.GetValueOrDefault("marketId","fmarket_01");
            }
            else throw new InvalidDataException("未知的水域服务："+point.Id);
            go.SetActive(true);
            _log($"Water counter active: {point.Id} ({point.Interaction}).");
        }
    }

    // RF4 can rebuild the HUD or clear just the texture during a scene change.
    // A live paper-map pointer alone does not mean that the widget is drawing it.
    private readonly HashSet<IntPtr> _boundWidgets = new();
    internal void ApplyChart(RUIMinimapWidget widget, PaperMapAsset chart)
    {
        var image = widget.dhjnaahddhd;
        if (_disposed || !image || !chart || !chart.texturePapermap) return;
        var current = widget.ojpccnjbebl;
        if (current && current.Pointer == chart.Pointer &&
            image.mainTexture?.Pointer == chart.texturePapermap.Pointer) return;

        if (_boundWidgets.Add(widget.Pointer))
        {
            var original = current && current.Pointer != chart.Pointer ? current : null;
            _undo.Add(() => {
                if (!widget || !widget.dhjnaahddhd) return;
                var bound = widget.ojpccnjbebl;
                if (!bound || bound.Pointer == chart.Pointer)
                    widget.lghohhdipje(original ? original! : null!);
            });
            _log($"Water chart: binding {chart.texturePapermap.name} to {widget.name}.");
        }
        widget.lghohhdipje(chart);
    }

    private void Undo(List<Action> operations)
    {
        for(int i=operations.Count-1;i>=0;i--)
            try { operations[i](); } catch(Exception ex){ _log("Scene cleanup: "+ex.Message); }
        operations.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed=true;
        _fleet?.Dispose();
        Undo(_undo);
        Minimap=null;
        Chart=null;
        Physics.SyncTransforms();
    }
}
