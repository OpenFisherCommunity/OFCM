using System.Text.Json;

namespace Rf4.Ofcm.Core;

public sealed class ManifestException : Exception
{
    public ManifestException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

public static class ManifestLoader
{
    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    public static ModManifest LoadFromDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("Directory is required.", nameof(directory));
        }

        return LoadFromFile(Path.Combine(Path.GetFullPath(directory), "mod.json"));
    }

    public static ModManifest LoadFromFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new ManifestException($"Manifest not found: {path}");
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream, JsonOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new ManifestException("Manifest root must be a JSON object.");
            }

            var client = ReadClientPart(root);
            var contentFiles = DistinctStrings(
                StringArray(root, "contentFiles"),
                client?.ContentFiles ?? Array.Empty<string>());
            var capabilities = DistinctStrings(
                StringArray(root, "capabilities"),
                client?.Capabilities ?? Array.Empty<string>());
            var entryAssembly = client?.Entry ?? OptionalString(root, "entryAssembly");
            var entryType = client?.EntryType ?? OptionalString(root, "entryType");
            var nativeEntry = client?.NativeEntry ?? OptionalString(root, "nativeEntry");
            var runtime = NormalizeRuntime(
                client is not null && !string.Equals(client.Runtime, "auto", StringComparison.OrdinalIgnoreCase)
                    ? client.Runtime
                    : OptionalString(root, "runtime"),
                entryAssembly,
                nativeEntry,
                contentFiles.Count);
            var hooks = client?.Hooks ?? ReadHooks(root);
            var normalizedClient = new ClientModManifest
            {
                Enabled = client?.Enabled ?? true,
                Runtime = runtime,
                Entry = entryAssembly,
                EntryType = entryType,
                ContentProvider = client?.ContentProvider,
                NativeEntry = nativeEntry,
                ContentFiles = contentFiles,
                RequiredFiles = client?.RequiredFiles ?? Array.Empty<string>(),
                Capabilities = capabilities,
                Hooks = hooks,
                Native = client?.Native
            };
            var manifest = new ModManifest
            {
                Id = RequiredString(root, "id"),
                Name = OptionalString(root, "name") ?? RequiredString(root, "id"),
                Version = RequiredString(root, "version"),
                ApiVersion = OptionalString(root, "apiVersion") ?? "0.1.0",
                RequiresRuntime = ReadRequirements(root),
                GameVersion = OptionalString(root, "gameVersion") ?? "*",
                Scope = (OptionalString(root, "scope") ?? ModScopes.Player).ToLowerInvariant(),
                Runtime = runtime,
                Enabled = OptionalBool(root, "enabled") ?? true,
                EntryAssembly = entryAssembly,
                EntryType = entryType,
                NativeEntry = nativeEntry,
                Hooks = hooks,
                Client = normalizedClient,
                Native = client?.Native,
                Dependencies = StringArray(root, "dependencies"),
                LoadAfter = StringArray(root, "loadAfter"),
                ContentFiles = contentFiles,
                LibraryPaths = StringArray(root, "libraryPaths"),
                NativeLibraryPaths = StringArray(root, "nativeLibraryPaths"),
                Capabilities = capabilities,
                Settings = StringDictionary(root, "settings"),
                Server = ReadServerPart(root),
                Shared = ReadSharedPart(root),
                DirectoryPath = Path.GetDirectoryName(Path.GetFullPath(path))!,
                ManifestPath = Path.GetFullPath(path)
            };

            Validate(manifest);
            return manifest;
        }
        catch (ManifestException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new ManifestException($"Unable to parse manifest '{path}': {exception.Message}", exception);
        }
    }

    private static ClientModManifest? ReadClientPart(JsonElement root)
    {
        if (!root.TryGetProperty("client", out var client) || client.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (client.ValueKind != JsonValueKind.Object)
        {
            throw new ManifestException("'client' must be an object.");
        }
        return new ClientModManifest
        {
            Enabled = OptionalBool(client, "enabled") ?? true,
            Runtime = (OptionalString(client, "runtime") ?? "auto").ToLowerInvariant(),
            Entry = OptionalString(client, "entry"),
            EntryType = OptionalString(client, "entryType"),
            ContentProvider = OptionalString(client, "contentProvider"),
            NativeEntry = OptionalString(client, "nativeEntry"),
            ContentFiles = StringArray(client, "contentFiles"),
            RequiredFiles = ReadRequiredFiles(client),
            Capabilities = StringArray(client, "capabilities"),
            Hooks = ReadHooks(client),
            Native = ReadNativeClientPart(client)
        };
    }

    private static IReadOnlyList<string> ReadRequiredFiles(JsonElement client)
    {
        if (!client.TryGetProperty("requiredFiles", out var files))
            return Array.Empty<string>();
        if (files.ValueKind != JsonValueKind.Array)
            throw new ManifestException("client.requiredFiles must be an array of relative file paths.");

        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in files.EnumerateArray())
        {
            var path = item.ValueKind == JsonValueKind.String ? item.GetString()!.Replace('\\', '/') : "";
            if (path.Any(char.IsControl) || path.IndexOfAny("<>:\"|?*".ToCharArray()) >= 0 ||
                path.Split('/').Any(part => part.Length == 0 || part.EndsWith('.') || part != part.Trim()))
                throw new ManifestException($"Invalid client.requiredFiles path: '{path}'.");
            if (!seen.Add(path))
                throw new ManifestException($"Duplicate client.requiredFiles path: '{path}'.");
            paths.Add(path);
        }
        return paths;
    }

    private static NativeClientManifest? ReadNativeClientPart(JsonElement client)
    {
        if (!client.TryGetProperty("native", out var native) || native.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (native.ValueKind != JsonValueKind.Object)
        {
            throw new ManifestException("'client.native' must be an object.");
        }

        var files = new List<NativeClientFile>();
        if (native.TryGetProperty("files", out var fileArray) && fileArray.ValueKind != JsonValueKind.Null)
        {
            if (fileArray.ValueKind != JsonValueKind.Array)
            {
                throw new ManifestException("'client.native.files' must be an array.");
            }
            foreach (var item in fileArray.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new ManifestException("Each client.native.files entry must be an object.");
                }
                var variants = new List<NativePatchVariant>();
                if (item.TryGetProperty("variants", out var choices))
                {
                    if (choices.ValueKind != JsonValueKind.Array)
                        throw new ManifestException("client.native.files.variants must be an array.");
                    foreach (var choice in choices.EnumerateArray())
                    {
                        if (choice.ValueKind != JsonValueKind.Object)
                            throw new ManifestException("Each native patch variant must be an object.");
                        variants.Add(new NativePatchVariant(RequiredString(choice, "source"),
                            RequiredString(choice, "baseSha256"), RequiredString(choice, "targetSha256")));
                    }
                }
                files.Add(new NativeClientFile
                {
                    Variants = variants,
                    Merge = OptionalString(item, "merge"),
                    Id = OptionalString(item, "id") ?? string.Empty,
                    Path = OptionalString(item, "path") ?? string.Empty,
                    Source = OptionalString(item, "source") ?? string.Empty,
                    Mode = (OptionalString(item, "mode") ?? "copy").ToLowerInvariant(),
                    BaseSha256 = OptionalString(item, "baseSha256"),
                    TargetSha256 = OptionalString(item, "targetSha256") ?? string.Empty,
                    Backup = OptionalBool(item, "backup") ?? true,
                    Required = OptionalBool(item, "required") ?? true
                });
            }
        }

        var buildScenes = new List<NativeBuildScene>();
        if (native.TryGetProperty("buildScenes", out var sceneArray) && sceneArray.ValueKind != JsonValueKind.Null)
        {
            if (sceneArray.ValueKind != JsonValueKind.Array)
            {
                throw new ManifestException("'client.native.buildScenes' must be an array.");
            }
            foreach (var item in sceneArray.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new ManifestException("Each client.native.buildScenes entry must be an object.");
                }
                buildScenes.Add(new NativeBuildScene
                {
                    SceneName = OptionalString(item, "sceneName") ?? string.Empty,
                    SceneAssetPath = OptionalString(item, "sceneAssetPath") ?? string.Empty,
                    SceneBuildIndex = OptionalInt(item, "sceneBuildIndex") ?? -1,
                    SceneFile = OptionalString(item, "sceneFile") ?? string.Empty
                });
            }
        }

        var managedScenes = new List<NativeManagedScene>();
        if (native.TryGetProperty("managedScenes", out var managedArray) && managedArray.ValueKind != JsonValueKind.Null)
        {
            if (managedArray.ValueKind != JsonValueKind.Array)
            {
                throw new ManifestException("'client.native.managedScenes' must be an array.");
            }
            foreach (var item in managedArray.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new ManifestException("Each client.native.managedScenes entry must be an object.");
                }
                managedScenes.Add(new NativeManagedScene
                {
                    SceneName = OptionalString(item, "sceneName") ?? string.Empty,
                    SceneAssetPath = OptionalString(item, "sceneAssetPath") ?? string.Empty,
                    Source = OptionalString(item, "source") ?? string.Empty
                });
            }
        }

        NativeBaselineManifest? baseline = null;
        if (native.TryGetProperty("baseline", out var baselineElement) && baselineElement.ValueKind != JsonValueKind.Null)
        {
            if (baselineElement.ValueKind != JsonValueKind.Object)
            {
                throw new ManifestException("'client.native.baseline' must be an object.");
            }
            baseline = new NativeBaselineManifest
            {
                GlobalGameManagersSha256 = OptionalString(baselineElement, "globalgamemanagersSha256")
            };
        }

        return new NativeClientManifest
        {
            Files = files,
            BuildScenes = buildScenes,
            ManagedScenes = managedScenes,
            Baseline = baseline,
            Region = OptionalString(native, "region")
        };
    }

    private static IReadOnlyList<HookDescriptor> ReadHooks(JsonElement root)
    {
        if (!root.TryGetProperty("hooks", out var hooks) || hooks.ValueKind == JsonValueKind.Null)
        {
            return Array.Empty<HookDescriptor>();
        }
        if (hooks.ValueKind != JsonValueKind.Array)
        {
            throw new ManifestException("'hooks' must be an array.");
        }
        var result = new List<HookDescriptor>();
        foreach (var hook in hooks.EnumerateArray())
        {
            if (hook.ValueKind != JsonValueKind.Object)
            {
                throw new ManifestException("Each hook must be an object.");
            }
            result.Add(new HookDescriptor
            {
                Id = OptionalString(hook, "id") ?? string.Empty,
                Module = OptionalString(hook, "module") ?? "GameAssembly.dll",
                Export = OptionalString(hook, "export"),
                Rva = OptionalString(hook, "rva"),
                Pattern = OptionalString(hook, "pattern"),
                Prologue = OptionalString(hook, "prologue"),
                Mode = (OptionalString(hook, "mode") ?? "inline").ToLowerInvariant()
            });
        }
        return result;
    }

    private static string NormalizeRuntime(
        string? runtime,
        string? entryAssembly,
        string? nativeEntry,
        int contentFileCount)
    {
        var value = string.IsNullOrWhiteSpace(runtime) || string.Equals(runtime, "auto", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : runtime.Trim().ToLowerInvariant();
        if (value.Length == 0)
        {
            if (!string.IsNullOrWhiteSpace(entryAssembly))
            {
                return ModRuntimeKinds.Managed;
            }
            if (!string.IsNullOrWhiteSpace(nativeEntry))
            {
                return ModRuntimeKinds.Native;
            }
            return contentFileCount > 0 ? ModRuntimeKinds.Declarative : ModRuntimeKinds.None;
        }
        return value;
    }

    private static IReadOnlyList<string> DistinctStrings(params IEnumerable<string>[] values) =>
        values.SelectMany(value => value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToList();
    private static void Validate(ModManifest manifest)
    {
        if (!ManifestValidation.IsValidModId(manifest.Id))
        {
            throw new ManifestException(
                $"Invalid mod id '{manifest.Id}'. Use lowercase letters, digits, '.', '_' or '-' (3-128 chars).");
        }

        if (!ManifestValidation.TryParseVersion(manifest.Version, out _))
        {
            throw new ManifestException($"Invalid mod version '{manifest.Version}'.");
        }

        if (!ManifestValidation.TryParseVersion(manifest.ApiVersion, out _))
        {
            throw new ManifestException($"Invalid apiVersion '{manifest.ApiVersion}'.");
        }

        if (manifest.Scope is not (ModScopes.Player or ModScopes.Global))
        {
            throw new ManifestException("scope must be 'player' or 'global'.");
        }
        if (manifest.Runtime is not (
                ModRuntimeKinds.None or
                ModRuntimeKinds.Managed or
                ModRuntimeKinds.Native or
                ModRuntimeKinds.Declarative))
        {
            throw new ManifestException("runtime must be 'none', 'managed', 'native' or 'declarative'.");
        }
        ValidateRelativePath(manifest.EntryAssembly, "entryAssembly");
        if (manifest.Client?.ContentProvider is { } provider)
        {
            if (!manifest.Client.Enabled || manifest.Runtime != ModRuntimeKinds.Declarative ||
                manifest.ContentFiles.Count == 0 ||
                manifest.Client.Native != null || !string.IsNullOrEmpty(manifest.EntryType) ||
                manifest.LibraryPaths.Count != 0 || manifest.NativeLibraryPaths.Count != 0)
                throw new ManifestException("client.contentProvider requires declarative content without client code.");
            if (!ManifestValidation.IsValidModId(provider) || provider == manifest.Id ||
                !manifest.Dependencies.Contains(provider, StringComparer.Ordinal))
                throw new ManifestException("client.contentProvider must name a direct dependency.");
        }
        ValidateRelativePath(manifest.NativeEntry, "nativeEntry");
        if (manifest.Runtime == ModRuntimeKinds.Managed && string.IsNullOrWhiteSpace(manifest.EntryAssembly))
        {
            throw new ManifestException("managed runtime requires entryAssembly or client.entry.");
        }
        if (manifest.Runtime == ModRuntimeKinds.Native && string.IsNullOrWhiteSpace(manifest.NativeEntry))
        {
            throw new ManifestException("native runtime requires nativeEntry or client.nativeEntry.");
        }
        if (manifest.Runtime != ModRuntimeKinds.Managed && !string.IsNullOrWhiteSpace(manifest.EntryAssembly))
        {
            throw new ManifestException("entryAssembly is only valid for managed runtime.");
        }
        if (manifest.Runtime != ModRuntimeKinds.Native && !string.IsNullOrWhiteSpace(manifest.NativeEntry))
        {
            throw new ManifestException("nativeEntry is only valid for native runtime.");
        }
        var hookIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hook in manifest.Hooks)
        {
            ValidateHook(hook, hookIds);
        }
        if (manifest.Hooks.Count > 0)
        {
            if (manifest.Runtime != ModRuntimeKinds.Native)
            {
                throw new ManifestException("hooks are only valid for native runtime.");
            }
            if (!manifest.Capabilities.Contains("hook.install", StringComparer.Ordinal))
            {
                throw new ManifestException("native hooks require the 'hook.install' capability.");
            }
        }
        foreach (var contentFile in manifest.ContentFiles)
        {
            ValidateRelativePath(contentFile, "contentFiles");
        }
        foreach (var libraryPath in manifest.LibraryPaths)
        {
            ValidateRelativePath(libraryPath, "libraryPaths");
        }
        foreach (var libraryPath in manifest.NativeLibraryPaths)
        {
            ValidateRelativePath(libraryPath, "nativeLibraryPaths");
        }

        ValidateNativeClient(manifest.Native);

        if (manifest.Capabilities.Count > 64)
        {
            throw new ManifestException("capabilities cannot contain more than 64 entries.");
        }
        var seenCapabilities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var capability in manifest.Capabilities)
        {
            if (string.IsNullOrWhiteSpace(capability) || capability.Length > 128 ||
                capability.Any(character => !(IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-')) ||
                !string.Equals(capability, capability.ToLowerInvariant(), StringComparison.Ordinal))
            {
                throw new ManifestException($"Invalid capability '{capability}'.");
            }
            if (!seenCapabilities.Add(capability))
            {
                throw new ManifestException($"Duplicate capability '{capability}'.");
            }
        }
        if (!string.IsNullOrWhiteSpace(manifest.EntryType) &&
            string.IsNullOrWhiteSpace(manifest.EntryAssembly))
        {
            throw new ManifestException("entryType requires entryAssembly.");
        }

        if (manifest.Server is { } server)
        {
            ValidateRelativePath(server.Entry, "server.entry");
            ValidateRelativePath(server.ConfigWireDirectory, "server.configWireDirectory");
            foreach (var contentFile in server.ContentFiles)
            {
                ValidateRelativePath(contentFile, "server.contentFiles");
            }

            if (server.Runtime is not ("none" or "sidecar"))
            {
                throw new ManifestException("server.runtime must be 'none' or 'sidecar'.");
            }
            if (server.Runtime == "sidecar" && string.IsNullOrWhiteSpace(server.Entry))
            {
                throw new ManifestException("sidecar server runtime requires server.entry.");
            }
            if (server.Runtime != "sidecar" && !string.IsNullOrWhiteSpace(server.Entry))
            {
                throw new ManifestException("server.entry is only valid for sidecar runtime.");
            }
            if (string.IsNullOrWhiteSpace(server.Protocol))
            {
                throw new ManifestException("server.protocol cannot be empty.");
            }

            if (server.StateSchemaVersion <= 0)
            {
                throw new ManifestException("server.stateSchemaVersion must be positive.");
            }

            if (!string.IsNullOrWhiteSpace(server.ExpectedClientContentHash) &&
                (server.ExpectedClientContentHash.Length != 64 ||
                 server.ExpectedClientContentHash.Any(character => !Uri.IsHexDigit(character))))
            {
                throw new ManifestException(
                    "server.expectedClientContentHash must be a 64-character SHA-256 hex digest.");
            }

            if (server.Enabled &&
                string.IsNullOrWhiteSpace(server.Entry) &&
                server.ContentFiles.Count == 0 &&
                string.IsNullOrWhiteSpace(server.ConfigWireDirectory))
            {
                throw new ManifestException("server part requires entry, contentFiles or configWireDirectory.");
            }
        }

        if (manifest.Shared is { } shared)
        {
            ValidateRelativePath(shared.ContractFile, "shared.contractFile");
            if (string.IsNullOrWhiteSpace(shared.ContractFile))
            {
                throw new ManifestException("shared.contractFile cannot be empty.");
            }
            if (shared.ContractVersion <= 0)
            {
                throw new ManifestException("shared.contractVersion must be positive.");
            }

            foreach (var sharedFile in shared.Files)
            {
                ValidateRelativePath(sharedFile, "shared.files");
            }
        }
    }


    private static void ValidateNativeClient(NativeClientManifest? native)
    {
        if (native is null)
        {
            return;
        }

        if (native.Files.Count == 0 && native.BuildScenes.Count == 0 && native.ManagedScenes.Count == 0)
        {
            throw new ManifestException("client.native must declare at least one file or build scene.");
        }

        if (!string.IsNullOrWhiteSpace(native.Region) &&
            (native.Region.Length > 16 ||
             native.Region.Any(character => !((character >= 'a' && character <= 'z') || (character >= 'A' && character <= 'Z') || (character >= '0' && character <= '9') || character is '-' or '_'))))
        {
            throw new ManifestException("client.native.region must contain only letters, digits, '-' or '_'.");
        }

        var fileIds = new HashSet<string>(StringComparer.Ordinal);
        var targetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in native.Files)
        {
            if (string.IsNullOrWhiteSpace(file.Id) ||
                file.Id.Length > 128 ||
                file.Id.Any(character => !(IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-')))
            {
                throw new ManifestException($"Invalid client.native.files id '{file.Id}'.");
            }
            if (!fileIds.Add(file.Id))
            {
                throw new ManifestException($"Duplicate client.native.files id '{file.Id}'.");
            }
            ValidateRelativePath(file.Path, "client.native.files.path");
            ValidateRelativePath(file.Source, "client.native.files.source");
            if (string.IsNullOrWhiteSpace(file.Path) || string.IsNullOrWhiteSpace(file.Source))
            {
                throw new ManifestException("client.native.files entries require path and source.");
            }
            if (!targetPaths.Add(NativeClientPatchService.NormalizeRelative(file.Path)))
            {
                throw new ManifestException($"Duplicate client.native target path '{file.Path}'.");
            }
            if (file.Mode is not ("copy" or "qdp"))
            {
                throw new ManifestException($"Unsupported client.native file mode '{file.Mode}'.");
            }
            if (!IsSha256(file.TargetSha256))
            {
                throw new ManifestException(
                    $"client.native.files '{file.Id}' requires a 64-character targetSha256.");
            }
            if (!string.IsNullOrWhiteSpace(file.BaseSha256) && !IsSha256(file.BaseSha256))
            {
                throw new ManifestException(
                    $"client.native.files '{file.Id}' has an invalid baseSha256.");
            }
            GameBaseline.Validate(file);
            if (file.Merge != null && (file.Merge != NativeClientFile.Additive || file.Mode != "qdp" ||
                file.Variants.Count != 0 || !file.Required || !file.Backup ||
                string.IsNullOrWhiteSpace(file.BaseSha256) ||
                string.Equals(file.BaseSha256, file.TargetSha256, StringComparison.OrdinalIgnoreCase)))
                throw new ManifestException($"Invalid native merge for '{file.Id}'. Use unityfs-additive with one QDP, distinct base and target hashes, backup and required.");
            if (file.Variants.Count > 0)
            {
                if (file.Mode != "qdp" || string.IsNullOrWhiteSpace(file.BaseSha256))
                    throw new ManifestException($"Variants require a QDP base hash for '{file.Id}'.");
                var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { file.BaseSha256, file.TargetSha256 };
                foreach (var variant in file.Variants)
                {
                    ValidateRelativePath(variant.Source, "client.native.files.variants.source");
                    if (hashes.Count < 2 || !IsSha256(variant.BaseSha256) || !IsSha256(variant.TargetSha256) ||
                        !hashes.Add(variant.BaseSha256) || !hashes.Add(variant.TargetSha256))
                        throw new ManifestException($"Invalid or ambiguous QDP variant hashes for '{file.Id}'.");
                }
            }
        }

        var sceneNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scenePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sceneIndices = new HashSet<int>();
        var sceneFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scene in native.BuildScenes)
        {
            if (string.IsNullOrWhiteSpace(scene.SceneName) || string.IsNullOrWhiteSpace(scene.SceneAssetPath))
            {
                throw new ManifestException("client.native.buildScenes entries require sceneName and sceneAssetPath.");
            }
            ValidateRelativePath(scene.SceneAssetPath, "client.native.buildScenes.sceneAssetPath");
            ValidateRelativePath(scene.SceneFile, "client.native.buildScenes.sceneFile");
            if (string.IsNullOrWhiteSpace(scene.SceneFile))
            {
                throw new ManifestException("client.native.buildScenes entries require sceneFile.");
            }
            if (scene.SceneBuildIndex < 0)
            {
                throw new ManifestException("client.native.buildScenes.sceneBuildIndex must be non-negative.");
            }
            if (!sceneNames.Add(scene.SceneName) ||
                !scenePaths.Add(scene.SceneAssetPath) ||
                !sceneIndices.Add(scene.SceneBuildIndex) ||
                !sceneFiles.Add(scene.SceneFile))
            {
                throw new ManifestException("client.native.buildScenes contains a duplicate scene identity.");
            }
        }

        if (native.BuildScenes.Count > 0 && native.ManagedScenes.Count > 0)
        {
            throw new ManifestException(
                "client.native.buildScenes and client.native.managedScenes cannot be used together; " +
                "managedScenes lets OFCM allocate build indexes and merge globalgamemanagers.");
        }

        var managedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var managedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var scene in native.ManagedScenes)
        {
            if (string.IsNullOrWhiteSpace(scene.SceneName) ||
                string.IsNullOrWhiteSpace(scene.SceneAssetPath) ||
                string.IsNullOrWhiteSpace(scene.Source))
            {
                throw new ManifestException(
                    "client.native.managedScenes entries require sceneName, sceneAssetPath and source.");
            }
            ValidateRelativePath(scene.SceneAssetPath, "client.native.managedScenes.sceneAssetPath");
            ValidateRelativePath(scene.Source, "client.native.managedScenes.source");
            if (!managedNames.Add(scene.SceneName) || !managedPaths.Add(scene.SceneAssetPath))
            {
                throw new ManifestException("client.native.managedScenes contains a duplicate scene identity.");
            }
        }

        if (native.ManagedScenes.Count > 0)
        {
            const string globalTarget = "rf4_x64_Data/globalgamemanagers";
            if (native.Files.Any(file => string.Equals(
                    file.Path.Replace('\\', '/'),
                    globalTarget,
                    StringComparison.OrdinalIgnoreCase)))
            {
                throw new ManifestException(
                    "client.native.managedScenes cannot be combined with a native file targeting " +
                    "rf4_x64_Data/globalgamemanagers; OFCM must generate that file from its clean baseline.");
            }
            if (!IsSha256(native.Baseline?.GlobalGameManagersSha256))
            {
                throw new ManifestException(
                    "client.native.baseline.globalgamemanagersSha256 is required when managedScenes are used.");
            }
        }
    }

    private static bool IsSha256(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length == 64 &&
        value.All(Uri.IsHexDigit);

    private static ServerModManifest? ReadServerPart(JsonElement root)
    {
        if (!root.TryGetProperty("server", out var server) || server.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (server.ValueKind != JsonValueKind.Object)
        {
            throw new ManifestException("'server' must be an object.");
        }

        return new ServerModManifest
        {
            Enabled = OptionalBool(server, "enabled") ?? true,
            Required = OptionalBool(server, "required") ?? true,
            Protocol = OptionalString(server, "protocol") ?? "ofcm.mod.v1",
            Runtime = (OptionalString(server, "runtime") ?? "sidecar").ToLowerInvariant(),
            Entry = OptionalString(server, "entry"),
            ContentFiles = StringArray(server, "contentFiles"),
            Capabilities = StringArray(server, "capabilities"),
            ExpectedClientContentHash = OptionalString(server, "expectedClientContentHash"),
            StateSchemaVersion = OptionalInt(server, "stateSchemaVersion") ?? 1,
            ConfigWireDirectory = OptionalString(server, "configWireDirectory"),
            Settings = StringDictionary(server, "settings")
        };
    }

    private static SharedModManifest? ReadSharedPart(JsonElement root)
    {
        if (!root.TryGetProperty("shared", out var shared) || shared.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (shared.ValueKind != JsonValueKind.Object)
        {
            throw new ManifestException("'shared' must be an object.");
        }

        return new SharedModManifest
        {
            ContractFile = OptionalString(shared, "contractFile") ?? "shared/contract.json",
            ContractVersion = OptionalInt(shared, "contractVersion") ?? 1,
            Files = StringArray(shared, "files")
        };
    }

    private static void ValidateHook(HookDescriptor hook, HashSet<string> hookIds)
    {
        if (string.IsNullOrWhiteSpace(hook.Id) || hook.Id.Length > 128 || !hookIds.Add(hook.Id))
        {
            throw new ManifestException($"Invalid or duplicate hook id: {hook.Id}");
        }
        if (string.IsNullOrWhiteSpace(hook.Module) ||
            hook.Module.IndexOfAny(new[] { '/', '\\' }) >= 0 ||
            hook.Module is "." or "..")
        {
            throw new ManifestException($"Hook '{hook.Id}' has an invalid module name.");
        }

        var targets = new[] { hook.Export, hook.Rva, hook.Pattern }.Count(value => !string.IsNullOrWhiteSpace(value));
        if (targets != 1)
        {
            throw new ManifestException($"Hook '{hook.Id}' must specify exactly one of export, rva or pattern.");
        }
        if (!string.IsNullOrWhiteSpace(hook.Prologue) && !IsHexPattern(hook.Prologue))
        {
            throw new ManifestException($"Hook '{hook.Id}' has an invalid prologue.");
        }
        if (!string.IsNullOrWhiteSpace(hook.Pattern) && !IsHexPattern(hook.Pattern))
        {
            throw new ManifestException($"Hook '{hook.Id}' has an invalid pattern.");
        }
        if (!string.IsNullOrWhiteSpace(hook.Rva) &&
            !hook.Rva.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            !long.TryParse(hook.Rva, out _))
        {
            throw new ManifestException($"Hook '{hook.Id}' has an invalid RVA.");
        }
        if (hook.Mode is not ("inline" or "hwbp" or "execute" or "il2cpp"))
        {
            throw new ManifestException($"Hook '{hook.Id}' has an unsupported mode: {hook.Mode}");
        }
    }

    private static bool IsHexPattern(string value)
    {
        var tokens = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return tokens.Length > 0 && tokens.All(token =>
            token == "?" || token == "??" ||
            (token.Length == 2 && token.All(Uri.IsHexDigit)));
    }
    private static bool IsAsciiLetterOrDigit(char value) =>
        value is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-';
    private static void ValidateRelativePath(string? path, string field)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (Path.IsPathRooted(path) || path.Split('/', '\\').Any(part => part == ".."))
        {
            throw new ManifestException($"{field} must be a path relative to the mod directory: {path}");
        }
    }

    private static string RequiredString(JsonElement root, string name)
    {
        var value = OptionalString(root, name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ManifestException($"Missing required string '{name}'.");
        }

        return value;
    }

    private static string? OptionalString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new ManifestException($"'{name}' must be a string.");
        }

        return value.GetString()?.Trim();
    }

    private static int? OptionalInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result))
        {
            throw new ManifestException($"'{name}' must be an integer.");
        }
        return result;
    }

    private static bool? OptionalBool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new ManifestException($"'{name}' must be a boolean.");
        }

        return value.GetBoolean();
    }

    private static Rf4.Ofcm.Api.OfcmRuntimeRequirements ReadRequirements(JsonElement root)
    {
        if (!root.TryGetProperty("requiresRuntime", out var value)) return Rf4.Ofcm.Api.OfcmRuntimeRequirements.None;
        if (value.ValueKind != JsonValueKind.Object ||
            value.EnumerateObject().Any(field => field.Name is not ("client" or "server") ||
                field.Value.ValueKind != JsonValueKind.Array || field.Value.GetArrayLength() > 32 ||
                field.Value.EnumerateArray().Any(i => i.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(i.GetString()))))
            throw new ManifestException("requiresRuntime expects client/server arrays of up to 32 feature names.");
        return new(StringArray(value, "client"), StringArray(value, "server"));
    }

    private static IReadOnlyList<string> StringArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return Array.Empty<string>();
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new ManifestException($"'{name}' must be an array of strings.");
        }

        var result = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new ManifestException($"'{name}' must contain only strings.");
            }

            var text = item.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                result.Add(text);
            }
        }

        return result;
    }

    private static IReadOnlyDictionary<string, string> StringDictionary(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new ManifestException($"'{name}' must be an object with scalar values.");
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            result[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString() ?? string.Empty,
                JsonValueKind.Number => property.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => string.Empty,
                _ => throw new ManifestException($"Setting '{property.Name}' must be a scalar value.")
            };
        }

        return result;
    }
}

public static class ManifestValidation
{
    public static bool IsValidModId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length is < 3 or > 128)
        {
            return false;
        }

        foreach (var character in id)
        {
            if (!(character is >= 'a' and <= 'z') &&
                !(character is >= '0' and <= '9') &&
                character is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return id[0] is not ('.' or '_' or '-');
    }

    public static bool TryParseVersion(string? value, out Version version)
    {
        version = new Version(0, 0);
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim();
        if (!normalized.Contains('.'))
        {
            normalized += ".0";
        }

        return Version.TryParse(normalized, out version!);
    }
}
