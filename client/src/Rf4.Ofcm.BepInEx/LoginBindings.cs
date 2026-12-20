using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

// The runner serializes changes under its state lock. Background loops only
// read Generation outside the lock to retire work from a previous login.
internal sealed class LoginBindings
{
    private OfcmTokenCandidate? _login;
    private long _generation;
    private IReadOnlyDictionary<string, int>? _catalog;

    internal long Generation => Interlocked.Read(ref _generation);
    internal long Version { get; private set; }
    internal IReadOnlyDictionary<string, int>? Pending { get; private set; }

    internal bool Matches(OfcmTokenCandidate? login) => ReferenceEquals(_login, login);

    internal long Begin(OfcmTokenCandidate? login)
    {
        _login = login;
        Pending = _catalog;
        return Interlocked.Increment(ref _generation);
    }

    internal void Update(IReadOnlyDictionary<string, int> bindings)
    {
        Pending = _catalog = new Dictionary<string, int>(bindings, StringComparer.Ordinal);
        Version++;
    }

    internal bool Complete(long generation, long version)
    {
        if (generation != Generation || version != Version) return false;
        Pending = null;
        return true;
    }
}
