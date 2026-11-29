namespace Rf4.Ofcm.Core;

public static class ModControlFile
{
    public const string FileName = ".ofcm-disabled";

    // 控制文件的历史文件名（OFCM 更名前）。与服务端一致：读取时兼容，
    // 下一次成功写入后迁移进当前文件并删除。
    public const string LegacyFileName = ".for" + "ge-disabled";

    public static IReadOnlySet<string> LoadDisabledModIds(string modsDirectory)
    {
        var root = Path.GetFullPath(modsDirectory);
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in new[] { FileName, LegacyFileName })
        {
            foreach (var line in ReadDisabledLines(Path.Combine(root, name)))
            {
                if (ManifestValidation.IsValidModId(line))
                {
                    result.Add(line);
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> ReadDisabledLines(string path)
    {
        if (!File.Exists(path))
        {
            yield break;
        }

        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
            {
                yield return line;
            }
        }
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
        }
        else
        {
            var tempPath = path + ".tmp";
            File.WriteAllLines(
                tempPath,
                new[] { "# OFCM disabled mods; one mod id per line." }
                    .Concat(disabled.OrderBy(id => id, StringComparer.Ordinal)));
            File.Move(tempPath, path, overwrite: true);
        }

        var legacyPath = Path.Combine(root, LegacyFileName);
        if (File.Exists(legacyPath))
        {
            File.Delete(legacyPath);
        }
    }
}
