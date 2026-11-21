namespace Rf4.Ofcm.Core;

public static class ModControlFile
{
    public const string FileName = ".ofcm-disabled";

    public static IReadOnlySet<string> LoadDisabledModIds(string modsDirectory)
    {
        var path = Path.Combine(Path.GetFullPath(modsDirectory), FileName);
        if (!File.Exists(path))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            if (ManifestValidation.IsValidModId(line))
            {
                result.Add(line);
            }
        }

        return result;
    }

    public static void SetEnabled(string modsDirectory, string modId, bool enabled)
    {
        if (!ManifestValidation.IsValidModId(modId))
        {
            throw new ArgumentException($"Invalid mod id: {modId}", nameof(modId));
        }

        var root = Path.GetFullPath(modsDirectory);
        Directory.CreateDirectory(root);
        var disabled = new HashSet<string>(LoadDisabledModIds(root), StringComparer.Ordinal);
        if (enabled)
        {
            disabled.Remove(modId);
        }
        else
        {
            disabled.Add(modId);
        }

        var path = Path.Combine(root, FileName);
        if (disabled.Count == 0)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return;
        }

        var tempPath = path + ".tmp";
        File.WriteAllLines(
            tempPath,
            new[] { "# OFCM disabled mods; one mod id per line." }
                .Concat(disabled.OrderBy(id => id, StringComparer.Ordinal)));
        File.Move(tempPath, path, overwrite: true);
    }
}
