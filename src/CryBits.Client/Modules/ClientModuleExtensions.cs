using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;

namespace CryBits.Client.Modules;

/// <summary>Read-only view of an entity and its draw list for a module's entity visual.</summary>
/// <param name="Key">The entity's stable key.</param>
/// <param name="Kind">What kind of entity is being drawn.</param>
/// <param name="Position">The entity's current world position.</param>
/// <param name="Facing">The direction the entity is facing.</param>
/// <param name="DrawList">The frame's draw list builder for emitting sprites, rectangles, or text.</param>
public readonly record struct EntityVisualContext(
    EntityKey Key,
    EntityKind Kind,
    WorldPosition Position,
    Direction Facing,
    DrawListBuilder DrawList
);

/// <summary>An entity visual overlay registered by a client module for one replicated component.</summary>
public abstract class EntityVisual
{
    private protected EntityVisual(string name, string module)
    {
        (Name, Module) = (name, module);
    }

    /// <summary>The visual's registered name.</summary>
    public string Name { get; }

    /// <summary>The module that registered the visual.</summary>
    public string Module { get; }

    /// <summary>The replicated component type that triggers this visual.</summary>
    public abstract Type ComponentType { get; }

    /// <summary>Draws the visual if <paramref name="source"/> carries the required component.</summary>
    /// <returns><see langword="true"/> when the component was present and the visual ran.</returns>
    public abstract bool TryDraw(IComponentSource source, in EntityVisualContext context);
}

internal sealed class EntityVisual<TComponent>(string name, string module, Action<TComponent, EntityVisualContext> draw)
    : EntityVisual(name, module)
    where TComponent : unmanaged
{
    public override Type ComponentType => typeof(TComponent);

    public override bool TryDraw(IComponentSource source, in EntityVisualContext context)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.TryGet<TComponent>(out var component))
        {
            return false;
        }

        draw(component, context);
        return true;
    }
}

/// <summary>A reaction that maps a replicated module event to an optional sound asset.</summary>
public abstract class ModuleEventSound
{
    private protected ModuleEventSound(string name, string module)
    {
        (Name, Module) = (name, module);
    }

    /// <summary>The registered name of this event-sound mapping.</summary>
    public string Name { get; }

    /// <summary>The module that registered it.</summary>
    public string Module { get; }

    /// <summary>The event type this mapping listens for.</summary>
    public abstract Type EventType { get; }

    /// <summary>Selects a sound asset when <paramref name="value"/> matches <see cref="EventType"/>.</summary>
    public abstract bool TrySelect(object value, out AssetId sound);
}

internal sealed class ModuleEventSound<TEvent>(string name, string module, Func<TEvent, AssetId?> select)
    : ModuleEventSound(name, module)
    where TEvent : struct
{
    public override Type EventType => typeof(TEvent);

    public override bool TrySelect(object value, out AssetId sound)
    {
        if (value is TEvent typed && select(typed) is { } chosen)
        {
            sound = chosen;
            return true;
        }

        sound = default;
        return false;
    }
}

/// <summary>
/// Bridges a frozen <see cref="ClientModel"/> to UI screens, input, entity rendering, and sound playback
/// without exposing replica internals to modules.
/// </summary>
public sealed class ClientModuleBridge
{
    private readonly ClientModel _client;

    /// <summary>Creates a bridge over <paramref name="client"/>.</summary>
    public ClientModuleBridge(ClientModel client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <summary>Reads a named module value from <paramref name="source"/> as display text.</summary>
    public string? ReadValue(string name, IComponentSource source) => _client.Value(name)?.Text(source);

    /// <summary>Invokes a named module action (e.g. from a Gum button) through <paramref name="sink"/>.</summary>
    public bool TryInvokeAction(string action, in InputContext input, ICommandSink sink) =>
        _client.Binding(action)?.TryRun(in input, sink) == true;

    /// <summary>The sounds the modules want for one event.</summary>
    /// <param name="eventValue">The decoded event.</param>
    public IEnumerable<AssetId> EventSounds(object eventValue)
    {
        ArgumentNullException.ThrowIfNull(eventValue);
        foreach (var mapping in _client.EventSounds)
        {
            if (mapping.TrySelect(eventValue, out var sound))
            {
                yield return sound;
            }
        }
    }

    /// <summary>Runs every registered entity visual whose component is present on <paramref name="source"/>.</summary>
    /// <returns>The number of visuals that drew.</returns>
    public int DrawEntityVisuals(IComponentSource source, in EntityVisualContext context)
    {
        ArgumentNullException.ThrowIfNull(source);
        var drawn = 0;
        foreach (var visual in _client.Visuals)
        {
            if (visual.TryDraw(source, in context))
            {
                drawn++;
            }
        }

        return drawn;
    }
}
