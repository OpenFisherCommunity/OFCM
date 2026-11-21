using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class UnavailableGameInteropApi : IGameInteropApi
{
    public static UnavailableGameInteropApi Instance { get; } = new();

    private UnavailableGameInteropApi()
    {
    }

    public bool IsAvailable => false;
    public string StatusMessage => "No raw game interop adapter is attached.";

    public IReadOnlyList<GameTypeDescriptor> FindTypes(
        string query,
        int limit = 100,
        bool includeUnity = false) => Array.Empty<GameTypeDescriptor>();

    public GameTypeDescriptor? GetType(string fullName) => null;
    public IReadOnlyList<GameMemberDescriptor> GetMembers(string fullName) => Array.Empty<GameMemberDescriptor>();
    public RawGameObjectRef? FindObject(string fullName, bool includeInactive = false) => null;
    public IReadOnlyList<RawGameObjectRef> FindObjects(string fullName, bool includeInactive = false) => Array.Empty<RawGameObjectRef>();

    public object? GetStaticMember(string typeName, string memberName) => null;
    public bool TryGetStaticMember(string typeName, string memberName, out object? value) { value = null; return false; }
    public bool TrySetStaticMember(string typeName, string memberName, object? value) => false;
    public object? InvokeStatic(string typeName, string methodName, params object?[] arguments) => null;
    public bool TryInvokeStatic(string typeName, string methodName, out object? result, params object?[] arguments) { result = null; return false; }

    public object? GetMember(RawGameObjectRef target, string memberName) => null;
    public bool TryGetMember(RawGameObjectRef target, string memberName, out object? value) { value = null; return false; }
    public bool TrySetMember(RawGameObjectRef target, string memberName, object? value) => false;
    public object? Invoke(RawGameObjectRef target, string methodName, params object?[] arguments) => null;
    public bool TryInvoke(RawGameObjectRef target, string methodName, out object? result, params object?[] arguments) { result = null; return false; }
}
