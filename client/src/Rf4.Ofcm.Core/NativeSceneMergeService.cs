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
    private const string AssetsBaselineHash = "ea1ad1937f0b849e8839a84e32611075aa3a2403a6d32a7253e666a5e01b2885";
    private const string ChartsBaselineHash = "bb896dab75afa0643f596a297ba9ebe198685bb5ba5aa1a9d8354a0adc6d8d33";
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
            var assigned = Allocate(plan.ManagedScenes, bindings, baselineSceneCount);
            var generatedPath = GenerateMergedGlobal(
                baselinePath,
                nativeStateDirectory,
                baselineSceneCount,
                assigned,
                plan.Media,
                gameRoot,
                pythonExecutable,
                toolPath);

            var nextBindings = new NativeSceneBindingState
            {
                UpdatedUtc = DateTime.UtcNow.ToString("O"),
                BaselineSceneCount = baselineSceneCount,
                NextBuildIndex = checked(baselineSceneCount + assigned.Count),
                Scenes = assigned.OrderBy(row => row.BuildIndex).ToArray()
            };
            // Preparing or inspecting a candidate must never replace working bindings.
            var preparedPlan = AddGeneratedFiles(plan, assigned, generatedPath, gameRoot, persistBindings ? nextBindings : null);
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

    private static string? FindInstalledBackup(string statePath, string expectedHash, string target = "rf4_x64_Data/globalgamemanagers")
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
            string.Equals(file.TargetRelativePath, target, StringComparison.OrdinalIgnoreCase));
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

    private static List<NativeSceneBinding> Allocate(
        IReadOnlyList<NativeManagedSceneClaim> claims,
        NativeSceneBindingState state,
        int baselineSceneCount)
    {
        // Only active scenes occupy the dense append range. An old key never claims another map's slot.
        var limit = checked(baselineSceneCount + claims.Count);
        var active = claims.Select(row => $"{row.OwnerModId}\n{row.SceneName}").ToHashSet(StringComparer.Ordinal);
        if (active.Count != claims.Count) throw new InvalidDataException("Duplicate managed scene identity.");
        var previous = new Dictionary<string, int>(StringComparer.Ordinal);
        var used = new HashSet<int>();
        foreach (var row in state.Scenes.Where(row => active.Contains(row.SceneKey)).OrderBy(row => row.SceneKey, StringComparer.Ordinal))
        {
            if (row.BuildIndex < baselineSceneCount || row.BuildIndex >= limit) continue;
            if (!previous.TryAdd(row.SceneKey, row.BuildIndex) || !used.Add(row.BuildIndex))
                throw new InvalidDataException("Conflicting active scene bindings. Restore the last valid scene bindings.");
        }
        int next = baselineSceneCount;
        var result = new List<NativeSceneBinding>();
        foreach (var claim in claims
                     .OrderBy(row => row.OwnerModId, StringComparer.Ordinal)
                     .ThenBy(row => row.SceneName, StringComparer.Ordinal))
        {
            var key = $"{claim.OwnerModId}\n{claim.SceneName}";
            if (!previous.TryGetValue(key, out var buildIndex))
            {
                while (used.Contains(next)) next++;
                buildIndex = next++;
                used.Add(buildIndex);
            }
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



    private static string MediaBaseline(string gameRoot, string state, string target, string hash)
    {
        var statePath = Path.Combine(state,"state.json");
        return FindInstalledBackup(statePath,hash,target) ?? FindMatchingFile(Path.Combine(gameRoot,target),hash)
            ?? throw new InvalidDataException($"OFCM cannot locate the original 4.0.25034 CN file: {target}");
    }

    private static string GenerateMergedGlobal(
        string baselinePath,
        string nativeStateDirectory,
        int baselineSceneCount,
        IReadOnlyList<NativeSceneBinding> assigned,
        IReadOnlyList<MapMedia> media,
        string gameRoot,
        string pythonExecutable,
        string toolPath)
    {
        var generatedDirectory = Path.Combine(nativeStateDirectory, "generated");
        Directory.CreateDirectory(generatedDirectory);
        var assignmentKey = string.Join(
            ";",
            assigned.OrderBy(row => row.BuildIndex)
                .Select(row => $"{row.BuildIndex}:{row.SceneAssetPath}"));
        string? resourceBase = null, chartBase = null;
        if (media.Count > 0)
        {
            resourceBase=MediaBaseline(gameRoot,nativeStateDirectory,MapMedia.Assets,
                AssetsBaselineHash);
            if (media.Any(x=>x.Paper!=null))
                chartBase=MediaBaseline(gameRoot,nativeStateDirectory,MapMedia.Charts,
                    ChartsBaselineHash);
            assignmentKey+=JsonSerializer.Serialize(media,JsonOptions);
            foreach(var row in media)
                foreach (var src in new[]{row.Card,row.Banner,row.Hero,row.Paper?.Source,row.Paper?.Preview})
                    if (src!=null) assignmentKey+=Sha256File(src);
        }
        var assignmentHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(assignmentKey)))
            .ToLowerInvariant()[..16];
        var generatedPath = Path.Combine(generatedDirectory, $"globalgamemanagers.{assignmentHash}");

        var requestPath = Path.Combine(generatedDirectory, $"request.{assignmentHash}.json");
        var request = new
        {
            baseline = baselinePath,
            output = generatedPath,
            expectedBaselineSceneCount = baselineSceneCount,
            media, resourceBase, chartBase,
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
            if (media.Count>0)
            {
                if (ReadRequiredString(report,"resourceSha256")!=Sha256File(generatedPath+".resources"))
                    throw new InvalidDataException("Travel resources failed validation.");
                if (chartBase!=null && ReadRequiredString(report,"chartSha256")!=Sha256File(generatedPath+".maps"))
                    throw new InvalidDataException("Paper map bundle failed validation.");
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
        string gameRoot,
        NativeSceneBindingState? nextBindings)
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
        if (plan.Media.Count>0)
        {
            AddGeneratedFile(files,targets,"ofcm.native","map-media",generatedGlobalPath+".resources",MapMedia.Assets,gameRoot);
            if (plan.Media.Any(x=>x.Paper!=null))
                AddGeneratedFile(files,targets,"ofcm.native","map-charts",generatedGlobalPath+".maps",MapMedia.Charts,gameRoot);
        }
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
            Media = plan.Media,
            NextBindings = nextBindings,
            Resources = plan.Resources.Concat(assigned.Select(scene => new NativeResourceClaim(
                $"rf4_x64_Data/level{scene.BuildIndex}", "", "scene-file", scene.OwnerModId, scene.SceneName))).ToArray(),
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
            BaseSha256 = target switch
            {
                NativeResourceRegistry.Global => Sha256File(Path.Combine(gameRoot,StateDirectoryName,"baseline","globalgamemanagers")),
                MapMedia.Assets => AssetsBaselineHash,
                MapMedia.Charts => ChartsBaselineHash,
                _ => null
            },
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
