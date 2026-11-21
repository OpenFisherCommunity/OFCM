namespace Rf4.Ofcm.Core;

public sealed class OfcmIssue
{
    public OfcmIssue(string stage, string message, string? modId = null, Exception? exception = null)
    {
        Stage = stage;
        Message = message;
        ModId = modId;
        Exception = exception;
    }

    public string Stage { get; }
    public string Message { get; }
    public string? ModId { get; }
    public Exception? Exception { get; }

    public override string ToString() =>
        string.IsNullOrWhiteSpace(ModId)
            ? $"[{Stage}] {Message}"
            : $"[{Stage}] {ModId}: {Message}";
}
