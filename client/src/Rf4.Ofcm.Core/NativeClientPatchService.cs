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
    public string? Merge { get; init; }
    public string? CompositionHash { get; init; }
    internal string BaselinePath { get; init; } = string.Empty;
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
    public IReadOnlyList<NativeClientPatchEntry> Files { get; init; } = Array.Empty<NativeClientPatchEntry>();
    public IReadOnlyList<NativeBuildSceneClaim> BuildScenes { get; init; } = Array.Empty<NativeBuildSceneClaim>();
    public IReadOnlyList<NativeManagedSceneClaim> ManagedScenes { get; init; } = Array.Empty<NativeManagedSceneClaim>();
    public IReadOnlyList<OfcmIssue> Issues { get; init; } = Array.Empty<OfcmIssue>();
    public string? Region { get; init; }
    public string? BaselineGlobalGameManagersSha256 { get; init; }

    public bool HasSharedTargets => Files.GroupBy(f => NativeClientPatchService.NormalizeRelative(f.TargetRelativePath),
        StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1);

    public bool RequiresComposition => HasSharedTargets || Files.Any(f => f.Merge != null);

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
    public int Schema { get; init; } = 1;
    public string CreatedUtc { get; init; } = string.Empty;
    public string GameDirectory { get; init; } = string.Empty;
    public string BackupDirectory { get; init; } = string.Empty;
    public IReadOnlyList<NativeClientPatchStateFile> Files { get; init; } = Array.Empty<NativeClientPatchStateFile>();
}

public sealed class NativeClientPatchStateFile
{
    public string? CompositionHash { get; init; }
    public string Id { get; init; } = string.Empty;
    public string OwnerModId { get; init; } = string.Empty;
    public string TargetRelativePath { get; init; } = string.Empty;
    public string TargetPath { get; init; } = string.Empty;
    public string BackupPath { get; init; } = string.Empty;
    public bool OriginalExists { get; init; }
    public string? OriginalSha256 { get; init; }
    public string InstalledSha256 { get; init; } = string.Empty;
}

public static class NativeClientPatchService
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
        var resolution = ContentPreflight.Inspect(
            new DependencyResolver().Resolve(effective, supportedGameVersion, supportedApiVersion));
        var issues = discovery.Issues.Concat(resolution.Issues).ToList();
        var files = new List<NativeClientPatchEntry>();
        var statePath = Path.Combine(gameRoot, StateDirectoryName, StateFileName);
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var originals = File.Exists(statePath)
            ? ReadState(statePath).Files.ToDictionary(row => row.TargetRelativePath, StringComparer.OrdinalIgnoreCase)
            : null;
        var scenes = new List<NativeBuildSceneClaim>();
        var managedScenes = new List<NativeManagedSceneClaim>();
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
                var relative = NormalizeRelative(file.Path);
                var original = againstOriginal || file.Merge != null ? originals?.GetValueOrDefault(relative) : null;
                var baseline = original is null ? target : original.BackupPath;
                if (!hashes.TryGetValue(baseline, out var hash) && File.Exists(baseline))
                    hashes.Add(baseline, hash = Sha256File(baseline));
                var variant = file.Variants.FirstOrDefault(v =>
                    string.Equals(hash, v.BaseSha256, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(hash, v.TargetSha256, StringComparison.OrdinalIgnoreCase));
                var source = SafeCombine(manifest.DirectoryPath, variant?.Source ?? file.Source);
                var entry = new NativeClientPatchEntry
                {
                    Id = $"{manifest.Id}.{file.Id}",
                    OwnerModId = manifest.Id,
                    SourcePath = source,
                    TargetRelativePath = relative,
                    TargetPath = target,
                    Mode = file.Mode,
                    BaselinePath = baseline,
                    Merge = file.Merge,
                    BaseSha256 = (variant?.BaseSha256 ?? file.BaseSha256)?.Trim().ToLowerInvariant(),
                    TargetSha256 = (variant?.TargetSha256 ?? file.TargetSha256).Trim().ToLowerInvariant(),
                    Backup = file.Backup,
                    Required = file.Required
                };
                InspectFile(entry, issues, original, hash);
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

        return new NativeClientPatchPlan
        {
            Files = files,
            BuildScenes = scenes,
            ManagedScenes = managedScenes,
            Issues = issues,
            Region = regions.Count == 1 ? regions.Single() : null,
            BaselineGlobalGameManagersSha256 = baselineHashes.Count == 1 ? baselineHashes.Single() : null
        };
    }

    internal static bool Matches(NativeClientPatchStateFile row, NativeClientPatchEntry file) =>
        string.Equals(row.TargetRelativePath, file.TargetRelativePath, StringComparison.OrdinalIgnoreCase) &&
        row.CompositionHash == file.CompositionHash &&
        string.Equals(row.InstalledSha256, file.TargetSha256, StringComparison.OrdinalIgnoreCase);

    private static NativeClientPatchApplyResult Current() => new()
    {
        Ok = true,
        Messages = new[] { "All native files already match the requested targets." }
    };

    // Requires a plan computed with againstOriginal: true, including any generated scene files.
    public static NativeClientPatchApplyResult Reconcile(NativeClientPatchPlan plan, string gameDirectory)
    {
        if (plan.HasBlockingIssues || plan.RequiresComposition || plan.ManagedScenes.Any(scene => scene.BuildIndex < 0))
        {
            return new() { Ok = false, Messages = new[] { "Cannot reconcile an invalid or incomplete plan." } };
        }
        var statePath = Path.Combine(Path.GetFullPath(gameDirectory), StateDirectoryName, StateFileName);
        if (!File.Exists(statePath))
        {
            return Apply(plan, gameDirectory);
        }

        var state = ReadState(statePath);
        var problems = CheckTransaction(state, gameDirectory, allowRestored: false);
        if (problems.Count > 0)
        {
            return new() { Ok = false, StatePath = statePath, Messages = problems };
        }
        var desired = plan.Files.Where(f => f.Status == NativePatchStatuses.Pending).ToList();
        if (desired.Count == state.Files.Count && desired.All(file => state.Files.Any(row => Matches(row, file))))
        {
            return Current();
        }

        return desired.Count == 0 ? Restore(gameDirectory) : ApplyCore(plan, gameDirectory, replacing: true);
    }

    public static NativeClientPatchApplyResult Apply(NativeClientPatchPlan plan, string gameDirectory) =>
        ApplyCore(plan, gameDirectory, replacing: false);

    private static NativeClientPatchApplyResult ApplyCore(NativeClientPatchPlan plan, string gameDirectory, bool replacing)
    {
        if (plan.Files.Any(f => GameBaseline.Protected(f.TargetRelativePath) ||
            !string.Equals(SafeCombine(gameDirectory, f.TargetRelativePath), f.TargetPath, StringComparison.OrdinalIgnoreCase)))
            return new() { Ok = false, Messages = new[] { "Protected or invalid native target." } };
        if (plan.RequiresComposition)
            return new() { Ok = false, Messages = new[] { "Shared native targets require bundle preparation." } };
        if (plan.ManagedScenes.Any(scene => scene.BuildIndex < 0))
        {
            return new NativeClientPatchApplyResult
            {
                Ok = false,
                Messages = new[] { "Managed scenes have not been prepared by the OFCM native scene merger." }
            };
        }

        if (plan.HasBlockingIssues)
        {
            return new NativeClientPatchApplyResult
            {
                Ok = false,
                Messages = plan.Issues.Select(issue => issue.ToString())
                    .Concat(plan.Files
                        .Where(file => file.Status is not (NativePatchStatuses.Pending or NativePatchStatuses.UpToDate or NativePatchStatuses.OptionalMissing))
                        .Select(file => $"{file.Id}: {file.Message}"))
                    .ToArray()
            };
        }

        var pending = plan.Files.Where(file => file.Status == NativePatchStatuses.Pending).ToList();
        var gameRoot = Path.GetFullPath(gameDirectory);
        var stateDirectory = Path.Combine(gameRoot, StateDirectoryName);
        var statePath = Path.Combine(stateDirectory, StateFileName);
        if (!replacing && File.Exists(statePath))
        {
            var existing = ReadState(statePath);
            var match = existing.Files.All(row => plan.Files.Any(file =>
                file.Status is NativePatchStatuses.Pending or NativePatchStatuses.UpToDate &&
                Matches(row, file))) &&
                pending.All(file => existing.Files.Any(row => Matches(row, file)));
            if (!match || Verify(gameRoot).Any(message => !message.StartsWith("ok ", StringComparison.Ordinal)))
            {
                return new NativeClientPatchApplyResult
                {
                    Ok = false,
                    StatePath = statePath,
                    Messages = new[] { "Existing native transaction differs or is damaged. Verify and restore first." }
                };
            }
            return Current();
        }
        if (pending.Count == 0)
        {
            return Current();
        }

        var stamp = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        var backupDirectory = Path.Combine(stateDirectory, "backup", stamp);
        var stagingDirectory = Path.Combine(stateDirectory, "staging", stamp);
        Directory.CreateDirectory(backupDirectory);
        Directory.CreateDirectory(stagingDirectory);

        var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stateFiles = new List<NativeClientPatchStateFile>();
        var stateWritten = false;
        try
        {
            foreach (var file in pending)
            {
                if (!file.Backup && File.Exists(file.TargetPath))
                {
                    throw new InvalidOperationException(
                        $"Native backup is disabled for existing target '{file.TargetRelativePath}'.");
                }
                var stagedPath = SafeCombine(stagingDirectory, file.TargetRelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(stagedPath)!);
                staged[file.TargetRelativePath] = stagedPath;
                MaterializeSource(file, stagedPath);
                var stagedHash = Sha256File(stagedPath);
                if (!string.Equals(stagedHash, file.TargetSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Staged native file hash mismatch for '{file.Id}'. Expected {file.TargetSha256}, got {stagedHash}.");
                }
            }

            // Finish decoding and checking every donor before replacing a working installation.
            if (replacing)
            {
                var restore = Restore(gameDirectory);
                if (!restore.Ok) return restore;
            }
            foreach (var file in pending)
            {
                var backupPath = SafeCombine(backupDirectory, file.TargetRelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                var exists = File.Exists(file.TargetPath);
                if (exists)
                {
                    File.Copy(file.TargetPath, backupPath, overwrite: true);
                }
                var originalHash = exists ? Sha256File(backupPath) : null;
                if (file.BaseSha256 != null && !string.Equals(originalHash, file.BaseSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Native base changed since planning: {file.TargetRelativePath}");
                stateFiles.Add(new NativeClientPatchStateFile
                {
                    Id = file.Id,
                    OwnerModId = file.OwnerModId,
                    TargetRelativePath = file.TargetRelativePath,
                    TargetPath = file.TargetPath,
                    BackupPath = exists ? backupPath : string.Empty,
                    OriginalExists = exists,
                    OriginalSha256 = originalHash,
                    CompositionHash = file.CompositionHash,
                    InstalledSha256 = file.TargetSha256
                });
            }

            var state = new NativeClientPatchState
            {
                CreatedUtc = DateTime.UtcNow.ToString("O"),
                GameDirectory = gameRoot,
                BackupDirectory = backupDirectory,
                Files = stateFiles
            };
            WriteState(statePath, state);
            stateWritten = true;

            foreach (var file in pending)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file.TargetPath)!);
                File.Copy(staged[file.TargetRelativePath], file.TargetPath, overwrite: true);
                var installedHash = Sha256File(file.TargetPath);
                if (!string.Equals(installedHash, file.TargetSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Installed native file hash mismatch for '{file.Id}'. Expected {file.TargetSha256}, got {installedHash}.");
                }
            }

            return new NativeClientPatchApplyResult
            {
                Ok = true,
                Changed = true,
                StatePath = statePath,
                BackupDirectory = backupDirectory,
                Messages = pending.Select(file => $"installed {file.TargetRelativePath}").ToArray()
            };
        }
        catch (Exception exception)
        {
            var rollbackMessages = new List<string>();
            if (stateWritten && Rollback(stateFiles, rollbackMessages))
            {
                File.Delete(statePath);
            }
            return new NativeClientPatchApplyResult
            {
                Ok = false,
                StatePath = statePath,
                BackupDirectory = backupDirectory,
                Messages = new[] { exception.Message }.Concat(rollbackMessages).ToArray()
            };
        }
        finally
        {
            // These are disposable copies, never the transaction backups.
            foreach (var temporary in staged.Values)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    public static NativeClientPatchApplyResult Restore(string gameDirectory)
    {
        var gameRoot = Path.GetFullPath(gameDirectory);
        var statePath = Path.Combine(gameRoot, StateDirectoryName.Replace('/', Path.DirectorySeparatorChar), StateFileName);
        if (!File.Exists(statePath))
        {
            return new NativeClientPatchApplyResult
            {
                Ok = true,
                Changed = false,
                StatePath = statePath,
                Messages = new[] { "No native patch transaction is installed." }
            };
        }

        var state = ReadState(statePath);
        var problems = CheckTransaction(state, gameRoot, allowRestored: true);
        if (problems.Count != 0)
        {
            return new() { Ok = false, StatePath = statePath, Messages = problems };
        }
        var messages = new List<string>();
        if (!Rollback(state.Files, messages))
        {
            return new() { Ok = false, StatePath = statePath, Messages = messages };
        }
        File.Delete(statePath);
        messages.Add("native patch state removed");
        return new NativeClientPatchApplyResult
        {
            Ok = true,
            Changed = true,
            StatePath = statePath,
            BackupDirectory = state.BackupDirectory,
            Messages = messages
        };
    }

    public static IReadOnlyList<string> Verify(string gameDirectory)
    {
        var gameRoot = Path.GetFullPath(gameDirectory);
        var statePath = Path.Combine(gameRoot, StateDirectoryName.Replace('/', Path.DirectorySeparatorChar), StateFileName);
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

    private static void InspectFile(NativeClientPatchEntry entry, ICollection<OfcmIssue> issues,
        NativeClientPatchStateFile? original, string? baselineHash)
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

        var sourceHash = entry.Mode == "copy" ? Sha256File(entry.SourcePath) : null;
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

        var targetHash = baselineHash ?? Sha256File(baseline);
        if (entry.Merge == null && string.Equals(targetHash, entry.TargetSha256, StringComparison.OrdinalIgnoreCase))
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

    internal static List<string> CheckTransaction(NativeClientPatchState state, string gameDirectory, bool allowRestored)
    {
        var errors = new List<string>();
        var root = Path.GetFullPath(gameDirectory);
        foreach (var row in state.Files)
        {
            if (GameBaseline.Protected(row.TargetRelativePath))
            {
                errors.Add($"Protected native target in transaction: {row.TargetRelativePath}");
                continue;
            }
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

    private static bool Rollback(IReadOnlyList<NativeClientPatchStateFile> files, List<string> messages)
    {
        var success = true;
        foreach (var file in files.Reverse())
        {
            try
            {
                if (file.OriginalExists)
                {
                    if (!File.Exists(file.BackupPath))
                    {
                        throw new FileNotFoundException("native backup is missing", file.BackupPath);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(file.TargetPath)!);
                    File.Copy(file.BackupPath, file.TargetPath, overwrite: true);
                    messages.Add($"restored {file.TargetRelativePath}");
                }
                else if (File.Exists(file.TargetPath))
                {
                    var hash = Sha256File(file.TargetPath);
                    if (string.Equals(hash, file.InstalledSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(file.TargetPath);
                        messages.Add($"removed {file.TargetRelativePath}");
                    }
                    else
                    {
                        success = false;
                        messages.Add($"left changed file {file.TargetRelativePath}");
                    }
                }
            }
            catch (Exception exception)
            {
                success = false;
                messages.Add($"rollback failed for {file.TargetRelativePath}: {exception.Message}");
            }
        }
        return success;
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

    private static void MaterializeSource(NativeClientPatchEntry file, string destination)
    {
        switch (file.Mode)
        {
            case "copy":
                File.Copy(file.SourcePath, destination, overwrite: true);
                return;
            case "qdp":
                Qdp1Codec.DecodeFile(file.SourcePath,
                    string.IsNullOrEmpty(file.BaselinePath) ? file.TargetPath : file.BaselinePath, destination);
                return;
            default:
                throw new InvalidOperationException($"Unsupported native file mode '{file.Mode}'.");
        }
    }

    internal static string NormalizeRelative(string path) =>
        string.Join("/", path.Trim().Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(part => part != "."));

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

    internal static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    internal static NativeClientPatchState ReadState(string path) =>
        JsonSerializer.Deserialize<NativeClientPatchState>(File.ReadAllText(path), JsonOptions) ??
        throw new InvalidDataException($"Invalid native patch state: {path}");

    private static void WriteState(string path, NativeClientPatchState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(state, JsonOptions));
        File.Move(path + ".tmp", path);
    }
}
