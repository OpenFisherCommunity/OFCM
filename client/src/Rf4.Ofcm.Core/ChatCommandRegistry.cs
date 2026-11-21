using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

internal sealed class ChatCommandRegistry : IChatCommandRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Registration> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Registration> _byAlias = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ChatCommandDescriptor> Commands
    {
        get
        {
            lock (_gate)
            {
                return _byName.Values
                    .Select(entry => entry.Descriptor)
                    .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }
    }

    public IDisposable Register(
        string name,
        ChatCommandHandler handler,
        string? description = null,
        IReadOnlyList<string>? aliases = null,
        string? usage = null) =>
        Register("ofcm.host", name, handler, description, aliases, usage);

    public IDisposable Register(
        string ownerModId,
        string name,
        ChatCommandHandler handler,
        string? description = null,
        IReadOnlyList<string>? aliases = null,
        string? usage = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var normalized = NormalizeName(name);
        var aliasList = (aliases ?? Array.Empty<string>())
            .Select(NormalizeName)
            .Where(alias => !string.Equals(alias, normalized, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var descriptor = new ChatCommandDescriptor(normalized, description, aliasList, usage, ownerModId);
        var registration = new Registration(this, descriptor, handler);

        lock (_gate)
        {
            if (_byName.ContainsKey(normalized) || _byAlias.ContainsKey(normalized))
            {
                throw new InvalidOperationException($"Chat command is already registered: {normalized}");
            }

            foreach (var alias in aliasList)
            {
                if (_byName.ContainsKey(alias) || _byAlias.ContainsKey(alias))
                {
                    throw new InvalidOperationException($"Chat command alias is already registered: {alias}");
                }
            }

            _byName.Add(normalized, registration);
            foreach (var alias in aliasList)
            {
                _byAlias.Add(alias, registration);
            }
        }

        return registration;
    }

    public bool TryExecute(
        string input,
        ISessionContext? session,
        out ChatCommandContext? context,
        out ChatCommandResult? result)
    {
        context = null;
        result = null;
        if (!ChatCommandParser.TryParse(input, out var name, out var arguments))
        {
            return false;
        }

        Registration? registration;
        lock (_gate)
        {
            if (!_byName.TryGetValue(name, out registration) &&
                !_byAlias.TryGetValue(name, out registration))
            {
                return false;
            }
        }

        context = new ChatCommandContext(input, name, arguments, session);
        try
        {
            result = registration.Handler(context) ?? ChatCommandResult.HandledLocal();
            return true;
        }
        catch (Exception exception)
        {
            result = ChatCommandResult.HandledLocal($"Command failed: {exception.Message}");
            return true;
        }
    }

    private void Unregister(Registration registration)
    {
        lock (_gate)
        {
            if (_byName.TryGetValue(registration.Descriptor.Name, out var current) &&
                ReferenceEquals(current, registration))
            {
                _byName.Remove(registration.Descriptor.Name);
            }

            foreach (var alias in registration.Descriptor.Aliases)
            {
                if (_byAlias.TryGetValue(alias, out current) && ReferenceEquals(current, registration))
                {
                    _byAlias.Remove(alias);
                }
            }
        }
    }

    private static string NormalizeName(string name)
    {
        var normalized = name.Trim().TrimStart('/', '!').Trim();
        if (normalized.Length is < 1 or > 64 ||
            normalized.Any(char.IsWhiteSpace) ||
            normalized.Any(character => !(char.IsLetterOrDigit(character) || character is '_' or '-' or '.')))
        {
            throw new ArgumentException(
                "Chat command names must be 1-64 letters, digits, '.', '_' or '-'.",
                nameof(name));
        }

        return normalized;
    }

    private sealed class Registration : IDisposable
    {
        private readonly ChatCommandRegistry _registry;
        private Action? _dispose;

        public Registration(ChatCommandRegistry registry, ChatCommandDescriptor descriptor, ChatCommandHandler handler)
        {
            _registry = registry;
            Descriptor = descriptor;
            Handler = handler;
            _dispose = DisposeCore;
        }

        public ChatCommandDescriptor Descriptor { get; }
        public ChatCommandHandler Handler { get; }

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();

        private void DisposeCore() => _registry.Unregister(this);
    }
}

internal sealed class ScopedChatCommandRegistry : IChatCommandRegistry, IDisposable
{
    private readonly ChatCommandRegistry _inner;
    private readonly string _ownerModId;
    private readonly List<IDisposable> _registrations = new();
    private bool _disposed;

    public ScopedChatCommandRegistry(ChatCommandRegistry inner, string ownerModId)
    {
        _inner = inner;
        _ownerModId = ownerModId;
    }

    public IReadOnlyList<ChatCommandDescriptor> Commands => _inner.Commands;

    public IDisposable Register(
        string name,
        ChatCommandHandler handler,
        string? description = null,
        IReadOnlyList<string>? aliases = null,
        string? usage = null)
    {
        var registration = _inner.Register(_ownerModId, name, handler, description, aliases, usage);
        lock (_registrations)
        {
            if (_disposed)
            {
                registration.Dispose();
                throw new ObjectDisposedException(nameof(ScopedChatCommandRegistry));
            }

            _registrations.Add(registration);
        }

        return registration;
    }

    public bool TryExecute(
        string input,
        ISessionContext? session,
        out ChatCommandContext? context,
        out ChatCommandResult? result) =>
        _inner.TryExecute(input, session, out context, out result);

    public void Dispose()
    {
        IDisposable[] registrations;
        lock (_registrations)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            registrations = _registrations.ToArray();
            _registrations.Clear();
        }

        foreach (var registration in registrations)
        {
            registration.Dispose();
        }
    }
}

internal static class ChatCommandParser
{
    public static bool TryParse(
        string input,
        out string commandName,
        out IReadOnlyList<string> arguments)
    {
        commandName = string.Empty;
        arguments = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var trimmed = input.Trim();
        if (trimmed[0] is not ('/' or '!'))
        {
            return false;
        }

        var tokens = trimmed[1..]
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            return false;
        }

        commandName = tokens[0];
        arguments = tokens.Skip(1).ToList();
        return true;
    }
}
