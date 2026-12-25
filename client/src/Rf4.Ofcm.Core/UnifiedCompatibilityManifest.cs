using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rf4.Ofcm.Core;

public sealed class UnifiedCompatibilityManifest
{
    public int Schema { get; set; }
    public string? GameVersion { get; set; }
    public string? ApiVersion { get; set; }
    public CompatibilityIdentity? Compatibility { get; set; }
}

public sealed class CompatibilityIdentity
{
    public string? OfcmCommit { get; set; }
    public string? SimulatorCommit { get; set; }
    public string? OfcmApi { get; set; }
    public string? Rf4ssHostApi { get; set; }
    public string[]? Capabilities { get; set; }
}

public sealed class BackendBuildInfo
{
    public string? Component { get; set; }
    public string? HostApi { get; set; }
    public string? GameVersion { get; set; }
    public string? GitCommit { get; set; }
    public string? Commit { get; set; }
    public string[]? Capabilities { get; set; }
}

public sealed record CompatibilityIssue(string Code, string Message, string Path);

public sealed class CompatibilityValidationResult
{
    public CompatibilityValidationResult(string manifestPath, string? backendInfoPath, IReadOnlyList<CompatibilityIssue> issues)
    {
        ManifestPath = manifestPath;
        BackendInfoPath = backendInfoPath;
        Issues = issues;
    }

    public string ManifestPath { get; }
    public string? BackendInfoPath { get; }
    public IReadOnlyList<CompatibilityIssue> Issues { get; }
    public bool IsValid => Issues.Count == 0;
}

public static class UnifiedCompatibilityValidator
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static CompatibilityValidationResult Validate(
        string baseDirectory,
        string manifestRelativePath,
        string backendInfoRelativePath,
        string gameVersion,
        string ofcmApiVersion)
    {
        var issues = new List<CompatibilityIssue>();
        string manifestPath;
        try
        {
            manifestPath = ResolveRelative(baseDirectory, manifestRelativePath);
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            return new CompatibilityValidationResult(manifestRelativePath, null,
                new[] { new CompatibilityIssue("compatibility.path", $"Invalid manifest path: {e.Message}", manifestRelativePath) });
        }

        if (!File.Exists(manifestPath))
        {
            issues.Add(new("compatibility.manifest.missing", "Unified compatibility manifest is missing.", manifestRelativePath));
            return new CompatibilityValidationResult(manifestPath, null, issues);
        }

        UnifiedCompatibilityManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<UnifiedCompatibilityManifest>(File.ReadAllText(manifestPath), Json)
                ?? throw new JsonException("manifest is empty");
            if (manifest.Schema != 1) throw new JsonException("schema must be 1");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            issues.Add(new("compatibility.manifest.invalid", $"Cannot read unified compatibility manifest: {e.Message}", manifestRelativePath));
            return new CompatibilityValidationResult(manifestPath, null, issues);
        }

        var identity = manifest.Compatibility ?? new CompatibilityIdentity
        {
            OfcmApi = manifest.ApiVersion,
        };
        var expectedGame = manifest.GameVersion;
        if (!string.Equals(expectedGame, gameVersion, StringComparison.Ordinal))
            issues.Add(new("compatibility.game_version", $"Manifest targets game {expectedGame ?? "<missing>"}, current client is {gameVersion}.", manifestRelativePath));
        if (!string.Equals(identity.OfcmApi, ofcmApiVersion, StringComparison.Ordinal))
            issues.Add(new("compatibility.ofcm_api", $"Manifest OFCM API is {identity.OfcmApi ?? "<missing>"}, current manager is {ofcmApiVersion}.", manifestRelativePath));
        if (string.IsNullOrWhiteSpace(identity.OfcmCommit))
            issues.Add(new("compatibility.ofcm_commit", "Manifest does not identify the OFCM build commit.", manifestRelativePath));
        if (string.IsNullOrWhiteSpace(identity.SimulatorCommit))
            issues.Add(new("compatibility.rf4ss_commit", "Manifest does not identify the backend build commit.", manifestRelativePath));
        if (string.IsNullOrWhiteSpace(identity.Rf4ssHostApi))
            issues.Add(new("compatibility.host_api", "Manifest does not identify the backend Host API.", manifestRelativePath));

        string? backendInfoPath = null;
        try { backendInfoPath = ResolveRelative(baseDirectory, backendInfoRelativePath); }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            issues.Add(new("compatibility.backend_path", $"Invalid backend build-info path: {e.Message}", backendInfoRelativePath));
        }
        BackendBuildInfo? backend = null;
        if (backendInfoPath is not null && File.Exists(backendInfoPath))
        {
            try { backend = JsonSerializer.Deserialize<BackendBuildInfo>(File.ReadAllText(backendInfoPath), Json); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            { issues.Add(new("compatibility.backend_info.invalid", $"Cannot read backend build info: {e.Message}", backendInfoRelativePath)); }
        }
        else
        {
            issues.Add(new("compatibility.backend_info.missing", "Backend build-info is missing.", backendInfoRelativePath));
        }
        if (backend is not null)
        {
            if (!string.Equals(backend.GameVersion, gameVersion, StringComparison.Ordinal))
                issues.Add(new("compatibility.backend_game_version", $"Backend targets game {backend.GameVersion ?? "<missing>"}, client is {gameVersion}.", backendInfoRelativePath));
            if (!string.Equals(backend.HostApi, identity.Rf4ssHostApi, StringComparison.Ordinal))
                issues.Add(new("compatibility.host_api", $"Backend Host API is {backend.HostApi ?? "<missing>"}, manifest requires {identity.Rf4ssHostApi ?? "<missing>"}.", backendInfoRelativePath));
            var backendCommit = backend.GitCommit ?? backend.Commit;
            if (!string.IsNullOrWhiteSpace(backendCommit) && !string.Equals(backendCommit, identity.SimulatorCommit, StringComparison.Ordinal))
                issues.Add(new("compatibility.rf4ss_commit", $"Backend commit is {backendCommit}, manifest requires {identity.SimulatorCommit}.", backendInfoRelativePath));
            foreach (var capability in identity.Capabilities ?? Array.Empty<string>())
                if (!(backend.Capabilities ?? Array.Empty<string>()).Contains(capability, StringComparer.Ordinal))
                    issues.Add(new("compatibility.capability_missing", $"Backend is missing capability {capability}.", backendInfoRelativePath));
        }
        return new CompatibilityValidationResult(manifestPath, backendInfoPath, issues);
    }

    private static string ResolveRelative(string baseDirectory, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            throw new ArgumentException("Path must be non-empty and relative.", nameof(relativePath));
        var root = Path.GetFullPath(baseDirectory);
        var full = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Path escapes the configured base directory.", nameof(relativePath));
        return full;
    }
}
