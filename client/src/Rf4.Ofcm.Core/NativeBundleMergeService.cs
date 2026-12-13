using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using static Rf4.Ofcm.Core.NativeClientPatchService;

namespace Rf4.Ofcm.Core;

/// <summary>Owns generated files until the caller completes Apply or Reconcile.</summary>
public sealed class NativeBundleMergeService : IDisposable
{
    public NativeClientPatchPlan Plan { get; private set; }
    private readonly string? directory;

    private NativeBundleMergeService(NativeClientPatchPlan plan, string? directory)
    {
        Plan = plan;
        this.directory = directory;
    }

    private static IEnumerable<NativeClientPatchEntry[]> Groups(NativeClientPatchPlan plan) =>
        plan.Files.GroupBy(f => NormalizeRelative(f.TargetRelativePath), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(f => f.OwnerModId, StringComparer.Ordinal).ToArray());

    private static string Fingerprint(NativeClientPatchEntry[] files)
    {
        var first = files[0];
        if (files.Any(f => f.Merge != NativeClientFile.Additive || !f.Required || !f.Backup ||
            f.Mode != "qdp" || f.Status != NativePatchStatuses.Pending ||
            f.BaseSha256 == null || f.BaseSha256 != first.BaseSha256 ||
            !string.Equals(f.BaselinePath, first.BaselinePath, StringComparison.OrdinalIgnoreCase)) ||
            files.Select(f => f.OwnerModId).Distinct(StringComparer.Ordinal).Count() != files.Length)
            throw new InvalidDataException($"A common original bundle is required for {first.TargetRelativePath}.");

        var inputs = files.Select(f => new
        {
            f.OwnerModId, f.Id, f.Mode, f.BaseSha256, f.TargetSha256,
            Source = Sha256File(f.SourcePath)
        });
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { version = 1, inputs })));
    }

    // Only skip rebuilding when the entire installation is still the verified transaction.
    public static bool IsCurrent(NativeClientPatchPlan plan, string gameDirectory)
    {
        if (plan.HasBlockingIssues || !plan.RequiresComposition || plan.ManagedScenes.Any(s => s.BuildIndex < 0)) return false;
        var path = Path.Combine(gameDirectory, ".ofcm", "native", "state.json");
        if (!File.Exists(path)) return false;
        var state = ReadState(path);
        var desired = Groups(plan).Where(g => g.Length > 1 || g[0].Status == NativePatchStatuses.Pending).ToArray();
        if (desired.Length != state.Files.Count) return false;
        foreach (var group in desired)
        {
            var row = state.Files.SingleOrDefault(r => string.Equals(r.TargetRelativePath,
                group[0].TargetRelativePath, StringComparison.OrdinalIgnoreCase));
            if (row == null || (group[0].Merge == null ? !Matches(row, group[0]) : row.CompositionHash != Fingerprint(group)))
                return false;
        }
        var problems = CheckTransaction(state, gameDirectory, allowRestored: false);
        if (problems.Count > 0) throw new InvalidDataException(string.Join(Environment.NewLine, problems));
        return true;
    }

    public static NativeBundleMergeService Prepare(NativeClientPatchPlan plan, string gameDirectory,
        string pythonExecutable, string toolPath)
    {
        if (plan.HasBlockingIssues || !plan.RequiresComposition) return new(plan, null);
        var root = Path.Combine(Path.GetFullPath(gameDirectory), ".ofcm", "native", "compose", Guid.NewGuid().ToString("N"));
        var session = new NativeBundleMergeService(plan, Directory.CreateDirectory(root).FullName);
        try
        {
            var files = new List<NativeClientPatchEntry>();
            foreach (var group in Groups(plan))
            {
                if (group.Length == 1 && group[0].Merge == null)
                {
                    files.Add(group[0]);
                    continue;
                }
                var folder = Directory.CreateDirectory(Path.Combine(root, files.Count.ToString()));
                files.Add(Compose(group, folder.FullName, pythonExecutable, toolPath));
            }
            session.Plan = new NativeClientPatchPlan
            {
                Files = files, Issues = plan.Issues, Region = plan.Region,
                BuildScenes = plan.BuildScenes, ManagedScenes = plan.ManagedScenes,
                BaselineGlobalGameManagersSha256 = plan.BaselineGlobalGameManagersSha256
            };
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private static NativeClientPatchEntry Compose(NativeClientPatchEntry[] group, string folder,
        string pythonExecutable, string toolPath)
    {
        var fingerprint = Fingerprint(group);
        var first = group[0];
        var owners = string.Join(", ", group.Select(f => f.OwnerModId));
        var output = Path.Combine(folder, "merged");
        var info = new ProcessStartInfo(pythonExecutable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            ArgumentList = { "-I", "-B", "-X", "utf8", toolPath, "--base", first.BaselinePath }
        };
        for (var i = 0; i < group.Length; i++)
        {
            var file = group[i];
            var input = Path.Combine(folder, $"donor-{i}");
            Qdp1Codec.DecodeFile(file.SourcePath, first.BaselinePath, input);
            if (Sha256File(input) != file.TargetSha256)
                throw new InvalidDataException($"Bundle donor hash mismatch for {file.Id}.");
            info.ArgumentList.Add("--input");
            info.ArgumentList.Add(input);
        }

        if (group.Length == 1)
        {
            output = Path.Combine(folder, "donor-0");
            info.ArgumentList.Add("--check-only");
        }
        else
        {
            info.ArgumentList.Add("--output");
            info.ArgumentList.Add(output);
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Cannot start bundle merger.");
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0 || !File.Exists(output))
            throw new InvalidDataException($"Cannot merge {first.TargetRelativePath} ({owners}): {error.Trim()}");
        return new NativeClientPatchEntry
        {
            Id = "bundle." + fingerprint, OwnerModId = owners, SourcePath = output,
            TargetPath = first.TargetPath, TargetRelativePath = first.TargetRelativePath,
            BaseSha256 = first.BaseSha256, TargetSha256 = group.Length == 1 ? first.TargetSha256 : Sha256File(output),
            CompositionHash = fingerprint, Message = $"Merged {group.Length} additive contributions."
        };
    }

    public void Dispose()
    {
        if (directory != null && Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
