namespace Rf4.Ofcm.Api;

/// <summary>Stable registration identity. Runtime handles and player-specific IDs are not part of the index.</summary>
public sealed record ContentRegistration(string OwnerModId, string Id, string Kind);

/// <summary>A read-only view of one registration pass, including custom content kinds.</summary>
public sealed class ContentIndex
{
    private readonly Dictionary<string, ContentRegistration> _ids;
    private readonly ILookup<string, ContentRegistration> _owners;
    private readonly ILookup<string, ContentRegistration> _kinds;

    public static ContentIndex Empty { get; } = new(Array.Empty<ContentDefinition>());

    public ContentIndex(IEnumerable<ContentDefinition> definitions)
    {
        var entries = definitions.Select(d => new ContentRegistration(d.OwnerModId, d.Id, d.Kind))
            .OrderBy(entry => entry.Id, StringComparer.Ordinal).ToArray();
        All = Array.AsReadOnly(entries);
        _ids = entries.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
        _owners = entries.ToLookup(entry => entry.OwnerModId, StringComparer.Ordinal);
        _kinds = entries.ToLookup(entry => entry.Kind, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<ContentRegistration> All { get; }
    public ContentRegistration? Find(string id) => _ids.GetValueOrDefault(id);
    public IEnumerable<ContentRegistration> ByOwner(string modId) => _owners[modId];
    public IEnumerable<ContentRegistration> ByKind(string kind) => _kinds[kind];
}

/// <summary>
/// Published once after all OnLoad calls and rollbacks, before game and session callbacks.
/// Use the index to discover providers; resolve their definitions through IModContext.Content.
/// </summary>
public sealed class ContentReadyEvent
{
    public ContentReadyEvent(ContentIndex index) => Index = index ?? throw new ArgumentNullException(nameof(index));
    public ContentIndex Index { get; }
}
