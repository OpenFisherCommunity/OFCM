namespace Rf4.Ofcm.Api;

public enum GameMemberKind
{
    Field,
    Property,
    Method
}

public sealed class GameTypeDescriptor
{
    public GameTypeDescriptor(
        string fullName,
        string name,
        string assemblyName,
        string? baseTypeName,
        bool isValueType,
        bool isEnum,
        bool isObfuscated)
    {
        FullName = fullName;
        Name = name;
        AssemblyName = assemblyName;
        BaseTypeName = baseTypeName;
        IsValueType = isValueType;
        IsEnum = isEnum;
        IsObfuscated = isObfuscated;
    }

    public string FullName { get; }
    public string Name { get; }
    public string AssemblyName { get; }
    public string? BaseTypeName { get; }
    public bool IsValueType { get; }
    public bool IsEnum { get; }
    public bool IsObfuscated { get; }
}

public sealed class GameMemberDescriptor
{
    public GameMemberDescriptor(
        string name,
        GameMemberKind kind,
        string memberType,
        bool isStatic,
        bool canRead,
        bool canWrite,
        bool isObfuscated,
        int parameterCount = 0)
    {
        Name = name;
        Kind = kind;
        MemberType = memberType;
        IsStatic = isStatic;
        CanRead = canRead;
        CanWrite = canWrite;
        IsObfuscated = isObfuscated;
        ParameterCount = parameterCount;
    }

    public string Name { get; }
    public GameMemberKind Kind { get; }
    public string MemberType { get; }
    public bool IsStatic { get; }
    public bool CanRead { get; }
    public bool CanWrite { get; }
    public bool IsObfuscated { get; }
    public int ParameterCount { get; }
}

public sealed class RawGameObjectRef
{
    public RawGameObjectRef(
        string fullName,
        string nativeTypeName,
        long pointer,
        object underlyingObject)
    {
        FullName = fullName;
        NativeTypeName = nativeTypeName;
        Pointer = pointer;
        UnderlyingObject = underlyingObject;
    }

    public string FullName { get; }
    public string NativeTypeName { get; }
    public long Pointer { get; }
    public object UnderlyingObject { get; }

    public override string ToString() => $"{NativeTypeName}@0x{Pointer:X}";
}

public interface IGameInteropApi
{
    bool IsAvailable { get; }
    string StatusMessage { get; }

    IReadOnlyList<GameTypeDescriptor> FindTypes(
        string query,
        int limit = 100,
        bool includeUnity = false);

    GameTypeDescriptor? GetType(string fullName);
    IReadOnlyList<GameMemberDescriptor> GetMembers(string fullName);

    RawGameObjectRef? FindObject(string fullName, bool includeInactive = false);
    IReadOnlyList<RawGameObjectRef> FindObjects(string fullName, bool includeInactive = false);

    object? GetStaticMember(string typeName, string memberName);
    bool TryGetStaticMember(string typeName, string memberName, out object? value);
    bool TrySetStaticMember(string typeName, string memberName, object? value);
    object? InvokeStatic(string typeName, string methodName, params object?[] arguments);
    bool TryInvokeStatic(string typeName, string methodName, out object? result, params object?[] arguments);

    object? GetMember(RawGameObjectRef target, string memberName);
    bool TryGetMember(RawGameObjectRef target, string memberName, out object? value);
    bool TrySetMember(RawGameObjectRef target, string memberName, object? value);
    object? Invoke(RawGameObjectRef target, string methodName, params object?[] arguments);
    bool TryInvoke(RawGameObjectRef target, string methodName, out object? result, params object?[] arguments);
}
