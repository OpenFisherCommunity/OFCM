#if !PLAYER
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Rf4.Ofcm.Core;

internal static class AuthorTools
{
    public static int Execute(string[] args)
    {
        if (args[0] == "check") return Check(args);
        if (args[0] == "new") return CreateProject(args);
        var build = args[0] == "build";
        var flags = args.Skip(3).ToArray();
        if (args.Length < 3 || args[1].StartsWith("--") || args[2].StartsWith("--") ||
            flags.Distinct().Count() != flags.Length || flags.Any(f => f is not ("--json" or "--hub-compatible")))
        {
            Console.Error.WriteLine(build
                ? "Usage: build <project-directory|project.csproj> <output.zip> [--hub-compatible] [--json]"
                : "Usage: pack <staged-mod-directory> <output.zip> [--hub-compatible] [--json]");
            return 2;
        }
        var json = flags.Contains("--json");
        var hub = flags.Contains("--hub-compatible");
        try
        {
            var root = Path.GetFullPath(args[1]);
            var output = Path.GetFullPath(args[2]);
            if (!Path.GetExtension(output).Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(Path.GetDirectoryName(output)) || Path.Exists(output))
                throw new ArgumentException("Choose a new .zip in an existing directory.");
            if (!build && !hub) return Pack(root, output, json);

            var stage = Directory.CreateTempSubdirectory("ofcm-build-");
            try
            {
                if (build) ManagedBuild.Compile(root, stage.FullName);
                else
                {
                    CheckOutput(root, output);
                    foreach (var file in Inspect(root).Files)
                    {
                        var target = Path.Combine(stage.FullName, file);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(Path.Combine(root, file), target);
                    }
                }
                if (!hub) return Pack(stage.FullName, output, json);
                var staged = Inspect(stage.FullName);
                if (staged.Files.Overlaps(["ofcm-signature.json", "mod.json.sig", "mod.sig"]))
                    throw new InvalidDataException("Export the unsigned package first, then sign the final files.");
                var expanded = HubExport.Materialize(staged.Mod);
                return Pack(stage.FullName, output, json, expanded);
            }
            finally
            {
                try { stage.Delete(recursive: true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // A locked temporary file must not turn a published ZIP into a second JSON result.
                    Console.Error.WriteLine($"Warning: cannot remove {stage.FullName}: {e.Message}");
                }
            }
        }
        catch (Exception error) when (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { schema = 1, ok = false, error = error.Message }));
            return 1;
        }
    }

    private static void CheckOutput(string root, string output)
    {
        var relative = Path.GetRelativePath(root, output);
        if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Choose a .zip outside the staged directory.");
        }
    }

    private static int Pack(string root, string output, bool json, int? expanded = null)
    {
        CheckOutput(root, output);
        var package = Inspect(root);
        if (expanded != null && (package.Bytes > ModArchive.MaxUnpackedBytes || package.Files.Count > ModArchive.MaxEntries))
            throw new InvalidDataException("RF4 Hub accepts at most 8192 files and 2 GiB unpacked.");
        var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        long zipBytes;
        string? sha256 = null;
        try
        {
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                foreach (var file in package.Files.Order(StringComparer.Ordinal))
                    zip.CreateEntryFromFile(Path.Combine(root, file), file);
            }
            zipBytes = new FileInfo(temporary).Length;
            if (expanded != null && zipBytes > ModArchive.MaxZipBytes)
                throw new InvalidDataException("RF4 Hub accepts ZIPs up to 1 GiB.");
            if (json)
            {
                using var stream = File.OpenRead(temporary);
                sha256 = Convert.ToHexStringLower(SHA256.HashData(stream));
            }
            File.Move(temporary, output);
        }
        finally
        {
            File.Delete(temporary);
        }
        if (zipBytes > ModArchive.MaxZipBytes)
            package.Warnings.Add("ZIP exceeds the server Web Manager limit of 1 GiB. Use directory deployment.");
        if (json)
        {
            WriteReport(package, zipBytes, sha256, output, expanded);
            return 0;
        }
        foreach (var warning in package.Warnings) Console.Error.WriteLine($"Warning: {warning}");
        if (expanded != null) Console.WriteLine($"Hub export: {expanded} generated IDs.");
        Console.WriteLine($"Packed {package.Mod.Id} {package.Mod.Version}: {package.Files.Count} files -> {output}");
        return 0;
    }

    private static int CreateProject(string[] args)
    {
        if (args.Length != 3 && !(args.Length == 5 && args[3] == "--template" && args[4] is "managed" or "declarative"))
        {
            Console.Error.WriteLine("Usage: new <id> <directory> [--template managed|declarative]");
            return 2;
        }
        if (!ManifestValidation.IsValidModId(args[1])) throw new ArgumentException("Invalid mod id.");
        var kind = args.Length == 5 ? args[4] : "managed";
        var templates = Path.Combine(AppContext.BaseDirectory, "..", "templates");
        var template = Path.Combine(templates, kind);
        var files = kind == "managed"
            ? new[] { "mod.json", "Starter.cs", "Starter.csproj" }
            : new[] { "mod.json", "shared/content.json" };
        var inputs = files.ToDictionary(file => file, file => File.ReadAllText(Path.Combine(template, file)));
        inputs["LICENSE"] = File.ReadAllText(Path.Combine(templates, "LICENSE"));
        var target = Directory.CreateDirectory(args[2]);
        if (target.EnumerateFileSystemInfos().Any()) throw new IOException("Choose an empty directory.");
        foreach (var (file, text) in inputs)
        {
            var path = Path.Combine(target.FullName, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text.Replace("community.example.starter", args[1]));
        }
        Console.WriteLine(kind == "managed"
            ? $"Run ofcm-dev build \"{target.FullName}\" {args[1]}.zip."
            : $"Edit shared/content.json and run ofcm-dev check \"{target.FullName}\".");
        return 0;
    }

    private sealed record Package(ModManifest Mod, HashSet<string> Files, long Bytes, int DeclaredContent,
        Dictionary<string, string> Digests, List<string> Warnings);

    private static void WriteReport(Package package, long? zipBytes, string? sha256, string? output = null, int? expanded = null)
    {
        var mod = package.Mod;
        var report = JsonSerializer.SerializeToNode(new
        {
            schema = 1, ok = true, id = mod.Id, version = mod.Version, apiVersion = mod.ApiVersion,
            gameVersion = mod.GameVersion, dependencies = mod.Dependencies, loadAfter = mod.LoadAfter,
            clientRuntime = mod.Client is { Enabled: true } ? mod.Runtime : null,
            requiredClientFiles = mod.Client?.RequiredFiles ?? [],
            serverRuntime = mod.Server is { Enabled: true } ? mod.Server.Runtime : null,
            fileCount = package.Files.Count, unpackedBytes = package.Bytes, output, zipBytes, sha256,
            declaredClientContent = package.DeclaredContent, requiresNativePreparation = mod.Native != null,
            digests = package.Digests, warnings = package.Warnings
        })!;
        if (expanded != null) report["export"] = JsonSerializer.SerializeToNode(new { expandedIds = expanded.Value });
        Console.WriteLine(report.ToJsonString());
    }

    private static int Check(string[] args)
    {
        static int Usage()
        {
            Console.Error.WriteLine("Usage: check <staged-mod-directory|mod.zip> [--sha256 <zip-hash>] [--json]");
            return 2;
        }
        if (args.Length < 2 || args[1].StartsWith("--")) return Usage();
        var json = false;
        string? expected = null;
        for (var i = 2; i < args.Length; i++)
        {
            if (args[i] == "--json" && !json) json = true;
            else if (args[i] == "--sha256" && expected == null && i + 1 < args.Length)
            {
                expected = args[++i];
                if (expected.Length != 64 || !expected.All(char.IsAsciiHexDigit)) return Usage();
            }
            else return Usage();
        }

        try
        {
            var input = Path.GetFullPath(args[1]);
            Package package;
            long? zipBytes = null;
            string? sha256 = null;
            if (Directory.Exists(input))
            {
                if (expected != null) return Usage();
                package = Inspect(input);
            }
            else
            {
                if (!Path.GetExtension(input).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Expected a staged Mod directory or a .zip file.");
                var stage = Directory.CreateTempSubdirectory("ofcm-check-");
                try
                {
                    (zipBytes, sha256) = ModArchive.Extract(input, stage.FullName, expected);
                    package = Inspect(stage.FullName);
                }
                finally
                {
                    stage.Delete(recursive: true);
                }
            }
            var mod = package.Mod;
            if (json)
            {
                WriteReport(package, zipBytes, sha256);
            }
            else
            {
                Console.WriteLine($"OK {mod.Id} {mod.Version}: {package.Files.Count} files, {package.Bytes} bytes");
                if (sha256 != null) Console.WriteLine($"ZIP SHA-256: {sha256}");
                foreach (var pair in package.Digests) Console.WriteLine($"{pair.Key}: {pair.Value}");
                foreach (var warning in package.Warnings) Console.Error.WriteLine($"Warning: {warning}");
            }
            return 0;
        }
        catch (Exception error) when (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { schema = 1, ok = false, error = error.Message }));
            return 1;
        }
    }

    private static Package Inspect(string root)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var item in new DirectoryInfo(root).EnumerateFileSystemInfos("*", options))
        {
            var path = Path.GetRelativePath(root, item.FullName).Replace('\\', '/');
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint) || item.Name.StartsWith('.') ||
                item.Name.ToLowerInvariant() is "bin" or "obj" or "config.yaml" or "gameassembly.dll" or "global-metadata.dat"
                    or "rf4.ofcm.api.dll" or "rf4.ofcm.core.dll" or "rf4.ofcm.bepinex.dll" or "0harmony.dll"
                    or "ofcm.exe" or "ofcm.dll" or "rf4.ofcm.cli.exe" or "rf4.ofcm.cli.dll"
                    or "ofcm-dev.exe" or "ofcm-dev.dll" or "ofcm-sign.exe" or "check-server.exe" ||
                item.Extension.ToLowerInvariant() is ".cs" or ".csproj" or ".pdb" or ".pem" or ".key" or ".pfx" or ".p12" ||
                (item.Name.Equals("mod.json", StringComparison.OrdinalIgnoreCase) && path != "mod.json"))
            {
                throw new InvalidDataException($"Remove from staged mod: {path}");
            }
            if (item is FileInfo file)
            {
                if (!files.Add(path)) throw new InvalidDataException($"Duplicate path: {path}");
                bytes += file.Length;
            }
        }
        var mod = ManifestLoader.LoadFromDirectory(root);
        IEnumerable<string?> required = new[] { mod.EntryAssembly, mod.NativeEntry, mod.Server?.Entry, mod.Shared?.ContractFile };
        required = required.Concat(mod.Client?.RequiredFiles ?? []).Concat(mod.ContentFiles).Concat(mod.Server?.ContentFiles ?? [])
            .Concat(mod.Shared?.Files ?? []).Concat(mod.Native?.Files.Where(f => f.Required).Select(f => f.Source) ?? [])
            .Concat(mod.Native?.Files.Where(f => f.Required).SelectMany(f => f.Variants.Select(v => v.Source)) ?? [])
            .Concat(mod.Native?.ManagedScenes.Select(f => f.Source) ?? []);
        foreach (var file in required)
        {
            if (!string.IsNullOrWhiteSpace(file) && !files.Contains(file.Replace('\\', '/')))
                throw new FileNotFoundException($"Missing manifest input: {file}");
        }
        var count = DeclaredContentValidator.Validate(mod, mod.GameVersion is "4.0.25034" or "*" ? "2022.3.62f3" : null);
        var digests = mod.Server is { Enabled: true } || mod.Shared != null
            ? InspectServer(root) : new Dictionary<string, string>();
        if (mod.Shared != null &&
            (!digests.TryGetValue("contractHash", out var serverHash) ||
             !string.Equals(serverHash, ContractHasher.ComputeContractHash(mod), StringComparison.Ordinal)))
        {
            throw new InvalidDataException("Client and server shared contract hashes disagree. Check shared file names and contractVersion.");
        }

        var warnings = new List<string>();
        if (files.Count > ModArchive.MaxEntries || bytes > ModArchive.MaxUnpackedBytes)
            warnings.Add("Exceeds the server Web Manager limit (8192 files, 2 GiB unpacked). Use directory deployment.");
        if (mod.Native?.Files.Any(file => file.Mode == "qdp") == true)
            warnings.Add("QDP output must be verified against the matching game baseline before launch.");
        return new(mod, files, bytes, count, digests, warnings);
    }

    // Invoke only the SDK's own helper, never a program supplied by the Mod.
    private static Dictionary<string, string> InspectServer(string root)
    {
        var helper = Path.Combine(AppContext.BaseDirectory, "internal", "check-server.exe");
        if (!File.Exists(helper)) throw new FileNotFoundException("Use the complete SDK with bin/internal/check-server.exe.");
        var start = new ProcessStartInfo(helper)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            ArgumentList = { root }
        };
        using var process = Process.Start(start) ?? throw new IOException("Cannot start the SDK server checker.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidDataException(stderr.GetAwaiter().GetResult().Trim());
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stdout.GetAwaiter().GetResult())
            ?? throw new InvalidDataException("Missing SDK server report.");
    }
}
#endif
