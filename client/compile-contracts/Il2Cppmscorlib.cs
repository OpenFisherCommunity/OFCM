namespace Il2CppSystem;

public class Object : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
{
    protected Object() : base(default) { }
    public static implicit operator Object(string value) => throw null;
}

public class Type : Object { }
