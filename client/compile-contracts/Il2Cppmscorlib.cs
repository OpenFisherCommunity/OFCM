namespace Il2CppSystem
{
    public class Object : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        protected Object() : base(default) { }
        public static implicit operator Object(string value) => throw null;
    }

    public class Type : Object { }

    public class Action<T> : Object
    {
        public void Invoke(T value) => throw null;
    }
}

namespace Il2CppSystem.Collections
{
    public class IEnumerator : Il2CppSystem.Object { }
    public class IEnumerable : Il2CppSystem.Object { }
}
