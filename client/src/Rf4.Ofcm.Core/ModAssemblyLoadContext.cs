using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class ModAssemblyLoadContext : AssemblyLoadContext
{
    private readonly string _modDirectory;
    private readonly string[] _managedDirectories;
    private readonly string[] _nativeDirectories;
    private readonly AssemblyDependencyResolver? _dependencyResolver;
    private readonly IReadOnlyDictionary<string, Assembly> _sharedAssemblies;

    public ModAssemblyLoadContext(
        string modId,
        string modDirectory,
        string componentPath,
        IEnumerable<string>? libraryPaths = null,
        IEnumerable<string>? nativeLibraryPaths = null,
        IEnumerable<Assembly>? sharedAssemblies = null)
        : base($"RF4.Ofcm/{modId}", isCollectible: false)
    {
        _modDirectory = Path.GetFullPath(modDirectory);
        _managedDirectories = ResolveSearchDirectories(_modDirectory, libraryPaths);
        _nativeDirectories = ResolveSearchDirectories(_modDirectory, nativeLibraryPaths);
        try
        {
            _dependencyResolver = new AssemblyDependencyResolver(componentPath);
        }
        catch (Exception)
        {
            // IL2CPP hosts do not initialize the .NET corehost, so the native dependency
            // resolver can reject an otherwise valid mod. Directory probing below remains
            // the portable fallback used by BepInEx and rf4mock.
        }
        _sharedAssemblies = (sharedAssemblies ?? Array.Empty<Assembly>())
            .Where(assembly => !string.IsNullOrWhiteSpace(assembly.GetName().Name))
            .GroupBy(assembly => assembly.GetName().Name!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not null &&
            _sharedAssemblies.TryGetValue(assemblyName.Name, out var sharedAssembly))
        {
            return sharedAssembly;
        }

        var dependencyPath = _dependencyResolver?.ResolveAssemblyToPath(assemblyName);
        if (!string.IsNullOrWhiteSpace(dependencyPath) && File.Exists(dependencyPath))
        {
            return LoadFromAssemblyPath(dependencyPath);
        }

        if (assemblyName.Name is null)
        {
            return null;
        }

        foreach (var directory in _managedDirectories)
        {
            var candidate = Path.Combine(directory, assemblyName.Name + ".dll");
            if (File.Exists(candidate))
            {
                return LoadFromAssemblyPath(candidate);
            }
        }

        return null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var dependencyPath = _dependencyResolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (!string.IsNullOrWhiteSpace(dependencyPath) && File.Exists(dependencyPath))
        {
            return LoadUnmanagedDllFromPath(dependencyPath);
        }

        foreach (var directory in _nativeDirectories)
        {
            foreach (var candidateName in NativeCandidateNames(unmanagedDllName))
            {
                var candidate = Path.Combine(directory, candidateName);
                if (File.Exists(candidate))
                {
                    return LoadUnmanagedDllFromPath(candidate);
                }
            }
        }

        return IntPtr.Zero;
    }

    private static string[] ResolveSearchDirectories(string modDirectory, IEnumerable<string>? relativePaths)
    {
        var root = Path.GetFullPath(modDirectory);
        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                         Path.DirectorySeparatorChar;
        var result = new List<string> { root };
        foreach (var relativePath in relativePaths ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                continue;
            }

            var directory = Path.GetFullPath(Path.Combine(root, relativePath));
            if (!directory.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Library path escapes the mod directory: {relativePath}");
            }
            if (!Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException($"Library path not found: {relativePath}");
            }
            if (!result.Contains(directory, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(directory);
            }
        }

        return result.ToArray();
    }

    private static IEnumerable<string> NativeCandidateNames(string name)
    {
        yield return name;
        yield return name + ".dll";
        if (!name.StartsWith("lib", StringComparison.Ordinal))
        {
            yield return "lib" + name + ".so";
        }
        yield return name + ".so";
        yield return name + ".dylib";
    }
}

internal static class ModEntryLoader
{
    public static IRf4Mod? LoadInstance(ModManifest manifest, ModContext context)
    {
        if (manifest.Runtime == ModRuntimeKinds.Native)
        {
            return NativeModInstance.Create(manifest, context);
        }
        if (manifest.Runtime is ModRuntimeKinds.Declarative or ModRuntimeKinds.None)
        {
            return null;
        }
        if (manifest.Runtime != ModRuntimeKinds.Managed)
        {
            throw new InvalidOperationException($"Unsupported client runtime: {manifest.Runtime}");
        }
        if (string.IsNullOrWhiteSpace(manifest.EntryAssembly))
        {
            return null;
        }

        var assemblyPath = PathSafety.ResolveExistingFile(
            manifest.DirectoryPath,
            manifest.EntryAssembly,
            "entryAssembly");

        var loadContext = new ModAssemblyLoadContext(
            manifest.Id,
            manifest.DirectoryPath,
            assemblyPath,
            manifest.LibraryPaths,
            manifest.NativeLibraryPaths,
            new[] { typeof(IRf4Mod).Assembly });
        var assembly = loadContext.LoadFromAssemblyPath(assemblyPath);
        var entryTypes = FindEntryTypes(assembly, manifest.EntryType, out var loaderError).ToList();

        if (entryTypes.Count == 0)
        {
            var requested = string.IsNullOrWhiteSpace(manifest.EntryType) ? "" : $" matching '{manifest.EntryType}'";
            var details = loaderError == null ? "" : $" Type loading was incomplete: {loaderError.Message}";
            throw new InvalidOperationException(
                $"No concrete {nameof(IRf4Mod)} implementation{requested} found in '{manifest.EntryAssembly}'.{details}",
                loaderError);
        }

        if (entryTypes.Count > 1)
        {
            throw new InvalidOperationException(
                $"Multiple {nameof(IRf4Mod)} implementations found in '{manifest.EntryAssembly}': " +
                string.Join(", ", entryTypes.Select(type => type.FullName)));
        }

        try
        {
            var instance = Activator.CreateInstance(entryTypes[0]) as IRf4Mod;
            if (instance is null)
            {
                throw new InvalidOperationException(
                    $"Entry type '{entryTypes[0].FullName}' does not implement {nameof(IRf4Mod)}.");
            }

            return instance;
        }
        catch (MissingMethodException exception)
        {
            throw new InvalidOperationException(
                $"Entry type '{entryTypes[0].FullName}' requires a public parameterless constructor.",
                exception);
        }
    }

    private static IEnumerable<Type> FindEntryTypes(Assembly assembly, string? requestedType, out Exception? loaderError)
    {
        loaderError = null;
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            // Optional integrations may be absent while the requested entry still loads.
            loaderError = exception.LoaderExceptions.FirstOrDefault(error => error != null) ?? exception;
            types = exception.Types.Where(type => type is not null).Cast<Type>().ToArray();
        }

        return MatchEntries(types, requestedType);
    }

    private static IEnumerable<Type> MatchEntries(IEnumerable<Type> types, string? requestedType)
    {
        foreach (var type in types)
        {
            if (!type.IsClass || type.IsAbstract || !typeof(IRf4Mod).IsAssignableFrom(type))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(requestedType) ||
                string.Equals(type.FullName, requestedType, StringComparison.Ordinal) ||
                string.Equals(type.Name, requestedType, StringComparison.Ordinal))
            {
                yield return type;
            }
        }
    }
}
