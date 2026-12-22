using CryBits.Contracts.Modules;
using System.Collections.Immutable;

namespace CryBits.Client.Modules;

/// <summary>The frozen client part of a game. The interface and input layers look things up here by name.</summary>
public sealed class ClientModel
{
    private readonly Dictionary<string, NamedValue> _values;
    private readonly Dictionary<string, CommandBinding> _bindings;

    internal ClientModel(ImmutableArray<NamedValue> values, ImmutableArray<CommandBinding> bindings)
    {
        (Values, Bindings) = (values, bindings);
        _values = values.ToDictionary(v => v.Name, StringComparer.Ordinal);
        _bindings = bindings.ToDictionary(b => b.Name, StringComparer.Ordinal);
    }

    /// <summary>Every value, in name order.</summary>
    public ImmutableArray<NamedValue> Values { get; }

    /// <summary>Every binding, in name order.</summary>
    public ImmutableArray<CommandBinding> Bindings { get; }

    /// <summary>The value with a name, or <see langword="null"/>.</summary>
    public NamedValue? Value(string name) => _values.GetValueOrDefault(name);

    /// <summary>The binding of an action, or <see langword="null"/>.</summary>
    public CommandBinding? Binding(string action) => _bindings.GetValueOrDefault(action);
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
