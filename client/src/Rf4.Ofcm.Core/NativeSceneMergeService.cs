using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Rf4.Ofcm.Core;

public sealed class NativeSceneBindingState
{
    public int Schema { get; init; } = 1;
    public string UpdatedUtc { get; init; } = string.Empty;
    public int BaselineSceneCount { get; init; }
    public int NextBuildIndex { get; init; }
    public IReadOnlyList<NativeSceneBinding> Scenes { get; init; } = Array.Empty<NativeSceneBinding>();
}

public sealed class NativeSceneBinding
{
    public string SceneKey { get; init; } = string.Empty;
    public string OwnerModId { get; init; } = string.Empty;
    public string SceneName { get; init; } = string.Empty;
    public string SceneAssetPath { get; init; } = string.Empty;
    public string SourceRelativePath { get; init; } = string.Empty;
    public string SourceSha256 { get; init; } = string.Empty;
    public int BuildIndex { get; init; }
    public string UpdatedUtc { get; init; } = string.Empty;
}

public sealed class NativeSceneMergeResult
{
    public bool Ok { get; init; }
    public NativeClientPatchPlan Plan { get; init; } = new();
    public string? BaselinePath { get; init; }
    public string? MergedGlobalGameManagersPath { get; init; }
    public int BaselineSceneCount { get; init; }
    public IReadOnlyList<string> Messages { get; init; } = Array.Empty<string>();
}

public static class NativeSceneMergeService
{
    private const string StateDirectoryName = ".ofcm/native";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static NativeSceneMergeResult Prepare(
        NativeClientPatchPlan plan,
        string gameDirectory,
        string pythonExecutable,
        string toolPath,
        bool persistBindings)
    {
        if (plan.ManagedScenes.Count == 0)
        {
            return new NativeSceneMergeResult { Ok = true, Plan = plan };
        }
        if (plan.HasBlockingIssues)
        {
            return Failure(plan, plan.Issues.Select(issue => issue.ToString()).ToArray());
        }

        var gameRoot = Path.GetFullPath(gameDirectory);
        var nativeStateDirectory = Path.Combine(
            gameRoot,
            StateDirectoryName.Replace('/', Path.DirectorySeparatorChar));
        var baselinePath = Path.Combine(nativeStateDirectory, "baseline", "globalgamemanagers");
        var bindingPath = Path.Combine(nativeStateDirectory, "scene-bindings.json");

        try
        {
            EnsureBaseline(plan, gameRoot, baselinePath);
            var baselineReport = InvokeTool(
                pythonExecutable,
                toolPath,
                new[] { "inspect", "--baseline", baselinePath });
            var baselineSceneCount = ReadRequiredInt(baselineReport, "sceneCount");
            var bindings = LoadBindings(bindingPath, baselineSceneCount);
            var assigned = Allocate(plan.ManagedScenes, bindings, baselineSceneCount, OccupiedLevels(plan, gameRoot));
            var generatedPath = GenerateMergedGlobal(
                baselinePath,
                nativeStateDirectory,
                baselineSceneCount,
                assigned,
                pythonExecutable,
                toolPath);

            var nextBindings = new NativeSceneBindingState
            {
                UpdatedUtc = DateTime.UtcNow.ToString("O"),
                BaselineSceneCount = baselineSceneCount,
                NextBuildIndex = Math.Max(
                    bindings.NextBuildIndex,
                    assigned.Count == 0 ? baselineSceneCount : assigned.Max(row => row.BuildIndex) + 1),
                Scenes = MergeBindings(bindings.Scenes, assigned)
            };
            var preparedPlan = AddGeneratedFiles(plan, assigned, generatedPath, gameRoot);
            if (persistBindings)
            {
                WriteJson(bindingPath, nextBindings);
            }

            return new NativeSceneMergeResult
            {
                Ok = true,
                Plan = preparedPlan,
                BaselinePath = baselinePath,
                MergedGlobalGameManagersPath = generatedPath,
                BaselineSceneCount = baselineSceneCount,
                Messages = assigned
                    .OrderBy(row => row.BuildIndex)
                    .Select(row => $"allocated buildIndex={row.BuildIndex} -> rf4_x64_Data/level{row.BuildIndex} for {row.OwnerModId}/{row.SceneName}")
                    .ToArray()
            };
        }
        catch (Exception exception)
        {
            return Failure(plan, new[] { exception.Message });
        }
    }

    private static NativeSceneMergeResult Failure(NativeClientPatchPlan plan, IReadOnlyList<string> messages) =>
        new()
        {
            Ok = false,
            Plan = plan,
            Messages = messages
        };

    private static void EnsureBaseline(NativeClientPatchPlan plan, string gameRoot, string baselinePath)
    {
        var expectedHash = plan.BaselineGlobalGameManagersSha256?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(expectedHash))
        {
            throw new InvalidOperationException("Managed scenes require one shared globalgamemanagers baseline hash.");
        }

        var dataDirectory = Path.Combine(gameRoot, "rf4_x64_Data");
        var statePath = Path.Combine(gameRoot, StateDirectoryName.Replace('/', Path.DirectorySeparatorChar), "state.json");
        var candidate = FindInstalledBackup(statePath, expectedHash) ??
                        FindMatchingFile(Path.Combine(dataDirectory, "globalgamemanagers"), expectedHash);
        if (candidate is null)
        {
            throw new InvalidOperationException(
                "Unable to bootstrap a clean globalgamemanagers baseline. Restore any existing OFCM native " +
                $"transaction first and verify the client matches SHA-256 {expectedHash}.");
        }

        if (File.Exists(baselinePath))
        {
            var existingHash = Sha256File(baselinePath);
            if (!string.Equals(existingHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Stored clean baseline hash mismatch. Expected {expectedHash}, got {existingHash}: {baselinePath}");
            }
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(baselinePath)!);
        var temporary = baselinePath + ".tmp";
        File.Copy(candidate, temporary, overwrite: true);
        var copiedHash = Sha256File(temporary);
        if (!string.Equals(copiedHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(temporary);
            throw new InvalidOperationException(
                $"Baseline bootstrap hash mismatch. Expected {expectedHash}, got {copiedHash}.");
        }
        File.Move(temporary, baselinePath, overwrite: true);
    }

    private static string? FindInstalledBackup(string statePath, string expectedHash)
    {
        if (!File.Exists(statePath))
        {
            return null;
        }

        NativeClientPatchState? state;
        try
        {
            state = JsonSerializer.Deserialize<NativeClientPatchState>(File.ReadAllText(statePath), JsonOptions);
        }
        catch
        {
            return null;
        }
        var entry = state?.Files.FirstOrDefault(file =>
            string.Equals(file.TargetRelativePath, "rf4_x64_Data/globalgamemanagers", StringComparison.OrdinalIgnoreCase));
        if (entry is null || !File.Exists(entry.BackupPath))
        {
            return null;
        }
        return FindMatchingFile(entry.BackupPath, expectedHash);
    }

    private static string? FindMatchingFile(string path, string expectedHash) =>
        File.Exists(path) && string.Equals(Sha256File(path), expectedHash, StringComparison.OrdinalIgnoreCase)
            ? path
            : null;

    private static NativeSceneBindingState LoadBindings(string path, int baselineSceneCount)
    {
        if (!File.Exists(path))
        {
            return new NativeSceneBindingState
            {
                BaselineSceneCount = baselineSceneCount,
                NextBuildIndex = baselineSceneCount
            };
        }

        var state = JsonSerializer.Deserialize<NativeSceneBindingState>(File.ReadAllText(path), JsonOptions) ??
                    throw new InvalidDataException($"Invalid scene binding state: {path}");
        if (state.BaselineSceneCount != baselineSceneCount)
        {
            throw new InvalidOperationException(
                $"Scene binding baseline count changed from {state.BaselineSceneCount} to {baselineSceneCount}. " +
                "Restore and regenerate bindings from the matching client baseline.");
        }
        return state;
    }

    private static HashSet<int> OccupiedLevels(NativeClientPatchPlan plan, string gameRoot)
    {
        var occupied = plan.BuildScenes.Select(s => s.SceneBuildIndex).ToHashSet();
        var statePath = Path.Combine(gameRoot, StateDirectoryName, "state.json");
        var created = File.Exists(statePath)
            ? NativeClientPatchService.ReadState(statePath).Files.Where(f => !f.OriginalExists)
                .Select(f => f.TargetRelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existing = Directory.EnumerateFileSystemEntries(Path.Combine(gameRoot, "rf4_x64_Data"))
            .Select(path => "rf4_x64_Data/" + Path.GetFileName(path)).Where(path => !created.Contains(path));
        const string prefix = "rf4_x64_Data/level";
        foreach (var path in existing.Concat(plan.Files.Select(f => f.TargetRelativePath)))
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(path.AsSpan(prefix.Length), out var index) && index >= 0)
                occupied.Add(index);
        return occupied;
    }

    private static List<NativeSceneBinding> Allocate(
        IReadOnlyList<NativeManagedSceneClaim> claims,
        NativeSceneBindingState state,
        int baselineSceneCount,
        HashSet<int> occupied)
    {
        if (state.Schema != 1 || state.Scenes.Any(row => row.BuildIndex < baselineSceneCount) ||
            state.Scenes.DistinctBy(row => row.BuildIndex).Count() != state.Scenes.Count)
            throw new InvalidDataException("Invalid or duplicate persisted scene build index.");
        var previous = state.Scenes.ToDictionary(row => row.SceneKey, StringComparer.Ordinal);
        var used = new HashSet<int>(state.Scenes.Select(row => row.BuildIndex));
        var next = Math.Max(
            baselineSceneCount,
            Math.Max(state.NextBuildIndex, used.Count == 0 ? baselineSceneCount : checked(used.Max() + 1)));
        used.UnionWith(occupied);
        var result = new List<NativeSceneBinding>();
        foreach (var claim in claims
                     .OrderBy(row => row.OwnerModId, StringComparer.Ordinal)
                     .ThenBy(row => row.SceneName, StringComparer.Ordinal))
        {
            var key = $"{claim.OwnerModId}\n{claim.SceneName}";
            var buildIndex = previous.TryGetValue(key, out var bound) && !occupied.Contains(bound.BuildIndex)
                ? bound.BuildIndex
                : AllocateIndex(used, ref next, baselineSceneCount);
            used.Add(buildIndex);
            result.Add(new NativeSceneBinding
            {
                SceneKey = key,
                OwnerModId = claim.OwnerModId,
                SceneName = claim.SceneName,
                SceneAssetPath = claim.SceneAssetPath,
                SourceRelativePath = claim.SourceRelativePath,
                SourceSha256 = claim.SourceSha256,
                BuildIndex = buildIndex,
                UpdatedUtc = DateTime.UtcNow.ToString("O")
            });
        }
        return result;
    }

    private static int AllocateIndex(HashSet<int> used, ref int next, int baselineSceneCount)
    {
        next = Math.Max(next, baselineSceneCount);
        while (used.Contains(next))
        {
            next = checked(next + 1);
        }
        return checked(next++);
    }

    private static IReadOnlyList<NativeSceneBinding> MergeBindings(
        IReadOnlyList<NativeSceneBinding> existing,
        IReadOnlyList<NativeSceneBinding> active)
    {
        var rows = existing.ToDictionary(row => row.SceneKey, StringComparer.Ordinal);
        foreach (var binding in active)
        {
            rows[binding.SceneKey] = binding;
        }
        return rows.Values
            .OrderBy(row => row.BuildIndex)
            .ThenBy(row => row.SceneKey, StringComparer.Ordinal)
            .ToArray();
    }

    private static string GenerateMergedGlobal(
        string baselinePath,
        string nativeStateDirectory,
        int baselineSceneCount,
        IReadOnlyList<NativeSceneBinding> assigned,
        string pythonExecutable,
        string toolPath)
    {
        var generatedDirectory = Path.Combine(nativeStateDirectory, "generated");
        Directory.CreateDirectory(generatedDirectory);
        var assignmentKey = string.Join(
            ";",
            assigned.OrderBy(row => row.BuildIndex)
                .Select(row => $"{row.BuildIndex}:{row.SceneAssetPath}"));
        var assignmentHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(assignmentKey)))
            .ToLowerInvariant()[..16];
        var generatedPath = Path.Combine(generatedDirectory, $"globalgamemanagers.{assignmentHash}");

        var requestPath = Path.Combine(generatedDirectory, $"request.{assignmentHash}.json");
        var request = new
        {
            baseline = baselinePath,
            output = generatedPath,
            expectedBaselineSceneCount = baselineSceneCount,
            scenes = assigned.OrderBy(row => row.BuildIndex).Select(row => new
            {
                ownerModId = row.OwnerModId,
                sceneName = row.SceneName,
                sceneAssetPath = row.SceneAssetPath,
                buildIndex = row.BuildIndex
            })
        };
        WriteJson(requestPath, request);
        try
        {
            var report = InvokeTool(
                pythonExecutable,
                toolPath,
                new[] { "merge", "--request", requestPath });
            var reportedOutput = ReadRequiredString(report, "output");
            if (!string.Equals(Path.GetFullPath(reportedOutput), Path.GetFullPath(generatedPath), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Native scene tool reported an unexpected output path.");
            }
            var reportedHash = ReadRequiredString(report, "outputSha256");
            var actualHash = Sha256File(generatedPath);
            if (!string.Equals(reportedHash, actualHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Merged globalgamemanagers hash mismatch. Tool={reportedHash}, actual={actualHash}.");
            }
            return generatedPath;
        }
        finally
        {
            File.Delete(requestPath);
        }
    }

    private static NativeClientPatchPlan AddGeneratedFiles(
        NativeClientPatchPlan plan,
        IReadOnlyList<NativeSceneBinding> assigned,
        string generatedGlobalPath,
        string gameRoot)
    {
        var files = plan.Files.ToList();
        var targets = new HashSet<string>(
            files.Select(file => file.TargetRelativePath),
            StringComparer.OrdinalIgnoreCase);
        AddGeneratedFile(
            files,
            targets,
            "ofcm.native",
            "scene-merge.globalgamemanagers",
            generatedGlobalPath,
            "rf4_x64_Data/globalgamemanagers",
            gameRoot);
        var sources = plan.ManagedScenes.ToDictionary(
            scene => $"{scene.OwnerModId}\n{scene.SceneName}",
            scene => scene.SourcePath,
            StringComparer.Ordinal);
        var assignments = assigned.ToDictionary(scene => scene.SceneKey, StringComparer.Ordinal);
        foreach (var claim in plan.ManagedScenes)
        {
            var assignment = assignments[$"{claim.OwnerModId}\n{claim.SceneName}"];
            claim.BuildIndex = assignment.BuildIndex;
            claim.TargetRelativePath = $"rf4_x64_Data/level{assignment.BuildIndex}";
        }
        foreach (var scene in assigned.OrderBy(row => row.BuildIndex))
        {
            var target = $"rf4_x64_Data/level{scene.BuildIndex}";
            AddGeneratedFile(
                files,
                targets,
                scene.OwnerModId,
                $"managed-scene.{scene.SceneName}",
                sources[scene.SceneKey],
                target,
                gameRoot);
        }
        return new NativeClientPatchPlan
        {
            Files = files,
            BuildScenes = plan.BuildScenes,
            ManagedScenes = plan.ManagedScenes,
            Issues = plan.Issues,
            Region = plan.Region,
            BaselineGlobalGameManagersSha256 = plan.BaselineGlobalGameManagersSha256
        };
    }

    private static void AddGeneratedFile(
        ICollection<NativeClientPatchEntry> files,
        ISet<string> targets,
        string owner,
        string id,
        string source,
        string target,
        string gameRoot)
    {
        if (!targets.Add(target))
        {
            throw new InvalidOperationException($"Managed scene generation collides with native target '{target}'.");
        }
        files.Add(new NativeClientPatchEntry
        {
            Id = $"{owner}.{id}",
            OwnerModId = owner,
            SourcePath = source,
            TargetRelativePath = target,
            TargetPath = Path.Combine(gameRoot, target.Replace('/', Path.DirectorySeparatorChar)),
            Mode = "copy",
            TargetSha256 = Sha256File(source),
            Backup = true,
            Required = true,
            Status = NativePatchStatuses.Pending,
            Message = "Generated by the OFCM native scene merger."
        });
    }

    private static JsonElement InvokeTool(string pythonExecutable, string toolPath, IReadOnlyList<string> arguments)
    {
        if (string.IsNullOrWhiteSpace(pythonExecutable))
        {
            throw new ArgumentException("Python executable is required for native scene merging.");
        }
        if (!File.Exists(toolPath))
        {
            throw new FileNotFoundException("OFCM native scene tool not found.", toolPath);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = pythonExecutable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-B");
        startInfo.ArgumentList.Add(toolPath);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        using var process = Process.Start(startInfo) ??
                            throw new InvalidOperationException("Unable to start the OFCM native scene tool.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var stdout = stdoutTask.GetAwaiter().GetResult();
        var stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Native scene tool failed with exit code {process.ExitCode}: {stderr.Trim()}");
        }
        try
        {
            using var document = JsonDocument.Parse(stdout);
            return document.RootElement.Clone();
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"Native scene tool returned invalid JSON: {stdout.Trim()}", exception);
        }
    }

    private static int ReadRequiredInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || !value.TryGetInt32(out var result))
        {
            throw new InvalidDataException($"Native scene tool response is missing integer '{name}'.");
        }
        return result;
    }

    private static string ReadRequiredString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Native scene tool response is missing string '{name}'.");
        }
        return value.GetString() ?? string.Empty;
    }

    private static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    private static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions));
    }
}
