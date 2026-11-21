namespace Rf4.Ofcm.Core;

public enum OfcmSafetyFailure
{
    None,
    Disabled,
    MissingPrivateServerAcknowledgement,
    InvalidModsDirectory
}

public sealed class OfcmSafetyDecision
{
    public OfcmSafetyDecision(
        bool allowed,
        OfcmSafetyFailure failure,
        string message,
        string? modsDirectory)
    {
        Allowed = allowed;
        Failure = failure;
        Message = message;
        ModsDirectory = modsDirectory;
    }

    public bool Allowed { get; }
    public OfcmSafetyFailure Failure { get; }
    public string Message { get; }
    public string? ModsDirectory { get; }
}

public static class OfcmSafetyPolicy
{
    public const string PrivateServerAcknowledgementVariable = "RF4_OFCM_PRIVATE_SERVER_ONLY";

    public static OfcmSafetyDecision Evaluate(
        bool enabled,
        string? acknowledgement,
        string gameRoot,
        string configuredModsDirectory)
    {
        if (!enabled)
        {
            return Denied(
                OfcmSafetyFailure.Disabled,
                "OFCM is disabled by configuration.");
        }

        if (!string.Equals(acknowledgement, "1", StringComparison.Ordinal))
        {
            return Denied(
                OfcmSafetyFailure.MissingPrivateServerAcknowledgement,
                $"Set process environment variable {PrivateServerAcknowledgementVariable}=1 only for a private-server or rf4mock client.");
        }

        try
        {
            var root = Path.GetFullPath(gameRoot);
            if (string.IsNullOrWhiteSpace(configuredModsDirectory))
            {
                return Denied(
                    OfcmSafetyFailure.InvalidModsDirectory,
                    "ModsDirectory cannot be empty.");
            }

            var candidate = Path.IsPathRooted(configuredModsDirectory)
                ? Path.GetFullPath(configuredModsDirectory)
                : Path.GetFullPath(Path.Combine(root, configuredModsDirectory));

            var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                             Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return Denied(
                    OfcmSafetyFailure.InvalidModsDirectory,
                    $"ModsDirectory must stay inside the game root. GameRoot={root}, path={candidate}");
            }

            return new OfcmSafetyDecision(
                allowed: true,
                OfcmSafetyFailure.None,
                "Private-server safety gate passed.",
                candidate);
        }
        catch (Exception exception)
        {
            return Denied(
                OfcmSafetyFailure.InvalidModsDirectory,
                $"Unable to resolve ModsDirectory: {exception.Message}");
        }
    }

    private static OfcmSafetyDecision Denied(OfcmSafetyFailure failure, string message) =>
        new(false, failure, message, null);
}
