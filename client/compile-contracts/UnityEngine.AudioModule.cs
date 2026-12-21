// Compile-time signatures only. Never included in OFCM packages.

namespace UnityEngine
{
    public class AudioBehaviour : UnityEngine.Behaviour { }
    public class AudioClip : UnityEngine.Object
    {
        public static AudioClip Create(string name, int lengthSamples, int channels, int frequency, bool stream) => throw null;
        public bool SetData(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float> data, int offsetSamples) => throw null;
    }
    public class AudioSource : UnityEngine.AudioBehaviour
    {
        public void Play() => throw null;
        public void Stop() => throw null;
        public UnityEngine.AudioClip clip { get => throw null; set => throw null; }
        public bool isPlaying { get => throw null; }
        public bool loop { get => throw null; set => throw null; }
        public bool playOnAwake { get => throw null; set => throw null; }
        public float volume { get => throw null; set => throw null; }
        public float pitch { get => throw null; set => throw null; }
        public float spatialBlend { get => throw null; set => throw null; }
        public float dopplerLevel { get => throw null; set => throw null; }
    }
}
