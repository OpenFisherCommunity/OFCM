namespace Rf4.Ofcm.Core;

public static class ModRuntimeKinds
{
    public const string None = "none";
    public const string Managed = "managed";
    public const string Native = "native";
    public const string Declarative = "declarative";
}

public static class ModScopes
{
    public const string Player = "player";
    public const string Global = "global";
}

public sealed class HookDescriptor
{
    public string Id { get; init; } = string.Empty;
    public string Module { get; init; } = "GameAssembly.dll";
    public string? Export { get; init; }
    public string? Rva { get; init; }
    public string? Pattern { get; init; }
    public string? Prologue { get; init; }
    public string Mode { get; init; } = "inline";
}

public sealed record NativePatchVariant(string Source, string BaseSha256, string TargetSha256);

public sealed class NativeClientFile
{
    public const string Additive = "unityfs-additive";
    public string? Merge { get; init; }
    public string Id { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string Mode { get; init; } = "copy";
    public string? BaseSha256 { get; init; }
    public IReadOnlyList<NativePatchVariant> Variants { get; init; } = Array.Empty<NativePatchVariant>();
    public string TargetSha256 { get; init; } = string.Empty;
    public bool Backup { get; init; } = true;
    public bool Required { get; init; } = true;
}

public sealed class NativeBuildScene
{
    public string SceneName { get; init; } = string.Empty;
    public string SceneAssetPath { get; init; } = string.Empty;
    public int SceneBuildIndex { get; init; }
    public string SceneFile { get; init; } = string.Empty;
}

public sealed class NativeManagedScene
{
    public string SceneName { get; init; } = string.Empty;
    public string SceneAssetPath { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
}

public sealed class NativeBaselineManifest
{
    public string? GlobalGameManagersSha256 { get; init; }
}

public sealed class NativeClientManifest
{
    public IReadOnlyList<NativeClientFile> Files { get; init; } = Array.Empty<NativeClientFile>();
    public IReadOnlyList<NativeBuildScene> BuildScenes { get; init; } = Array.Empty<NativeBuildScene>();
    public IReadOnlyList<NativeManagedScene> ManagedScenes { get; init; } = Array.Empty<NativeManagedScene>();
    public NativeBaselineManifest? Baseline { get; init; }
    public string? Region { get; init; }
}

public sealed class ClientModManifest
{
    public bool Enabled { get; init; } = true;
    public string Runtime { get; init; } = "auto";
    public string? Entry { get; init; }
    public string? EntryType { get; init; }
    public string? ContentProvider { get; init; }
    public string? NativeEntry { get; init; }
    public IReadOnlyList<string> ContentFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> RequiredFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Capabilities { get; init; } = Array.Empty<string>();
    public IReadOnlyList<HookDescriptor> Hooks { get; init; } = Array.Empty<HookDescriptor>();
    public NativeClientManifest? Native { get; init; }
}
