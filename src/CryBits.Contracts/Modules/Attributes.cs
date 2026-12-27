namespace CryBits.Contracts.Modules;

/// <summary>Which clients receive a component.</summary>
public enum Audience
{
    /// <summary>Only the server knows it.</summary>
    Nobody = 0,

    /// <summary>The player whose character carries it.</summary>
    Owner = 1,

    /// <summary>Every player who sees the entity.</summary>
    Everyone = 2,
}

/// <summary>Names a component struct so it can be registered with <see cref="GameBuilder.AddComponent{T}()"/>.</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class ComponentAttribute(string name) : Attribute
{
    /// <summary>The <c>module.thing</c> name.</summary>
    public string Name => name;

    /// <summary>Whether it is saved with the character, under its name.</summary>
    public bool Saved { get; init; }

    /// <summary>
    /// The version of the saved section. Raise it when the saved form changes and give the component
    /// <see cref="ISaveUpgrade{TSelf}"/> so older saves still load.
    /// </summary>
    public int Version { get; init; } = 1;

    /// <summary>Which clients receive it, as the struct itself.</summary>
    public Audience SeenBy { get; init; }

    /// <summary>Whether a player's character has it from the moment it enters the world, with its default value.</summary>
    public bool EveryPlayer { get; init; }
}

/// <summary>Names a command struct: a request a player sends.</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class CommandAttribute(string name) : Attribute
{
    /// <summary>The <c>module.thing</c> name.</summary>
    public string Name => name;

    /// <summary>The most one player may send in a second, or zero for no limit of its own.</summary>
    public int PerSecond { get; init; }

    /// <summary>Whether a dead player may send it.</summary>
    public bool WorksWhileDead { get; init; } = true;
}

/// <summary>Names an event struct: a fact the server reports.</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class EventAttribute(string name) : Attribute
{
    /// <summary>The <c>module.thing</c> name.</summary>
    public string Name => name;
}

/// <summary>Marks a struct that travels between programs and is neither a command nor an event.</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class MessageAttribute(string name) : Attribute
{
    /// <summary>The <c>module.thing</c> name.</summary>
    public string Name => name;
}

/// <summary>
/// A component that clients see only in part. Clients receive <see cref="ForClients"/> of the value, so fields
/// the server keeps to itself must be cleared there.
/// </summary>
public interface IClientForm<TSelf>
    where TSelf : unmanaged, IClientForm<TSelf>
{
    /// <summary>Returns the value without what clients must not learn.</summary>
    static abstract TSelf ForClients(TSelf value);
}

/// <summary>
/// A component that names entities or places around it. An entity that is carried somewhere else keeps what
/// <see cref="AtNewPlace"/> returns, because the handles and positions of where it was mean nothing there.
/// </summary>
public interface IPlaceBound<TSelf>
    where TSelf : unmanaged, IPlaceBound<TSelf>
{
    /// <summary>Returns the value without what belonged to the place that was left.</summary>
    static abstract TSelf AtNewPlace(TSelf value);
}
