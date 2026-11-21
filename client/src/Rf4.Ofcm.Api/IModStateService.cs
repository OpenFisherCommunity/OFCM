namespace Rf4.Ofcm.Api;

public sealed class ModStateSnapshot
{
    public ModStateSnapshot(string modId, long revision, string stateJson, DateTimeOffset updatedAt)
    {
        ModId = modId;
        Revision = revision;
        StateJson = stateJson;
        UpdatedAt = updatedAt;
    }

    public string ModId { get; }
    public long Revision { get; }
    public string StateJson { get; }
    public DateTimeOffset UpdatedAt { get; }
}

public sealed class ModStateUpdateResult
{
    public ModStateUpdateResult(bool ok, ModStateSnapshot? snapshot, string? error = null)
    {
        Ok = ok;
        Snapshot = snapshot;
        Error = error;
    }

    public bool Ok { get; }
    public ModStateSnapshot? Snapshot { get; }
    public string? Error { get; }
}

public interface IModStateService
{
    long Revision { get; }
    ModStateSnapshot? Current { get; }
    event Action<ModStateSnapshot>? Changed;

    Task<ModStateSnapshot?> RefreshAsync(CancellationToken cancellationToken = default);

    Task<ModStateUpdateResult> UpdateAsync(
        string stateJson,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<ModStateUpdateResult> UpdateAsync(
        string stateJson,
        CancellationToken cancellationToken = default);
}