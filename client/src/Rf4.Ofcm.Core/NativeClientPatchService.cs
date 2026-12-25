using System.Security.Cryptography;
using System.Text.Json;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public static class NativePatchStatuses
{
    public const string Pending = "pending";
    public const string UpToDate = "up-to-date";
    public const string OptionalMissing = "optional-missing";
    public const string MissingSource = "missing-source";
    public const string HashMismatch = "hash-mismatch";
    public const string BaseMismatch = "base-mismatch";
    public const string Conflict = "conflict";
}

public sealed class NativeClientPatchEntry
{
    public string Id { get; init; } = string.Empty;
    public string OwnerModId { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public string TargetRelativePath { get; init; } = string.Empty;
    public string TargetPath { get; init; } = string.Empty;
    public string Mode { get; init; } = "copy";
    public string? BaseSha256 { get; init; }
    public string TargetSha256 { get; init; } = string.Empty;
    public bool Backup { get; init; } = true;
    public bool Required { get; init; } = true;
    public string Status { get; set; } = NativePatchStatuses.Pending;
    public string Message { get; set; } = string.Empty;
}

public sealed class NativeBuildSceneClaim
{
    public string OwnerModId { get; init; } = string.Empty;
    public string SceneName { get; init; } = string.Empty;
    public string SceneAssetPath { get; init; } = string.Empty;
    public int SceneBuildIndex { get; init; }
    public string SceneFile { get; init; } = string.Empty;
}

public sealed class NativeManagedSceneClaim
{
    public string OwnerModId { get; init; } = string.Empty;
    public string SceneName { get; init; } = string.Empty;
    public string SceneAssetPath { get; init; } = string.Empty;
    public string SourceRelativePath { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public string SourceSha256 { get; set; } = string.Empty;
    public int BuildIndex { get; set; } = -1;
    public string TargetRelativePath { get; set; } = string.Empty;
    public string Status { get; set; } = NativePatchStatuses.Pending;
    public string Message { get; set; } = string.Empty;
}

public sealed class NativeClientPatchPlan
{
    internal IReadOnlyList<MapMedia> Media { get; init; } = Array.Empty<MapMedia>();
    internal NativeSceneBindingState? NextBindings { get; init; }
    public IReadOnlyList<NativeResourceClaim> Resources { get; init; } = Array.Empty<NativeResourceClaim>();
    public IReadOnlyList<NativeClientPatchEntry> Files { get; init; } = Array.Empty<NativeClientPatchEntry>();
    public IReadOnlyList<NativeBuildSceneClaim> BuildScenes { get; init; } = Array.Empty<NativeBuildSceneClaim>();
    public IReadOnlyList<NativeManagedSceneClaim> ManagedScenes { get; init; } = Array.Empty<NativeManagedSceneClaim>();
    public IReadOnlyList<OfcmIssue> Issues { get; init; } = Array.Empty<OfcmIssue>();
    public string? Region { get; init; }
    public string? BaselineGlobalGameManagersSha256 { get; init; }

    public bool HasBlockingIssues =>
        Issues.Count > 0 ||
        Files.Any(file => file.Status is not (NativePatchStatuses.Pending or NativePatchStatuses.UpToDate or NativePatchStatuses.OptionalMissing)) ||
        ManagedScenes.Any(scene => scene.Status is not (NativePatchStatuses.Pending or NativePatchStatuses.UpToDate));
}

public sealed class NativeClientPatchApplyResult
{
    public bool Ok { get; init; }
    public bool Changed { get; init; }
    public string? StatePath { get; init; }
    public string? BackupDirectory { get; init; }
    public IReadOnlyList<string> Messages { get; init; } = Array.Empty<string>();
}

public sealed class NativeClientPatchState
{
    public int Schema { get; init; } = 2;
    public IReadOnlyList<NativeResourceClaim> Resources { get; init; } = Array.Empty<NativeResourceClaim>();
    public string CreatedUtc { get; init; } = string.Empty;
    public string GameDirectory { get; init; } = string.Empty;
    public string BackupDirectory { get; init; } = string.Empty;
    public IReadOnlyList<NativeClientPatchStateFile> Files { get; init; } = Array.Empty<NativeClientPatchStateFile>();
}

public sealed class NativeClientPatchStateFile
{
    public string Id { get; init; } = string.Empty;
    public string OwnerModId { get; init; } = string.Empty;
    public string TargetRelativePath { get; init; } = string.Empty;
    public string TargetPath { get; init; } = string.Empty;
    public string BackupPath { get; init; } = string.Empty;
    public bool OriginalExists { get; init; }
    public string? OriginalSha256 { get; init; }
    public string InstalledSha256 { get; init; } = string.Empty;
}

public static partial class NativeClientPatchService
{
    private const string StateDirectoryName = ".ofcm/native";
    private const string StateFileName = "state.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static NativeClientPatchPlan Plan(
        string modsDirectory,
        string gameDirectory,
        string supportedGameVersion,
        Version supportedApiVersion,
        bool againstOriginal = false)
    {
        var gameRoot = Path.GetFullPath(gameDirectory);
        var discovery = ModDiscovery.Discover(modsDirectory);
        var disabled = ModControlFile.LoadDisabledModIds(modsDirectory);
        var effective = discovery.Manifests
            .Select(manifest => disabled.Contains(manifest.Id) ? manifest.WithEnabled(false) : manifest)
            .ToList();
        var resolution = new DependencyResolver().Resolve(effective, supportedGameVersion, supportedApiVersion);
        var issues = discovery.Issues.Concat(resolution.Issues).ToList();
        var media = new List<MapMedia>();
        var registry = new NativeResourceRegistry();
        issues.AddRange(MapRegistration.Check(resolution.Ordered,media,resources: registry));
        var files = new List<NativeClientPatchEntry>();
        var scenes = new List<NativeBuildSceneClaim>();
        var managedScenes = new List<NativeManagedSceneClaim>();
        var targetOwners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sceneNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var scenePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sceneIndices = new Dictionary<int, string>();
        var sceneFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var regions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var baselineHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var manifest in resolution.Ordered)
        {
            var native = manifest.Native;
            if (native is null)
            {
                continue;
            }
            if (!string.IsNullOrWhiteSpace(native.Region))
            {
                regions.Add(native.Region);
            }

            foreach (var file in native.Files)
            {
                var target = SafeCombine(gameRoot, file.Path);
                var source = SafeCombine(manifest.DirectoryPath, file.Source);
                var entry = new NativeClientPatchEntry
                {
                    Id = $"{manifest.Id}.{file.Id}",
                    OwnerModId = manifest.Id,
                    SourcePath = source,
                    TargetRelativePath = NormalizeRelative(Path.GetRelativePath(gameRoot, target)),
                    TargetPath = target,
                    Mode = file.Mode,
                    BaseSha256 = file.BaseSha256?.Trim().ToLowerInvariant(),
                    TargetSha256 = file.TargetSha256.Trim().ToLowerInvariant(),
                    Backup = file.Backup,
                    Required = file.Required
                };
                if (!targetOwners.TryAdd(entry.TargetRelativePath, manifest.Id))
                {
                    entry.Status = NativePatchStatuses.Conflict;
                    entry.Message = $"Native target '{entry.TargetRelativePath}' is claimed by " +
                                    $"'{targetOwners[entry.TargetRelativePath]}' and '{manifest.Id}'.";
                    issues.Add(new OfcmIssue("native-conflict", entry.Message, manifest.Id));
                }
                files.Add(entry);
            }

            foreach (var scene in native.BuildScenes)
            {
                var claim = new NativeBuildSceneClaim
                {
                    OwnerModId = manifest.Id,
                    SceneName = scene.SceneName.Trim(),
                    SceneAssetPath = scene.SceneAssetPath.Trim(),
                    SceneBuildIndex = scene.SceneBuildIndex,
                    SceneFile = NormalizeRelative(scene.SceneFile)
                };
                scenes.Add(claim);
                AddSceneConflict(sceneNames, claim.SceneName, manifest.Id, "sceneName", issues);
                AddSceneConflict(scenePaths, claim.SceneAssetPath, manifest.Id, "sceneAssetPath", issues);
                AddSceneConflict(sceneFiles, claim.SceneFile, manifest.Id, "sceneFile", issues);
                if (sceneIndices.TryGetValue(claim.SceneBuildIndex, out var existingIndexOwner))
                {
                    issues.Add(new OfcmIssue(
                        "native-conflict",
                        $"Build scene index {claim.SceneBuildIndex} is claimed by '{existingIndexOwner}' and '{manifest.Id}'.",
                        manifest.Id));
                }
                else
                {
                    sceneIndices[claim.SceneBuildIndex] = manifest.Id;
                }
            }

            foreach (var scene in native.ManagedScenes)
            {
                var sourcePath = SafeCombine(manifest.DirectoryPath, scene.Source);
                var claim = new NativeManagedSceneClaim
                {
                    OwnerModId = manifest.Id,
                    SceneName = scene.SceneName.Trim(),
                    SceneAssetPath = scene.SceneAssetPath.Trim(),
                    SourceRelativePath = NormalizeRelative(scene.Source),
                    SourcePath = sourcePath
                };
                managedScenes.Add(claim);
                AddSceneConflict(sceneNames, claim.SceneName, manifest.Id, "sceneName", issues);
                AddSceneConflict(scenePaths, claim.SceneAssetPath, manifest.Id, "sceneAssetPath", issues);

                if (!File.Exists(sourcePath))
                {
                    claim.Status = NativePatchStatuses.MissingSource;
                    claim.Message = $"Managed scene source is missing: {claim.SourceRelativePath}";
                    issues.Add(new OfcmIssue("native-scene", claim.Message, manifest.Id));
                }
                else
                {
                    claim.SourceSha256 = Sha256File(sourcePath);
                    claim.Status = NativePatchStatuses.Pending;
                    claim.Message = "OFCM will allocate a scene build index and merge BuildSettings.";
                }

                var baselineHash = native.Baseline?.GlobalGameManagersSha256?.Trim().ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(baselineHash))
                {
                    baselineHashes.Add(baselineHash);
                }
            }
        }



        if (regions.Count > 1)
        {
            issues.Add(new OfcmIssue(
                "native-conflict",
                "Active native mods require different client regions: " + string.Join(", ", regions)));
        }

        if (scenes.Count > 0 &&
            !files.Any(file => string.Equals(
                file.TargetRelativePath,
                "rf4_x64_Data/globalgamemanagers",
                StringComparison.OrdinalIgnoreCase)))
        {
            issues.Add(new OfcmIssue(
                "native-scene",
                "Native build scenes require a native patch for rf4_x64_Data/globalgamemanagers."));
        }

        if (baselineHashes.Count > 1)
        {
            issues.Add(new OfcmIssue(
                "native-scene",
                "Active managed scene mods require different globalgamemanagers baselines: " +
                string.Join(", ", baselineHashes.OrderBy(value => value, StringComparer.Ordinal))));
        }

        // Preflight the desired set against the original files before touching a live transaction.
        var statePath = Path.Combine(gameRoot, StateDirectoryName, StateFileName);
        var originals = againstOriginal && File.Exists(statePath)
            ? ReadState(statePath).Files.ToDictionary(row => row.TargetRelativePath, StringComparer.OrdinalIgnoreCase)
            : null;
        foreach (var entry in files.Where(entry => entry.Status != NativePatchStatuses.Conflict))
        {
            InspectFile(entry, issues, originals?.GetValueOrDefault(entry.TargetRelativePath));
        }

        return new NativeClientPatchPlan
        {
            Files = files,
            BuildScenes = scenes,
            ManagedScenes = managedScenes,
            Media = media.OrderBy(row=>row.Id,StringComparer.Ordinal).ToArray(),
            Resources = registry.Snapshot(),
            Issues = issues,
            Region = regions.Count == 1 ? regions.Single() : null,
            BaselineGlobalGameManagersSha256 = baselineHashes.Count == 1 ? baselineHashes.Single() : null
        };
    }

    private static bool Matches(NativeClientPatchStateFile row, NativeClientPatchEntry file) =>
        string.Equals(row.TargetRelativePath, file.TargetRelativePath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(row.InstalledSha256, file.TargetSha256, StringComparison.OrdinalIgnoreCase);

    private static NativeClientPatchApplyResult Current() => new()
    {
        Ok = true,
        Messages = new[] { "All native files already match the requested targets." }
    };

    // Reconcile against the original baseline. Changed files and bindings commit together.
    public static NativeClientPatchApplyResult Reconcile(NativeClientPatchPlan plan, string gameDirectory) =>
        Switch(plan, gameDirectory, Transition.Reconcile);

    public static NativeClientPatchApplyResult Apply(NativeClientPatchPlan plan, string gameDirectory) =>
        Switch(plan, gameDirectory, Transition.Apply);

    public static NativeClientPatchApplyResult Restore(string gameDirectory) =>
        Switch(new NativeClientPatchPlan(), gameDirectory, Transition.Restore);

    public static NativeClientPatchApplyResult Recover(string gameDirectory) =>
        Switch(new NativeClientPatchPlan(), gameDirectory, Transition.Recover);

    public static IReadOnlyList<string> Verify(string gameDirectory)
    {
        var gameRoot = Path.GetFullPath(gameDirectory);
        var statePath = Path.Combine(gameRoot, StateDirectoryName.Replace('/', Path.DirectorySeparatorChar), StateFileName);
        if (File.Exists(Path.Combine(gameRoot, StateDirectoryName, JournalFile)))
            return new[] { "Recovery pending. Recover the previous native installation before verifying." };
        if (!File.Exists(statePath))
        {
            return new[] { "No native patch transaction is installed." };
        }
        var state = ReadState(statePath);
        var messages = new List<string>();
        foreach (var file in state.Files)
        {
            if (!File.Exists(file.TargetPath))
            {
                messages.Add($"missing {file.TargetRelativePath}");
            }
            else if (!string.Equals(Sha256File(file.TargetPath), file.InstalledSha256, StringComparison.OrdinalIgnoreCase))
            {
                messages.Add($"changed {file.TargetRelativePath}");
            }
            else
            {
                messages.Add($"ok {file.TargetRelativePath}");
            }
        }
        return messages;
    }

    private static void InspectFile(NativeClientPatchEntry entry, ICollection<OfcmIssue> issues, NativeClientPatchStateFile? original)
    {
        if (!File.Exists(entry.SourcePath))
        {
            entry.Status = entry.Required ? NativePatchStatuses.MissingSource : NativePatchStatuses.OptionalMissing;
            entry.Message = $"Native source file is missing: {entry.SourcePath}";
            if (entry.Required)
            {
                issues.Add(new OfcmIssue("native-source", entry.Message, entry.OwnerModId));
            }
            return;
        }

        var sourceHash = Sha256File(entry.SourcePath);
        if (entry.Mode == "copy" &&
            !string.Equals(sourceHash, entry.TargetSha256, StringComparison.OrdinalIgnoreCase))
        {
            entry.Status = NativePatchStatuses.HashMismatch;
            entry.Message = $"Native source hash mismatch: expected {entry.TargetSha256}, got {sourceHash}.";
            issues.Add(new OfcmIssue("native-source", entry.Message, entry.OwnerModId));
            return;
        }

        var baseline = original is null ? entry.TargetPath : original.BackupPath;
        if (!File.Exists(baseline))
        {
            if (!string.IsNullOrWhiteSpace(entry.BaseSha256))
            {
                entry.Status = NativePatchStatuses.BaseMismatch;
                entry.Message = $"Native target is missing, but baseSha256 is declared: {entry.TargetRelativePath}";
                issues.Add(new OfcmIssue("native-base", entry.Message, entry.OwnerModId));
            }
            else
            {
                entry.Status = NativePatchStatuses.Pending;
                entry.Message = "Native target will be created.";
            }
            return;
        }

        var targetHash = Sha256File(baseline);
        if (string.Equals(targetHash, entry.TargetSha256, StringComparison.OrdinalIgnoreCase))
        {
            entry.Status = NativePatchStatuses.UpToDate;
            entry.Message = "Native target already matches.";
            return;
        }
        if (!string.IsNullOrWhiteSpace(entry.BaseSha256) &&
            string.Equals(targetHash, entry.BaseSha256, StringComparison.OrdinalIgnoreCase))
        {
            entry.Status = NativePatchStatuses.Pending;
            entry.Message = "Native target matches the declared base and can be patched.";
            return;
        }

        entry.Status = NativePatchStatuses.BaseMismatch;
        entry.Message = string.IsNullOrWhiteSpace(entry.BaseSha256)
            ? $"Native target exists but no baseSha256 was declared: {entry.TargetRelativePath}"
            : $"Native target hash does not match the declared base: expected {entry.BaseSha256}, got {targetHash}.";
        issues.Add(new OfcmIssue("native-base", entry.Message, entry.OwnerModId));
    }

    private static List<string> CheckTransaction(NativeClientPatchState state, string gameDirectory, bool allowRestored)
    {
        var errors = new List<string>();
        var root = Path.GetFullPath(gameDirectory);
        foreach (var row in state.Files)
        {
            var target = SafeCombine(root, row.TargetRelativePath);
            if (!string.Equals(target, row.TargetPath, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"Transaction belongs to a different installation: {row.TargetRelativePath}");
                continue;
            }
            var current = File.Exists(target) ? Sha256File(target) : null;
            var restored = row.OriginalExists ? current is not null && current == row.OriginalSha256 : current is null;
            if (!(allowRestored && restored) && current != row.InstalledSha256)
            {
                errors.Add($"Target changed outside OFCM: {row.TargetRelativePath}");
            }
            if (row.OriginalExists && (!File.Exists(row.BackupPath) || Sha256File(row.BackupPath) != row.OriginalSha256))
            {
                errors.Add($"Missing or invalid backup: {row.TargetRelativePath}");
            }
        }
        return errors;
    }



    private static string SafeCombine(string root, string relativePath)
    {
        var fullRoot = Path.GetFullPath(root);
        var candidate = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        var prefix = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                     Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ManifestException($"Path escapes its root: {relativePath}");
        }
        return candidate;
    }

    private static void MaterializeSource(NativeClientPatchEntry file, string destination, string baseline)
    {
        switch (file.Mode)
        {
            case "copy":
                File.Copy(file.SourcePath, destination, overwrite: true);
                return;
            case "qdp":
                Qdp1Codec.DecodeFile(file.SourcePath, baseline, destination);
                return;
            default:
                throw new InvalidOperationException($"Unsupported native file mode '{file.Mode}'.");
        }
    }

    private static string NormalizeRelative(string path) => path.Trim().Replace('\\', '/');

    private static void AddSceneConflict(
        IDictionary<string, string> seen,
        string value,
        string owner,
        string field,
        ICollection<OfcmIssue> issues)
    {
        if (seen.TryGetValue(value, out var existingOwner))
        {
            issues.Add(new OfcmIssue(
                "native-conflict",
                $"Native build scene {field} '{value}' is claimed by '{existingOwner}' and '{owner}'.",
                owner));
        }
        else
        {
            seen[value] = owner;
        }
    }

    private static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    private static NativeClientPatchState ReadState(string path)
    {
        var state = JsonSerializer.Deserialize<NativeClientPatchState>(File.ReadAllText(path), JsonOptions);
        if (state == null || state.Schema is not (1 or 2) || state.Files == null || state.Resources == null)
            throw new InvalidDataException($"Invalid or unsupported native patch state: {path}");
        return state;
    }


}
