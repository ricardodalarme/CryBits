using CryBits.Contracts.Modules;
using System.Collections.Immutable;

namespace CryBits.Client.Modules;

/// <summary>The frozen client part of a game. The interface and input layers look things up here by name.</summary>
public sealed class ClientModel
{
    private readonly Dictionary<string, NamedValue> _values;
    private readonly Dictionary<string, CommandBinding> _bindings;
    private readonly Dictionary<Type, ModuleEventHandler[]> _eventHandlers;

    internal ClientModel(
        ImmutableArray<NamedValue> values,
        ImmutableArray<CommandBinding> bindings,
        ImmutableArray<ModuleEventHandler> eventHandlers)
    {
        (Values, Bindings, EventHandlers) = (values, bindings, eventHandlers);
        _values = values.ToDictionary(v => v.Name, StringComparer.Ordinal);
        _bindings = bindings.ToDictionary(b => b.Name, StringComparer.Ordinal);
        _eventHandlers = eventHandlers
            .GroupBy(handler => handler.EventType)
            .ToDictionary(group => group.Key, group => group.ToArray());
    }

    /// <summary>Every value, in name order.</summary>
    public ImmutableArray<NamedValue> Values { get; }

    /// <summary>Every binding, in name order.</summary>
    public ImmutableArray<CommandBinding> Bindings { get; }

    /// <summary>Every event handler, in registration order.</summary>
    public ImmutableArray<ModuleEventHandler> EventHandlers { get; }

    /// <summary>The value with a name, or <see langword="null"/>.</summary>
    public NamedValue? Value(string name) => _values.GetValueOrDefault(name);

    /// <summary>The binding of an action, or <see langword="null"/>.</summary>
    public CommandBinding? Binding(string action) => _bindings.GetValueOrDefault(action);

    /// <summary>Runs every handler registered for the decoded event's type.</summary>
    /// <param name="value">The decoded module event.</param>
    /// <param name="sink">What a handler can do for the player.</param>
    /// <returns><see langword="true"/> when at least one handler ran.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public bool TryHandleEvent(object value, IClientEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(sink);
        if (!_eventHandlers.TryGetValue(value.GetType(), out ModuleEventHandler[]? handlers))
        {
            return false;
        }

        var handled = false;
        foreach (ModuleEventHandler handler in handlers)
        {
            handled |= handler.TryHandle(value, sink);
        }

        return handled;
    }
}

/// <summary>Adds client parts to a game.</summary>
public static class ClientExtensions
{
    /// <summary>Adds the client part of a feature.</summary>
    public static GameBuilder AddClient<TModule>(this GameBuilder game)
        where TModule : IClientModule, new() => game.AddClient(new TModule());

    /// <summary>Adds the client part of a feature that was constructed with its settings.</summary>
    public static GameBuilder AddClient(this GameBuilder game, IClientModule module)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(module);
        var client = game.Part<ClientBuilder>();
        return game.Run(module.GetType(), () => module.Configure(client));
    }

    /// <summary>The client part of a built game.</summary>
    public static ClientModel Client(this GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Part<ClientModel>();
    }
}
