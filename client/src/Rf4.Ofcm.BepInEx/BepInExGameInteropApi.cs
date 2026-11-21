using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using BepInEx.Logging;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.Runtime;
using Rf4.Ofcm.Api;
using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExGameInteropApi : IGameInteropApi
{
    private const BindingFlags AllMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
        BindingFlags.Static | BindingFlags.FlattenHierarchy;

    private static readonly Regex ObfuscatedName =
        new("^[a-z][a-z0-9]{5,}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly ManualLogSource _log;
    private readonly Lazy<IReadOnlyList<Type>> _types;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<GameMemberDescriptor>> _memberCache =
        new(StringComparer.Ordinal);

    public BepInExGameInteropApi(ManualLogSource log)
    {
        _log = log;
        _types = new Lazy<IReadOnlyList<Type>>(LoadGameTypes, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsAvailable => _types.Value.Count > 0;

    public string StatusMessage =>
        IsAvailable
            ? $"Raw interop available: {_types.Value.Count} types from Assembly-CSharp / Unity modules."
            : "Raw interop unavailable: game interop assemblies not found.";

    public IReadOnlyList<GameTypeDescriptor> FindTypes(
        string query,
        int limit = 100,
        bool includeUnity = false)
    {
        if (limit <= 0)
        {
            return Array.Empty<GameTypeDescriptor>();
        }

        var text = query?.Trim() ?? string.Empty;
        return _types.Value
            .Where(type => includeUnity || IsAssemblyCSharp(type))
            .Where(type => text.Length == 0 ||
                           (type.FullName ?? type.Name).Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Take(limit)
            .Select(ToTypeDescriptor)
            .ToList();
    }

    public GameTypeDescriptor? GetType(string fullName)
    {
        var type = ResolveType(fullName);
        return type is null ? null : ToTypeDescriptor(type);
    }

    public IReadOnlyList<GameMemberDescriptor> GetMembers(string fullName)
    {
        var type = ResolveType(fullName);
        if (type is null)
        {
            return Array.Empty<GameMemberDescriptor>();
        }

        return _memberCache.GetOrAdd(fullName, _ => DescribeMembers(type));
    }

    public RawGameObjectRef? FindObject(string fullName, bool includeInactive = false)
    {
        var type = ResolveType(fullName);
        if (type is null || !typeof(UnityEngine.Object).IsAssignableFrom(type))
        {
            return null;
        }

        try
        {
            var il2CppType = Il2CppType.From(type, throwOnFailure: false);
            if (il2CppType is null)
            {
                return null;
            }

            var gameObject = UnityEngine.Object.FindObjectOfType(il2CppType, includeInactive);
            return gameObject is null ? null : Wrap(gameObject, type.FullName ?? fullName);
        }
        catch (Exception exception)
        {
            _log.LogWarning($"Raw FindObject failed for {fullName}: {exception}");
            return null;
        }
    }

    public IReadOnlyList<RawGameObjectRef> FindObjects(string fullName, bool includeInactive = false)
    {
        var type = ResolveType(fullName);
        if (type is null || !typeof(UnityEngine.Object).IsAssignableFrom(type))
        {
            return Array.Empty<RawGameObjectRef>();
        }

        try
        {
            var il2CppType = Il2CppType.From(type, throwOnFailure: false);
            if (il2CppType is null)
            {
                return Array.Empty<RawGameObjectRef>();
            }

            var objects = UnityEngine.Object.FindObjectsOfType(il2CppType, includeInactive);
            return objects.Select(value => Wrap(value, type.FullName ?? fullName)).ToList();
        }
        catch (Exception exception)
        {
            _log.LogWarning($"Raw FindObjects failed for {fullName}: {exception}");
            return Array.Empty<RawGameObjectRef>();
        }
    }
    public object? GetStaticMember(string typeName, string memberName) =>
        TryGetStaticMember(typeName, memberName, out var value) ? value : null;

    public bool TryGetStaticMember(string typeName, string memberName, out object? value)
    {
        value = null;
        var type = ResolveType(typeName);
        return type is not null && TryReadMember(type, null, memberName, out value);
    }

    public bool TrySetStaticMember(string typeName, string memberName, object? value)
    {
        var type = ResolveType(typeName);
        return type is not null && WriteMember(type, null, memberName, value);
    }

    public object? InvokeStatic(string typeName, string methodName, params object?[] arguments) =>
        TryInvokeStatic(typeName, methodName, out var result, arguments) ? result : null;

    public bool TryInvokeStatic(
        string typeName,
        string methodName,
        out object? result,
        params object?[] arguments)
    {
        result = null;
        var type = ResolveType(typeName);
        return type is not null && TryInvokeMember(type, null, methodName, arguments, out result);
    }

    public object? GetMember(RawGameObjectRef target, string memberName) =>
        TryGetMember(target, memberName, out var value) ? value : null;

    public bool TryGetMember(RawGameObjectRef target, string memberName, out object? value)
    {
        ArgumentNullException.ThrowIfNull(target);
        var type = ResolveType(target.FullName) ?? target.UnderlyingObject.GetType();
        var instance = Rewrap(target, type);
        if (instance is null)
        {
            value = null;
            return false;
        }
        return TryReadMember(type, instance, memberName, out value);
    }

    public bool TrySetMember(RawGameObjectRef target, string memberName, object? value)
    {
        ArgumentNullException.ThrowIfNull(target);
        return WriteMember(target.UnderlyingObject.GetType(), target.UnderlyingObject, memberName, value);
    }

    public object? Invoke(RawGameObjectRef target, string methodName, params object?[] arguments) =>
        TryInvoke(target, methodName, out var result, arguments) ? result : null;

    public bool TryInvoke(
        RawGameObjectRef target,
        string methodName,
        out object? result,
        params object?[] arguments)
    {
        ArgumentNullException.ThrowIfNull(target);
        var type = ResolveType(target.FullName) ?? target.UnderlyingObject.GetType();
        var instance = Rewrap(target, type);
        if (instance is null)
        {
            result = null;
            return false;
        }
        return TryInvokeMember(type, instance, methodName, arguments, out result);
    }

    private static object? Rewrap(RawGameObjectRef target, Type type)
    {
        if (type.IsInstanceOfType(target.UnderlyingObject))
        {
            return target.UnderlyingObject;
        }
        if (target.Pointer == 0 || !typeof(Il2CppObjectBase).IsAssignableFrom(type))
        {
            return null;
        }
        try
        {
            var method = typeof(Il2CppObjectPool).GetMethod(nameof(Il2CppObjectPool.Get));
            return method?.MakeGenericMethod(type).Invoke(null, new object[] { new IntPtr(target.Pointer) });
        }
        catch
        {
            return null;
        }
    }
    private static bool TryReadMember(Type type, object? instance, string memberName, out object? value)
    {
        try
        {
            var property = type.GetProperty(memberName, AllMembers);
            if (property is not null && property.CanRead)
            {
                value = property.GetValue(instance);
                return true;
            }

            var field = type.GetField(memberName, AllMembers);
            if (field is not null)
            {
                value = field.GetValue(instance);
                return true;
            }
        }
        catch
        {
        }

        value = null;
        return false;
    }

    private static bool WriteMember(Type type, object? instance, string memberName, object? value)
    {
        try
        {
            var property = type.GetProperty(memberName, AllMembers);
            if (property is not null && property.CanWrite)
            {
                property.SetValue(instance, value);
                return true;
            }

            var field = type.GetField(memberName, AllMembers);
            if (field is not null && !field.IsInitOnly)
            {
                field.SetValue(instance, value);
                return true;
            }
        }
        catch
        {
            // Advanced callers can inspect the failure by retrying with their own interop code.
        }

        return false;
    }

    private static bool TryInvokeMember(
        Type type,
        object? instance,
        string methodName,
        object?[] arguments,
        out object? result)
    {
        result = null;
        try
        {
            var methods = type.GetMethods(AllMembers)
                .Where(method => string.Equals(method.Name, methodName, StringComparison.Ordinal))
                .Where(method => method.GetParameters().Length == arguments.Length)
                .OrderBy(method => method.GetParameters().Count(parameter =>
                    parameter.ParameterType == arguments[parameter.Position]?.GetType()))
                .ThenBy(method => method.Name, StringComparer.Ordinal);

            foreach (var method in methods)
            {
                var parameters = method.GetParameters();
                if (parameters.Select((parameter, index) =>
                        IsCompatible(parameter.ParameterType, arguments[index])).All(value => value))
                {
                    result = method.Invoke(instance, arguments);
                    return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private static bool IsCompatible(Type parameterType, object? argument) =>
        argument is null
            ? !parameterType.IsValueType || Nullable.GetUnderlyingType(parameterType) is not null
            : parameterType.IsInstanceOfType(argument);

    private Type? ResolveType(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return null;
        }

        var match = _types.Value.FirstOrDefault(type =>
            string.Equals(type.FullName, fullName, StringComparison.Ordinal));
        if (match is not null)
        {
            return match;
        }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var type = assembly.GetType(fullName, throwOnError: false, ignoreCase: false);
                if (type is not null)
                {
                    return type;
                }
            }
            catch
            {
                // Ignore assemblies that cannot enumerate their types.
            }
        }

        return null;
    }

    private static IReadOnlyList<GameMemberDescriptor> DescribeMembers(Type type)
    {
        var result = new List<GameMemberDescriptor>();

        foreach (var field in type.GetFields(AllMembers))
        {
            result.Add(new GameMemberDescriptor(
                field.Name,
                GameMemberKind.Field,
                field.FieldType.FullName ?? field.FieldType.Name,
                field.IsStatic,
                canRead: true,
                canWrite: !field.IsInitOnly && !field.IsLiteral,
                isObfuscated: IsObfuscated(field.Name)));
        }

        foreach (var property in type.GetProperties(AllMembers))
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            result.Add(new GameMemberDescriptor(
                property.Name,
                GameMemberKind.Property,
                property.PropertyType.FullName ?? property.PropertyType.Name,
                property.GetMethod?.IsStatic == true,
                canRead: property.CanRead,
                canWrite: property.CanWrite,
                isObfuscated: IsObfuscated(property.Name)));
        }

        foreach (var method in type.GetMethods(AllMembers))
        {
            if (method.IsSpecialName || method.Name.StartsWith("<", StringComparison.Ordinal))
            {
                continue;
            }

            result.Add(new GameMemberDescriptor(
                method.Name,
                GameMemberKind.Method,
                method.ReturnType.FullName ?? method.ReturnType.Name,
                method.IsStatic,
                canRead: true,
                canWrite: false,
                isObfuscated: IsObfuscated(method.Name),
                parameterCount: method.GetParameters().Length));
        }

        return result
            .OrderBy(member => member.Kind)
            .ThenBy(member => member.Name, StringComparer.Ordinal)
            .ThenBy(member => member.ParameterCount)
            .ToList();
    }

    private static GameTypeDescriptor ToTypeDescriptor(Type type) =>
        new(
            type.FullName ?? type.Name,
            type.Name,
            type.Assembly.GetName().Name ?? string.Empty,
            type.BaseType?.FullName,
            type.IsValueType,
            type.IsEnum,
            IsObfuscated(type.Name));

    private static RawGameObjectRef Wrap(object value, string? fullName = null) =>
        new(
            fullName ?? value.GetType().FullName ?? value.GetType().Name,
            GetNativeTypeName(value),
            value is Il2CppObjectBase interop ? interop.Pointer.ToInt64() : 0,
            value);

    private static string GetNativeTypeName(object value)
    {
        try
        {
            if (value is not Il2CppObjectBase interop)
            {
                return value.GetType().Name;
            }

            var classPointer = IL2CPP.il2cpp_object_get_class(interop.Pointer);
            var namePointer = IL2CPP.il2cpp_class_get_name(classPointer);
            return Marshal.PtrToStringAnsi(namePointer) ?? value.GetType().Name;
        }
        catch
        {
            return value.GetType().Name;
        }
    }

    private static bool IsObfuscated(string name) =>
        name.Contains('$', StringComparison.Ordinal) || ObfuscatedName.IsMatch(name);

    private static bool IsAssemblyCSharp(Type type) =>
        string.Equals(type.Assembly.GetName().Name, "Assembly-CSharp", StringComparison.Ordinal);

    private static IReadOnlyList<Type> LoadGameTypes()
    {
        var result = new List<Type>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = assembly.GetName().Name ?? string.Empty;
            if (!string.Equals(name, "Assembly-CSharp", StringComparison.Ordinal) &&
                !name.StartsWith("UnityEngine", StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                result.AddRange(assembly.GetTypes());
            }
            catch (ReflectionTypeLoadException exception)
            {
                result.AddRange(exception.Types.Where(type => type is not null).Cast<Type>());
            }
            catch
            {
                // Ignore assemblies that cannot enumerate their types.
            }
        }

        return result
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();
    }
}
