namespace UnityEngine
{
    public class AudioClip : Object { }
    public class AudioBehaviour : Behaviour { }
    public class AudioSource : AudioBehaviour
    {
        public AudioClip clip { get; set; }
        public bool loop { get; set; }
        public bool isPlaying => throw null;
        public void Play() { }
        public void Stop() { }
    }
}
