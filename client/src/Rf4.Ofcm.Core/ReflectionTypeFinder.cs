using System.Reflection;

namespace Rf4.Ofcm.Core;

internal static class ReflectionTypeFinder
{
    public static Type? Find(string fullName, string? preferredAssemblyName = null)
    {
        var match = FindInLoadedAssemblies(fullName);
        if (match is not null || string.IsNullOrWhiteSpace(preferredAssemblyName))
        {
            return match;
        }

        try
        {
            var assembly = Assembly.Load(new AssemblyName(preferredAssemblyName));
            return FindInAssembly(assembly, fullName);
        }
        catch
        {
            return null;
        }
    }

    private static Type? FindInLoadedAssemblies(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var match = FindInAssembly(assembly, fullName);
            if (match is not null)
            {
                return match;
            }
        }

        return null;
    }

    private static Type? FindInAssembly(Assembly assembly, string fullName)
    {
        try
        {
            var direct = assembly.GetType(fullName, throwOnError: false, ignoreCase: false);
            if (direct is not null)
            {
                return direct;
            }
        }
        catch
        {
            // Fall through to a defensive full scan.
        }

        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = exception.Types.Where(type => type is not null).Cast<Type>().ToArray();
        }
        catch
        {
            return null;
        }

        return types.FirstOrDefault(type =>
            string.Equals(type.FullName, fullName, StringComparison.Ordinal));
    }
}
