namespace Rf4.Ofcm.BepInEx;

// Unity callbacks and RPC completions are consumed on the same update thread.
internal sealed class WaterRideState<T> where T : class
{
    private bool _available;
    internal bool Focused { get; private set; }
    internal T? Deck { get; set; }
    internal T? Requested { get; private set; }
    internal string Action { get; private set; } = "";

    internal bool SampleFocus(bool available)
    {
        Focused = available && _available;
        _available = available;
        return Focused;
    }

    internal bool TryBegin(string action, T vehicle)
    {
        if (Requested != null) return false;
        Requested = vehicle;
        Action = action;
        return true;
    }

    internal void Complete() => Requested = null;

    internal void RecoverDeck(Action ashore)
    {
        if (Deck == null) return;
        Deck = null;
        ashore();
    }
}
