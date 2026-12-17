// Compile-time signatures only. Never included in OFCM packages.

namespace CrestOldRF4
{
    public class LodDataMgr : Il2CppSystem.Object { }
    public class LodDataMgrSeaFloorDepth : CrestOldRF4.LodDataMgr { }
    public class OceanDepthCache : UnityEngine.MonoBehaviour
    {
        public UnityEngine.Texture2D SavedCache { get => throw null; }
        public UnityEngine.GameObject _drawCacheQuad { get => throw null; set => throw null; }
        public int _resolution { get => throw null; set => throw null; }
        public UnityEngine.Texture2D _savedCache { get => throw null; set => throw null; }
        public UnityEngine.AnimationCurve depthPostProcess { get => throw null; set => throw null; }
        public bool postProcess { get => throw null; set => throw null; }
    }
    public class OceanRenderer : UnityEngine.MonoBehaviour
    {
        public UnityEngine.Material OceanMaterial { get => throw null; set => throw null; }
    }
    public class RegisterLodDataInputBase : UnityEngine.MonoBehaviour
    {
        public UnityEngine.Material _material { get => throw null; set => throw null; }
    }
    public class RegisterLodDataInput<LodDataType> : CrestOldRF4.RegisterLodDataInputBase where LodDataType : CrestOldRF4.LodDataMgr { }
    public class RegisterSeaFloorDepthInput : CrestOldRF4.RegisterLodDataInput<CrestOldRF4.LodDataMgrSeaFloorDepth> { }
}
