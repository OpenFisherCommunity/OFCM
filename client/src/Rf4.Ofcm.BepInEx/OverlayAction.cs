namespace Rf4.Ofcm.BepInEx;

internal static class OverlayAction
{
    // Unity can deliver a click before the retired button is destroyed.
    // Reopening the same shop still creates a different presentation.
    internal static Action Bind<T>(T owner, Func<T?> current, Action action) where T : class =>
        () =>
        {
            if (ReferenceEquals(owner, current())) action();
        };
}

// Map lists, previews and place pages share controls, but each render owns its callbacks.
internal sealed class OverlayPageActions
{
    private object? _page;

    internal Action Bind(Action action) => OverlayAction.Bind(_page ??= new object(), () => _page, action);

    internal void Clear() => _page = null;
}
