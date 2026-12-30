using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

internal static class SubscriptionTests
{
    private static void RejectLate(IDisposable scope, Action register)
    {
        try { register(); }
        catch (ObjectDisposedException e) when (e.ObjectName == scope.GetType().Name) { return; }
        throw new Exception($"Late registration accepted by {scope.GetType().Name}");
    }

    public static void ScopedHandlers()
    {
        const string owner = "example.test";
        var logger = new CollectingOfcmLogger();
        var bus = new GameEventBus(logger);
        var content = new ContentRegistry();
        content.RegisterMap(owner, new MapContentDefinition("example.test.bay", "bay", "Bay", "scene"));
        using var runtime = new MapRuntimeService(content, bus, logger, UnavailableModRpcTransport.Instance);
        var commands = new ChatCommandRegistry();
        var events = new ScopedEventBus(bus);
        var maps = new ScopedMapRuntimeService(runtime, owner);
        var chat = new ScopedChatCommandRegistry(commands, owner);
        var scene = new SceneChangedEvent(new SceneSnapshot("scene", "", -1));
        int eventCalls = 0, mapCalls = 0;
        events.Subscribe<SceneChangedEvent>(_ => eventCalls++).Dispose();
        events.Subscribe<SceneChangedEvent>(_ => eventCalls++);
        maps.RegisterSceneReadyHandler("bay", _ => mapCalls++);
        chat.Register("hello", _ => ChatCommandResult.HandledLocal());
        bus.Publish(scene);
        if (eventCalls != 1 || mapCalls != 1 || commands.Commands.Count != 1)
            throw new Exception("Unexpected active registrations");

        events.Dispose();
        maps.Dispose();
        chat.Dispose();
        RejectLate(events, () => events.Subscribe<SceneChangedEvent>(_ => eventCalls++));
        RejectLate(maps, () => maps.RegisterSceneReadyHandler(null, _ => mapCalls++));
        RejectLate(chat, () => chat.Register("hello", _ => ChatCommandResult.HandledLocal()));
        bus.Publish(scene);
        if (eventCalls != 1 || mapCalls != 1 || commands.Commands.Count != 0)
            throw new Exception("Registrations survived scope disposal");
    }

    public static void RpcLifetime()
    {
        var transport = new RecordingTransport();
        var rpc = new ScopedModRpcService(transport, "example.test");
        var first = rpc.Subscribe("first", _ => { });
        if (!ReferenceEquals(first, transport.Last)) throw new Exception("Subscription was wrapped");
        rpc.Subscribe("second", _ => { });
        transport.BeforeReturn = rpc.Dispose;
        RejectLate(rpc, () => rpc.Subscribe("late", _ => { }));
        rpc.Dispose();
        if (!transport.Released.SequenceEqual(new[] { "first", "second", "late" }))
            throw new Exception("Expected each subscription to be disposed once in registration order");
    }

    private sealed class RecordingTransport : IModRpcTransport
    {
        public readonly List<string> Released = new();
        public IDisposable? Last;
        public Action? BeforeReturn;

        public IDisposable Subscribe(string modId, string eventName, Action<ModRpcEvent> handler)
        {
            var handle = new Handle(() => Released.Add(eventName));
            BeforeReturn?.Invoke();
            return Last = handle;
        }

        public Task<ModRpcResult> CallAsync(string modId, string method, string payloadJson,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        private sealed class Handle(Action release) : IDisposable
        {
            public void Dispose() => release();
        }
    }
}
