using CryBits.Core.Ids;
using CryBits.Input;

namespace ModuleSpike.Api;

/// <summary>The client part of a feature. Lives in the client package; it never sees systems.</summary>
public interface IClientModule
{
    void Configure(ClientBuilder client);
}

/// <summary>What a key binding can see when the key is pressed.</summary>
public readonly record struct InputContext(EntityHandle Target);

/// <summary>A named value the interface can show, read from one component.</summary>
public sealed class NamedValue<TComponent, TValue>(Func<TComponent, TValue> read)
    where TComponent : unmanaged
{
    public TValue Read(in TComponent component) => read(component);
}

/// <summary>A named action on a key that produces a command.</summary>
public sealed class CommandBinding<TCommand>(InputControl key, Func<InputContext, TCommand> create)
    where TCommand : struct
{
    public InputControl Key => key;

    public TCommand Create(in InputContext input) => create(input);
}

public sealed class ClientBuilder : GamePartBuilder
{
    private readonly Dictionary<string, (object Value, Type Uses, string Module, bool Command)> _entries =
        new(StringComparer.Ordinal);

    private GameBuilder _game = null!;

    public ClientBuilder AddValue<TComponent, TValue>(string name, Func<TComponent, TValue> read)
        where TComponent : unmanaged =>
        Add(name, new NamedValue<TComponent, TValue>(read), typeof(TComponent), command: false);

    public ClientBuilder BindCommand<TCommand>(string action, InputControl key, Func<InputContext, TCommand> create)
        where TCommand : struct =>
        Add(action, new CommandBinding<TCommand>(key, create), typeof(TCommand), command: true);

    public override object Complete(GameModel model)
    {
        foreach (var (name, entry) in _entries.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            var table = entry.Command ? model.Commands : model.Components;
            if (!table.Contains(entry.Uses))
            {
                throw new ModuleException(
                    $"{entry.Module}: '{name}' uses {entry.Uses.Name}, which no module registers with " +
                    (entry.Command ? "AddCommand." : "AddComponent."));
            }
        }

        return new ClientModel(_entries.ToDictionary(e => e.Key, e => e.Value.Value, StringComparer.Ordinal));
    }

    internal static ClientBuilder For(GameBuilder game)
    {
        var client = game.Part<ClientBuilder>();
        client._game = game;
        return client;
    }

    private ClientBuilder Add(string name, object value, Type uses, bool command)
    {
        if (!_entries.TryAdd(name, (value, uses, _game.CurrentModule, command)))
        {
            throw new ModuleException($"{_game.CurrentModule}: '{name}' is already added by {_entries[name].Module}.");
        }

        return this;
    }
}

public sealed class ClientModel(IReadOnlyDictionary<string, object> entries)
{
    public NamedValue<TComponent, TValue> Value<TComponent, TValue>(string name)
        where TComponent : unmanaged => (NamedValue<TComponent, TValue>)entries[name];

    public CommandBinding<TCommand> Binding<TCommand>(string action)
        where TCommand : struct => (CommandBinding<TCommand>)entries[action];
}

public static class ClientExtensions
{
    public static GameBuilder AddClient<TModule>(this GameBuilder game)
        where TModule : IClientModule, new()
    {
        var client = ClientBuilder.For(game);
        return game.Configure(typeof(TModule), () => new TModule().Configure(client));
    }

    public static ClientModel Client(this GameModel model) => model.Part<ClientModel>();
}
