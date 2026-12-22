using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Client.Input;

namespace CryBits.Client.Modules;

/// <summary>The client part of a feature: the values its screens show and the keys it binds.</summary>
public interface IClientModule
{
    /// <summary>Registers the feature's values and bindings.</summary>
    void Configure(ClientBuilder client);
}

/// <summary>Where named values are read from: the client's copy of one entity.</summary>
public interface IComponentSource
{
    /// <summary>Reads a component the entity has.</summary>
    bool TryGet<T>(out T component)
        where T : unmanaged;
}

/// <summary>Where a binding sends the command it made.</summary>
public interface ICommandSink
{
    /// <summary>Sends one command to the server.</summary>
    void Send<T>(in T command)
        where T : struct;
}

/// <summary>What a binding can see when its key is pressed.</summary>
/// <param name="Target">The entity the player is aiming at, or <see cref="EntityHandle.None"/>.</param>
public readonly record struct InputContext(EntityHandle Target);

/// <summary>A value the interface shows by name, such as <c>mining.level</c>.</summary>
public abstract class NamedValue
{
    private protected NamedValue(string name, string module) => (Name, Module) = (name, module);

    /// <summary>The name a label refers to.</summary>
    public string Name { get; }

    /// <summary>The module that added it.</summary>
    public string Module { get; }

    /// <summary>The component the value comes from.</summary>
    public abstract Type ComponentType { get; }

    /// <summary>The type of the value.</summary>
    public abstract Type ValueType { get; }

    /// <summary>The value as text, or <see langword="null"/> when the entity has no such component.</summary>
    public abstract string? Text(IComponentSource source);
}

/// <summary>A <see cref="NamedValue"/> whose types the caller knows.</summary>
public sealed class NamedValue<TComponent, TValue> : NamedValue
    where TComponent : unmanaged
{
    private readonly Func<TComponent, TValue> _read;

    internal NamedValue(string name, string module, Func<TComponent, TValue> read)
        : base(name, module) => _read = read;

    /// <inheritdoc />
    public override Type ComponentType => typeof(TComponent);

    /// <inheritdoc />
    public override Type ValueType => typeof(TValue);

    /// <summary>Reads the value from a component.</summary>
    public TValue Read(in TComponent component) => _read(component);

    /// <inheritdoc />
    public override string? Text(IComponentSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.TryGet<TComponent>(out var component)
            ? Convert.ToString(_read(component), System.Globalization.CultureInfo.InvariantCulture)
            : null;
    }
}

/// <summary>A named action on a key that sends a command.</summary>
public abstract class CommandBinding
{
    private protected CommandBinding(string name, string module, InputControl key) =>
        (Name, Module, Key) = (name, module, key);

    /// <summary>The action's name.</summary>
    public string Name { get; }

    /// <summary>The module that added it.</summary>
    public string Module { get; }

    /// <summary>The key or button it is bound to unless the player changes it.</summary>
    public InputControl Key { get; }

    /// <summary>The command it sends.</summary>
    public abstract Type CommandType { get; }

    /// <summary>Makes the command and sends it.</summary>
    public abstract void Run(in InputContext input, ICommandSink sink);
}

internal sealed class CommandBinding<TCommand>(
    string name,
    string module,
    InputControl key,
    Func<InputContext, TCommand> create) : CommandBinding(name, module, key)
    where TCommand : struct
{
    public override Type CommandType => typeof(TCommand);

    public override void Run(in InputContext input, ICommandSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        sink.Send(create(input));
    }
}

/// <summary>Collects the values and bindings of a game.</summary>
public sealed class ClientBuilder : GamePartBuilder
{
    private readonly Dictionary<string, NamedValue> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CommandBinding> _bindings = new(StringComparer.Ordinal);

    private string Module => Game.CurrentModule?.Name ?? "(program)";

    /// <summary>Adds a value the interface can show, read from one component.</summary>
    public ClientBuilder AddValue<TComponent, TValue>(string name, Func<TComponent, TValue> read)
        where TComponent : unmanaged
    {
        ModuleNames.Check("value", name, Game.CurrentModule);
        if (!_values.TryAdd(name, new NamedValue<TComponent, TValue>(name, Module, read)))
        {
            throw new ModuleException($"{Module}: value '{name}' is already added by {_values[name].Module}.");
        }

        return this;
    }

    /// <summary>Adds an action that sends a command when its key is pressed.</summary>
    public ClientBuilder BindCommand<TCommand>(string action, InputControl key, Func<InputContext, TCommand> create)
        where TCommand : struct
    {
        ModuleNames.Check("action", action, Game.CurrentModule);
        if (!_bindings.TryAdd(action, new CommandBinding<TCommand>(action, Module, key, create)))
        {
            throw new ModuleException($"{Module}: action '{action}' is already added by {_bindings[action].Module}.");
        }

        return this;
    }

    /// <inheritdoc />
    public override object Complete(GameModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var client = new ClientModel(
            [.. _values.Values.OrderBy(v => v.Name, StringComparer.Ordinal)],
            [.. _bindings.Values.OrderBy(b => b.Name, StringComparer.Ordinal)]);

        foreach (var value in client.Values)
        {
            if (!model.Components.Contains(value.ComponentType))
            {
                throw new ModuleException(
                    $"{value.Module}: '{value.Name}' uses {value.ComponentType.Name}, which no module registers with AddComponent.");
            }
        }

        foreach (var binding in client.Bindings)
        {
            if (!model.Commands.Contains(binding.CommandType))
            {
                throw new ModuleException(
                    $"{binding.Module}: '{binding.Name}' uses {binding.CommandType.Name}, which no module registers with AddCommand.");
            }
        }

        foreach (var clash in client.Bindings.GroupBy(b => b.Key).Where(g => g.Count() > 1))
        {
            model.Warn(
                $"The key {clash.Key} is bound to more than one action: "
                + string.Join(", ", clash.Select(b => $"'{b.Name}' ({b.Module})")) + ".");
        }

        return client;
    }
}
