namespace Rf4.Ofcm.Core;

public sealed class ServerModManifest
{
    public bool Enabled { get; init; } = true;
    public bool Required { get; init; } = true;
    public string Protocol { get; init; } = "ofcm.mod.v1";
    public string Runtime { get; init; } = "sidecar";
    public string? Entry { get; init; }
    public IReadOnlyList<string> ContentFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Capabilities { get; init; } = Array.Empty<string>();
    public string? ExpectedClientContentHash { get; init; }
    public int StateSchemaVersion { get; init; } = 1;
    public string? ConfigWireDirectory { get; init; }
    public IReadOnlyDictionary<string, string> Settings { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

public sealed class SharedModManifest
{
    public string ContractFile { get; init; } = "shared/contract.json";
    public int ContractVersion { get; init; } = 1;
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
}

public sealed class ModManifest
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string ApiVersion { get; init; } = string.Empty;
    public Rf4.Ofcm.Api.OfcmRuntimeRequirements RequiresRuntime { get; init; } = Rf4.Ofcm.Api.OfcmRuntimeRequirements.None;
    public string GameVersion { get; init; } = "*";
    public string Scope { get; init; } = ModScopes.Player;
    public string Runtime { get; init; } = ModRuntimeKinds.None;
    public string? NativeEntry { get; init; }
    public IReadOnlyList<HookDescriptor> Hooks { get; init; } = Array.Empty<HookDescriptor>();
    public ClientModManifest? Client { get; init; }
    public NativeClientManifest? Native { get; init; }
    public bool Enabled { get; init; } = true;
    public string? EntryAssembly { get; init; }
    public string? EntryType { get; init; }
    public IReadOnlyList<string> Dependencies { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> LoadAfter { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ContentFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> LibraryPaths { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> NativeLibraryPaths { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Capabilities { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, string> Settings { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
    public ServerModManifest? Server { get; init; }
    public SharedModManifest? Shared { get; init; }

    public string DirectoryPath { get; init; } = string.Empty;
    public string ManifestPath { get; init; } = string.Empty;


    public ModManifest WithEnabled(bool enabled) => new()
    {
        Id = Id,
        Name = Name,
        Version = Version,
        ApiVersion = ApiVersion,
        RequiresRuntime = RequiresRuntime,
        GameVersion = GameVersion,
        Scope = Scope,
        Runtime = Runtime,
        NativeEntry = NativeEntry,
        Hooks = Hooks,
        Client = Client,
        Native = Native,
        Enabled = enabled,
        EntryAssembly = EntryAssembly,
        EntryType = EntryType,
        Dependencies = Dependencies,
        LoadAfter = LoadAfter,
        ContentFiles = ContentFiles,
        LibraryPaths = LibraryPaths,
        NativeLibraryPaths = NativeLibraryPaths,
        Capabilities = Capabilities,
        Settings = Settings,
        Server = Server,
        Shared = Shared,
        DirectoryPath = DirectoryPath,
        ManifestPath = ManifestPath
    };
    public IEnumerable<string> AllOrderingRequirements =>
        Dependencies.Concat(LoadAfter).Distinct(StringComparer.Ordinal);
}
