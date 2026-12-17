namespace Rf4.Ofcm.Core;

public sealed class DependencyResolution
{
    public DependencyResolution(IReadOnlyList<ModManifest> ordered, IReadOnlyList<OfcmIssue> issues)
    {
        Ordered = ordered;
        Issues = issues;
    }

    public IReadOnlyList<ModManifest> Ordered { get; }
    public IReadOnlyList<OfcmIssue> Issues { get; }
}

public sealed class DependencyResolver
{
    public DependencyResolution Resolve(
        IEnumerable<ModManifest> manifests,
        string supportedGameVersion,
        Version supportedApiVersion)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        if (string.IsNullOrWhiteSpace(supportedGameVersion))
        {
            throw new ArgumentException("Game version is required.", nameof(supportedGameVersion));
        }
        ArgumentNullException.ThrowIfNull(supportedApiVersion);

        var all = manifests.OrderBy(manifest => manifest.Id, StringComparer.Ordinal).ToList();
        var issues = new List<OfcmIssue>();
        var byId = new Dictionary<string, ModManifest>(StringComparer.Ordinal);

        foreach (var group in all.GroupBy(manifest => manifest.Id, StringComparer.Ordinal))
        {
            var duplicates = group.ToList();
            if (duplicates.Count > 1)
            {
                foreach (var duplicate in duplicates)
                {
                    issues.Add(new OfcmIssue(
                        "dependency",
                        $"Duplicate mod id across {duplicates.Count} manifests.",
                        duplicate.Id));
                }

                continue;
            }

            byId[group.Key] = group.Single();
        }

        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var manifest in byId.Values.Where(manifest => manifest.Enabled))
        {
            if (!ManifestValidation.TryParseVersion(manifest.ApiVersion, out var apiVersion))
            {
                errors[manifest.Id] = $"Invalid apiVersion '{manifest.ApiVersion}'.";
                continue;
            }

            if (apiVersion.Major != supportedApiVersion.Major ||
                apiVersion.Minor > supportedApiVersion.Minor)
            {
                errors[manifest.Id] =
                    $"Requires API {manifest.ApiVersion}, host provides {supportedApiVersion}.";
                continue;
            }

            if (!string.Equals(manifest.GameVersion, "*", StringComparison.Ordinal) &&
                !string.Equals(manifest.GameVersion, supportedGameVersion, StringComparison.Ordinal))
            {
                errors[manifest.Id] =
                    $"Requires game {manifest.GameVersion}, host is {supportedGameVersion}.";
                continue;
            }

            // Reject incomplete installations before resolving dependents or planning native changes.
            if (manifest.Client is { Enabled: true } client)
            {
                var missing = client.RequiredFiles.FirstOrDefault(path => !IsInstalledFile(manifest.DirectoryPath, path));
                if (missing != null)
                    errors[manifest.Id] = $"Missing, inaccessible or linked client.requiredFiles input: {missing}";
            }
        }

        foreach (var manifest in byId.Values.Where(manifest => manifest.Enabled && !errors.ContainsKey(manifest.Id)))
        {
            foreach (var requirement in manifest.Dependencies)
            {
                if (!byId.TryGetValue(requirement, out var dependency))
                {
                    errors[manifest.Id] = $"Missing dependency '{requirement}'.";
                    break;
                }

                if (manifest.Client?.ContentProvider == requirement &&
                    (dependency.Runtime != ModRuntimeKinds.Managed || dependency.Client?.Enabled == false))
                {
                    errors[manifest.Id] = $"Content provider '{requirement}' must have an enabled managed client.";
                    break;
                }

                if (!dependency.Enabled)
                {
                    errors[manifest.Id] = $"Dependency '{requirement}' is disabled.";
                    break;
                }
            }
        }

        PropagateDependencyErrors(byId, errors);
        DetectCycles(byId, errors);
        PropagateDependencyErrors(byId, errors);

        foreach (var item in errors.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            issues.Add(new OfcmIssue("dependency", item.Value, item.Key));
        }

        var ordered = new List<ModManifest>();
        var state = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var manifest in byId.Values
                     .Where(manifest => manifest.Enabled && !errors.ContainsKey(manifest.Id))
                     .OrderBy(manifest => manifest.Id, StringComparer.Ordinal))
        {
            VisitForOrder(manifest.Id, byId, errors, state, ordered);
        }

        return new DependencyResolution(ordered, issues);
    }

    private static bool IsInstalledFile(string root, string path)
    {
        try
        {
            var current = root;
            foreach (var part in path.Split('/'))
            {
                current = Path.Combine(current, part);
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    return false;
            }
            return File.Exists(current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void PropagateDependencyErrors(
        IReadOnlyDictionary<string, ModManifest> byId,
        IDictionary<string, string> errors)
    {
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var manifest in byId.Values
                         .Where(manifest => manifest.Enabled && !errors.ContainsKey(manifest.Id))
                         .OrderBy(manifest => manifest.Id, StringComparer.Ordinal))
            {
                foreach (var requirement in manifest.Dependencies)
                {
                    if (errors.TryGetValue(requirement, out var reason))
                    {
                        errors[manifest.Id] = $"Dependency '{requirement}' failed: {reason}";
                        changed = true;
                        break;
                    }
                }
            }
        }
    }

    private static void DetectCycles(
        IReadOnlyDictionary<string, ModManifest> byId,
        IDictionary<string, string> errors)
    {
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();

        foreach (var manifest in byId.Values
                     .Where(manifest => manifest.Enabled && !errors.ContainsKey(manifest.Id))
                     .OrderBy(manifest => manifest.Id, StringComparer.Ordinal))
        {
            VisitForCycle(manifest.Id, byId, errors, state, stack);
        }
    }

    private static void VisitForCycle(
        string id,
        IReadOnlyDictionary<string, ModManifest> byId,
        IDictionary<string, string> errors,
        IDictionary<string, int> state,
        IList<string> stack)
    {
        if (state.TryGetValue(id, out var currentState))
        {
            if (currentState == 2)
            {
                return;
            }

            if (currentState == 1)
            {
                var cycleStart = stack.IndexOf(id);
                var cycle = cycleStart >= 0 ? stack.Skip(cycleStart).Concat(new[] { id }) : new[] { id };
                var cycleText = string.Join(" -> ", cycle);
                foreach (var cycleId in cycle.Distinct(StringComparer.Ordinal))
                {
                    errors[cycleId] = $"Dependency cycle detected: {cycleText}.";
                }
            }

            return;
        }

        state[id] = 1;
        stack.Add(id);

        if (byId.TryGetValue(id, out var manifest))
        {
            foreach (var requirement in manifest.AllOrderingRequirements
                         .OrderBy(value => value, StringComparer.Ordinal))
            {
                if (byId.TryGetValue(requirement, out var dependency) &&
                    dependency.Enabled &&
                    !errors.ContainsKey(requirement))
                {
                    VisitForCycle(requirement, byId, errors, state, stack);
                }
            }
        }

        stack.RemoveAt(stack.Count - 1);
        state[id] = 2;
    }

    private static void VisitForOrder(
        string id,
        IReadOnlyDictionary<string, ModManifest> byId,
        IReadOnlyDictionary<string, string> errors,
        IDictionary<string, int> state,
        IList<ModManifest> ordered)
    {
        if (state.ContainsKey(id))
        {
            return;
        }

        state[id] = 1;
        var manifest = byId[id];
        foreach (var requirement in manifest.AllOrderingRequirements
                     .OrderBy(value => value, StringComparer.Ordinal))
        {
            if (byId.TryGetValue(requirement, out var dependency) &&
                dependency.Enabled &&
                !errors.ContainsKey(requirement))
            {
                VisitForOrder(requirement, byId, errors, state, ordered);
            }
        }

        state[id] = 2;
        ordered.Add(manifest);
    }
}
