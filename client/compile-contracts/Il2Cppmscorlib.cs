// Compile-time signatures only. Never included in OFCM packages.

namespace Il2CppSystem
{
    public class Action<T1,T2> : Il2CppSystem.MulticastDelegate { }
    public class Action<T> : Il2CppSystem.MulticastDelegate
    {
        public void Invoke(T obj) => throw null;
    }
    public class Delegate : Il2CppSystem.Object
    {
        public static bool operator ==(Il2CppSystem.Delegate d1, Il2CppSystem.Delegate d2) => throw null;
        public static bool operator !=(Il2CppSystem.Delegate d1, Il2CppSystem.Delegate d2) => throw null;
    }
    public class Enum : Il2CppSystem.ValueType
    {
        public static Il2CppSystem.Object ToObject(Il2CppSystem.Type enumType, int value) => throw null;
    }
    public struct Guid
    {
        public static Il2CppSystem.Guid Empty { get => throw null; set => throw null; }
    }
    public class MulticastDelegate : Il2CppSystem.Delegate { }
    public class Object : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        protected Object() : base(default) { }
        public static implicit operator Il2CppSystem.Object(string value) => throw null;
    }
    public class Type : Il2CppSystem.Reflection.MemberInfo { }
    public class ValueType : Il2CppSystem.Object { }
}

namespace Il2CppSystem.Collections
{
    public class IEnumerable : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        protected IEnumerable() : base(default) { }
    }
    public class IEnumerator : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        protected IEnumerator() : base(default) { }
    }
    public class IList : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        protected IList() : base(default) { }
        public int Add(Il2CppSystem.Object value) => throw null;
    }
}

namespace Il2CppSystem.Collections.Generic
{
    public class Dictionary<TKey, TValue> : Il2CppSystem.Object
    {
        public void Add(TKey key, TValue value) => throw null;
        public bool ContainsKey(TKey key) => throw null;
        public int Count { get => throw null; }
        public TValue this[TKey key] { get => throw null; set => throw null; }
        public bool Remove(TKey key) => throw null;
        public Il2CppSystem.Collections.Generic.Dictionary<TKey, TValue>.ValueCollection Values { get => throw null; }
        public class ValueCollection : Il2CppSystem.Object
        {
            public Il2CppSystem.Collections.Generic.Dictionary<TKey, TValue>.ValueCollection.Enumerator GetEnumerator() => throw null;
            public class Enumerator : Il2CppSystem.ValueType
            {
                public TValue Current { get => throw null; }
                public bool MoveNext() => throw null;
            }
        }
    }
    public class List<T> : Il2CppSystem.Object
    {
        public List() => throw null;
        public void Add(T item) => throw null;
        public virtual int Count { get => throw null; }
        public T this[int index] { get => throw null; set => throw null; }
    }
}

namespace Il2CppSystem.Reflection
{
    public class MemberInfo : Il2CppSystem.Object { }
}
