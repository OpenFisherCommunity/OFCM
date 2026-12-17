// Compile-time signatures only. Never included in OFCM packages.

namespace UnityEngine
{
    public class AudioBehaviour : UnityEngine.Behaviour { }
    public class AudioClip : UnityEngine.Object { }
    public class AudioSource : UnityEngine.AudioBehaviour
    {
        public void Play() => throw null;
        public void Stop() => throw null;
        public UnityEngine.AudioClip clip { get => throw null; set => throw null; }
        public bool isPlaying { get => throw null; }
        public bool loop { get => throw null; set => throw null; }
    }
}
