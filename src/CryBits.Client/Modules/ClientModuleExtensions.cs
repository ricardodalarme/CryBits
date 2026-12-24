using CryBits.Content.Definitions;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.DrawLists;
using Gum.Wireframe;

namespace CryBits.Client.Modules;

/// <summary>Context passed to a module's custom Gum widget factory.</summary>
/// <param name="name">The registered widget name.</param>
/// <param name="values">Resolves named values registered by modules for the current entity.</param>
/// <param name="invokeAction">Invokes a named module action when the player activates a control.</param>
public sealed class ModuleWidgetContext(
    string name,
    Func<string, string?> values,
    Func<string, bool> invokeAction)
{
    /// <summary>The registered widget name.</summary>
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));

    /// <summary>Reads a registered named value as text, or <see langword="null"/> when absent.</summary>
    public string? ReadValue(string valueName) => values(valueName);

    /// <summary>Invokes a registered named action (such as <c>mygame.mine</c>).</summary>
    public bool InvokeAction(string actionName) => invokeAction(actionName);
}

/// <summary>A custom Gum widget factory registered by a client module.</summary>
public sealed class ModuleWidget
{
    private readonly Func<ModuleWidgetContext, GraphicalUiElement> _create;

    internal ModuleWidget(string name, string module, Func<ModuleWidgetContext, GraphicalUiElement> create) =>
        (Name, Module, _create) = (name, module, create);

    /// <summary>The widget's registered name.</summary>
    public string Name { get; }

    /// <summary>The module that registered the widget.</summary>
    public string Module { get; }

    /// <summary>Creates a fresh Gum widget instance.</summary>
    public GraphicalUiElement Create(ModuleWidgetContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _create(context);
    }
}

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
    DrawListBuilder DrawList);

/// <summary>An entity visual overlay registered by a client module for one replicated component.</summary>
public abstract class EntityVisual
{
    private protected EntityVisual(string name, string module) => (Name, Module) = (name, module);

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

internal sealed class EntityVisual<TComponent>(
    string name,
    string module,
    Action<TComponent, EntityVisualContext> draw) : EntityVisual(name, module)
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

/// <summary>A named sound asset registered by a client module.</summary>
/// <param name="Name">The sound's registered name.</param>
/// <param name="Module">The module that registered the sound.</param>
/// <param name="Asset">The sound asset identifier.</param>
public sealed record ModuleSound(string Name, string Module, AssetId Asset);

/// <summary>A reaction that maps a replicated module event to an optional sound asset.</summary>
public abstract class ModuleEventSound
{
    private protected ModuleEventSound(string name, string module) => (Name, Module) = (name, module);

    /// <summary>The registered name of this event-sound mapping.</summary>
    public string Name { get; }

    /// <summary>The module that registered it.</summary>
    public string Module { get; }

    /// <summary>The event type this mapping listens for.</summary>
    public abstract Type EventType { get; }

    /// <summary>Selects a sound asset when <paramref name="value"/> matches <see cref="EventType"/>.</summary>
    public abstract bool TrySelect(object value, out AssetId sound);
}

internal sealed class ModuleEventSound<TEvent>(
    string name,
    string module,
    Func<TEvent, AssetId?> select) : ModuleEventSound(name, module)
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
/// A default screen file shipped by a client module that a game can copy into its <c>ui</c> folder and customize.
/// </summary>
public sealed class ModuleScreen
{
    private readonly Func<string> _readContent;

    internal ModuleScreen(string name, string module, string relativePath, Func<string> readContent)
    {
        Name = name;
        Module = module;
        RelativePath = relativePath;
        _readContent = readContent;
    }

    /// <summary>The screen's registered name.</summary>
    public string Name { get; }

    /// <summary>The module that provides this default screen.</summary>
    public string Module { get; }

    /// <summary>The relative path under the game's <c>ui/</c> folder (e.g. <c>Screens/MiningWindow.gusx</c>).</summary>
    public string RelativePath { get; }

    /// <summary>Reads the default screen content.</summary>
    public string ReadContent() => _readContent();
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
    public string? ReadValue(string name, IComponentSource source) =>
        _client.Value(name)?.Text(source);

    /// <summary>Invokes a named module action (e.g. from a Gum button) through <paramref name="sink"/>.</summary>
    public bool TryInvokeAction(string action, in InputContext input, ICommandSink sink) =>
        _client.Binding(action)?.TryRun(in input, sink) == true;

    /// <summary>Creates a custom Gum widget registered under <paramref name="name"/>.</summary>
    public GraphicalUiElement? TryCreateWidget(
        string name,
        IComponentSource source,
        ICommandSink sink,
        Func<InputContext> inputProvider)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(inputProvider);

        var widget = _client.Widget(name);
        if (widget is null)
        {
            return null;
        }

        var context = new ModuleWidgetContext(
            name,
            valueName => ReadValue(valueName, source),
            actionName => TryInvokeAction(actionName, inputProvider(), sink));
        return widget.Create(context);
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

    /// <summary>Looks up a named module sound asset.</summary>
    public AssetId? FindSound(string name) => _client.Sound(name)?.Asset;

    /// <summary>Finds the first sound asset mapped to a decoded module event.</summary>
    public AssetId? SelectEventSound(object eventValue)
    {
        ArgumentNullException.ThrowIfNull(eventValue);
        foreach (var mapping in _client.EventSounds)
        {
            if (mapping.TrySelect(eventValue, out var sound))
            {
                return sound;
            }
        }

        return null;
    }

    /// <summary>
    /// Copies every module's default screens into <paramref name="uiFolder"/> so the game maker can edit them.
    /// Existing files are preserved unless <paramref name="overwrite"/> is <see langword="true"/>.
    /// </summary>
    /// <returns>The relative paths of files written.</returns>
    public IReadOnlyList<string> CopyDefaultScreens(string uiFolder, bool overwrite = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uiFolder);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(uiFolder));
        var written = new List<string>();
        foreach (var screen in _client.Screens)
        {
            var destination = Path.GetFullPath(Path.Combine(root, screen.RelativePath));
            if (!destination.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Module screen '{screen.Name}' path '{screen.RelativePath}' escapes the UI folder.");
            }

            if (!overwrite && File.Exists(destination))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllText(destination, screen.ReadContent());
            written.Add(screen.RelativePath);
        }

        return written;
    }
}
