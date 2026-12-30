namespace Rf4.Ofcm.BepInEx;

internal static class LoadedTypes
{
    internal static Type? Find(string fullName)
    {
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
                // Ignore dynamic or partially loaded assemblies.
            }
        }

        return null;
    }
}
