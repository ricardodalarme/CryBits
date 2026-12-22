namespace CryBits.Contracts.Modules;

/// <summary>Names a component struct so it can be registered with <see cref="GameBuilder.AddComponent{T}()"/>.</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class ComponentAttribute(string name) : Attribute
{
    /// <summary>The <c>module.thing</c> name.</summary>
    public string Name => name;

    /// <summary>Whether it is saved with the character, under its name.</summary>
    public bool Saved { get; init; }

    /// <summary>Whether the owning player's client receives it.</summary>
    public bool Owner { get; init; }
}

/// <summary>Names a command struct: a request a player sends.</summary>
[AttributeUsage(AttributeTargets.Struct)]
public sealed class CommandAttribute(string name) : Attribute
{
    /// <summary>The <c>module.thing</c> name.</summary>
    public string Name => name;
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

/// <summary>Names a content definition. The name is also its folder under <c>definitions/</c>.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class DefinitionAttribute(string name) : Attribute
{
    /// <summary>The <c>module.thing</c> name.</summary>
    public string Name => name;
}
