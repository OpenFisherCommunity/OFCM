// Compile-time signatures only. Never included in OFCM packages.

namespace Crest
{
    public class CustomMonoBehaviour : UnityEngine.MonoBehaviour { }
    public class OceanRenderer : Crest.CustomMonoBehaviour
    {
        public UnityEngine.Material OceanMaterial { get => throw null; set => throw null; }
    }
}
