namespace Rf4.Ofcm.Core;

// Keep local names identical in the item catalog, native shelf and map roster.
// This is namespace validation, not a substitute for checking the registered owner.
public static class ContentSystemId
{
    public static string Resolve(string owner, string id)
    {
        id = id.Trim();
        if (!id.StartsWith('@')) return id;
        var local = id[1..];
        if (local.Length is < 1 or > 74 || local.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')))
            throw new InvalidDataException($"Invalid local content name '{id}'. Use @ followed by 1-74 lowercase letters, digits or underscores.");
        return LocalPrefix(owner) + local;
    }

    public static bool BelongsTo(string owner, string id) =>
        id.StartsWith(owner + ".", StringComparison.Ordinal) ||
        id.StartsWith(LocalPrefix(owner), StringComparison.Ordinal);

    private static string LocalPrefix(string owner)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(owner));
        return "ofcm_" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant() + "_";
    }
}
