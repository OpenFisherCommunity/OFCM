// Compile-time signatures only. Never included in OFCM packages.

namespace UnityEngine
{
    public class Animator : UnityEngine.Behaviour { }
    public class Animation : UnityEngine.Behaviour
    {
        public UnityEngine.AnimationClip GetClip(string name) => throw null;
    }
    public class AnimationClip : UnityEngine.Motion
    {
        public float length { get => throw null; }
    }
    public class Motion : UnityEngine.Object { }
}

namespace UnityEngine.Animations
{
    public enum Axis { }
}
