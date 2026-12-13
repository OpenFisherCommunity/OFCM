#if !PLAYER
using System.IO.Compression;
using Rf4.Ofcm.Core;

internal static class AuthorTools
{
    public static int Execute(string[] args)
    {
        if (args.Length != 3) throw new ArgumentException("Expected new <id> <directory> or pack <directory> <output.zip>");
        if (args[0] == "new")
        {
            if (!ManifestValidation.IsValidModId(args[1])) throw new ArgumentException("Invalid mod id.");
            var target = Directory.CreateDirectory(args[2]);
            if (target.EnumerateFileSystemInfos().Any()) throw new IOException("Choose an empty directory.");
            var template = Path.Combine(AppContext.BaseDirectory, "..", "templates", "managed");
            foreach (var file in Directory.GetFiles(template))
            {
                File.WriteAllText(Path.Combine(target.FullName, Path.GetFileName(file)),
                    File.ReadAllText(file).Replace("community.example.starter", args[1]));
            }
            Console.WriteLine($"Build {target.FullName} with -p:OfcmSdkRoot=<sdk-directory>.");
            return 0;
        }

        var root = Path.GetFullPath(args[1]);
        var output = Path.GetFullPath(args[2]);
        if (!Path.GetExtension(output).Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
            output.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Choose a .zip outside the staged directory.");
        }
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var item in new DirectoryInfo(root).EnumerateFileSystemInfos("*", options))
        {
            var path = Path.GetRelativePath(root, item.FullName).Replace('\\', '/');
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint) || item.Name.StartsWith('.') ||
                item.Name.ToLowerInvariant() is "bin" or "obj" or "config.yaml" or "gameassembly.dll" or "global-metadata.dat"
                    or "rf4.ofcm.api.dll" or "rf4.ofcm.core.dll" or "rf4.ofcm.bepinex.dll" or "0harmony.dll" ||
                item.Extension.ToLowerInvariant() is ".cs" or ".csproj" or ".pdb" or ".pem" or ".key" or ".pfx" or ".p12" ||
                (item.Name.Equals("mod.json", StringComparison.OrdinalIgnoreCase) && path != "mod.json"))
            {
                throw new InvalidDataException($"Remove from staged mod: {path}");
            }
            if (item is FileInfo && !files.Add(path)) throw new InvalidDataException($"Duplicate path: {path}");
        }
        var mod = ManifestLoader.LoadFromDirectory(root);
        IEnumerable<string?> required = new[] { mod.EntryAssembly, mod.NativeEntry, mod.Server?.Entry, mod.Shared?.ContractFile };
        required = required.Concat(mod.ContentFiles).Concat(mod.Server?.ContentFiles ?? [])
            .Concat(mod.Shared?.Files ?? []).Concat(mod.Native?.Files.Where(f => f.Required).Select(f => f.Source) ?? [])
            .Concat(mod.Native?.ManagedScenes.Select(f => f.Source) ?? []);
        foreach (var file in required)
        {
            if (!string.IsNullOrWhiteSpace(file) && !files.Contains(file.Replace('\\', '/')))
                throw new FileNotFoundException($"Missing manifest input: {file}");
        }
        if (mod.Server?.ConfigWireDirectory is { Length: > 0 } wire &&
            !files.Contains(wire.Replace('\\', '/').TrimEnd('/') + "/index.json"))
            throw new FileNotFoundException($"Missing config wire index: {wire}");

        var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                foreach (var file in files.Order(StringComparer.Ordinal))
                    zip.CreateEntryFromFile(Path.Combine(root, file), file);
            }
            File.Move(temporary, output);
        }
        finally
        {
            File.Delete(temporary);
        }
        Console.WriteLine($"Packed {mod.Id} {mod.Version}: {files.Count} files -> {output}");
        return 0;
    }
}
#endif
