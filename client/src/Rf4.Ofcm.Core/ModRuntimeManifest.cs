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

public sealed class ClientModManifest
{
    public bool Enabled { get; init; } = true;
    public string Runtime { get; init; } = "auto";
    public string? Entry { get; init; }
    public string? EntryType { get; init; }
    public string? NativeEntry { get; init; }
    public IReadOnlyList<string> ContentFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Capabilities { get; init; } = Array.Empty<string>();
    public IReadOnlyList<HookDescriptor> Hooks { get; init; } = Array.Empty<HookDescriptor>();
}