using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Text;

namespace CryBits.Editor.Panels.Maps;

/// <summary>The things a game maker can place on a map without writing commands.</summary>
public enum ReadyObjectKind
{
    /// <summary>Gives each player its item once.</summary>
    Chest = 0,

    /// <summary>Says a line when read.</summary>
    Sign = 1,

    /// <summary>Hurts whoever steps on it.</summary>
    Spikes = 2,

    /// <summary>Blocks the way until the player brings the key item; opens for that player only.</summary>
    LockedDoor = 3,

    /// <summary>Turns a switch on for the whole world.</summary>
    Lever = 4,

    /// <summary>Blocks the way for everyone until its switch is on.</summary>
    Gate = 5,

    /// <summary>Unseen: gives each player its item the first time they arrive at the map.</summary>
    Welcome = 6,
}

/// <summary>What the form of a ready object was filled in with. A kind reads only the fields it needs.</summary>
public sealed record ReadyObject(ReadyObjectKind Kind)
{
    /// <summary>The chest's content, or the door's key.</summary>
    public ContentId<ItemDefinition> Item { get; init; }

    /// <summary>How many items a chest gives, or how much damage spikes do.</summary>
    public int Amount { get; init; } = 1;

    /// <summary>The line said: by a sign, a locked door, a closed gate or a found chest.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>The name a lever and its gate share.</summary>
    public string Switch { get; init; } = string.Empty;

    /// <summary>How it looks before it is used.</summary>
    public AssetId Picture { get; init; }

    /// <summary>How it looks after it is used.</summary>
    public AssetId PictureAfter { get; init; }
}

/// <summary>Turns a ready object into an ordinary event placed on a tile.</summary>
public static class ReadyObjects
{
    /// <summary>
    /// The edits that create the event, its lines and its place, to be applied as one step. A problem
    /// with the form is returned instead, and then there are no edits.
    /// </summary>
    public static (ImmutableArray<WorkspaceEdit> Edits, string? Problem) Place(
        ContentSnapshot content,
        MapDefinition map,
        TilePosition tile,
        ReadyObject form)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(form);

        if (map.Events.Any(placed => placed.Position == tile))
        {
            return ([], "An object already stands on that tile.");
        }

        if (map.Events.Length >= EventPlacement.MaxPerMap)
        {
            return ([], FormattableString.Invariant($"A map holds at most {EventPlacement.MaxPerMap} objects."));
        }

        if (form.Kind is ReadyObjectKind.Chest or ReadyObjectKind.LockedDoor or ReadyObjectKind.Welcome
            && !content.Definitions.Items.TryGet(form.Item, out _))
        {
            return ([], form.Kind == ReadyObjectKind.LockedDoor ? "Choose the key item." : "Choose what is given.");
        }

        if (form.Kind is ReadyObjectKind.Chest or ReadyObjectKind.Spikes or ReadyObjectKind.Welcome && form.Amount < 1)
        {
            return ([], "The amount must be 1 or more.");
        }

        var edits = ImmutableArray.CreateBuilder<WorkspaceEdit>();

        LocalizationKey Line(string typed, string fallback, string suffix)
        {
            var value = string.IsNullOrWhiteSpace(typed) ? fallback : typed;
            var (key, edit) = GameText.Write(content.Localization, default, value, "event", suffix);
            if (edit is not null)
            {
                edits.Add(edit);
            }

            return key;
        }

        var name = Line(string.Empty, Title(form.Kind), "name");
        var after = form.PictureAfter.IsEmpty ? form.Picture : form.PictureAfter;
        var switchName = GameText.Slug(form.Switch, "gate").Replace('-', '_');
        var switchOn = new VariableCondition(switchName, VariableScope.World);
        var opened = new VariableCondition("self.opened");
        ImmutableArray<EventPage> pages = form.Kind switch
        {
            ReadyObjectKind.Chest =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Commands =
                    [
                        // One command: a full bag leaves the chest closed, and it can never pay twice.
                        new EffectsCommand(
                        [
                            new GiveItemEffect(form.Item, form.Amount),
                            new SetVariableEffect("self.opened", VariableScope.Character, VariableOperation.Set, 1),
                        ]),
                        new SayCommand(Line(form.Text, "You open the chest.", "found")),
                    ],
                },
                new EventPage
                {
                    Conditions = [opened],
                    Picture = after,
                    Commands = [new SayCommand(Line(string.Empty, "It is empty.", "empty"))],
                },
            ],
            ReadyObjectKind.Welcome =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Arrive,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Commands =
                    [
                        new EffectsCommand(
                        [
                            new GiveItemEffect(form.Item, form.Amount),
                            new SetVariableEffect("self.welcomed", VariableScope.Character, VariableOperation.Set, 1),
                        ]),
                        new SayCommand(Line(form.Text, "Welcome! Here is something to start with.", "welcome")),
                    ],
                },
                new EventPage
                {
                    Conditions = [new VariableCondition("self.welcomed")],
                    Blocks = false,
                    Layer = EventLayer.Below,
                },
            ],
            ReadyObjectKind.Sign =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Commands = [new SayCommand(Line(form.Text, "Nothing is written here.", "text"))],
                },
            ],
            ReadyObjectKind.Spikes =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = form.Picture,
                    Commands = [new EffectsCommand([new DamageEffect(form.Amount)])],
                },
            ],
            ReadyObjectKind.LockedDoor =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Commands =
                    [
                        new IfCommand(
                            [new HasItemCondition(form.Item)],
                            [
                                new EffectsCommand(
                                [
                                    new SetVariableEffect(
                                        "self.opened", VariableScope.Character, VariableOperation.Set, 1),
                                ]),
                            ],
                            [new SayCommand(Line(form.Text, "It is locked.", "locked"))]),
                    ],
                },
                new EventPage { Conditions = [opened], Blocks = false, Layer = EventLayer.Below, Picture = after },
            ],
            ReadyObjectKind.Lever =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Commands =
                    [
                        new EffectsCommand(
                            [new SetVariableEffect(switchName, VariableScope.World, VariableOperation.Set, 1)]),
                    ],
                },
                new EventPage
                {
                    Conditions = [switchOn],
                    Picture = after,
                    Commands = [new SayCommand(Line(form.Text, "The lever does not move.", "stuck"))],
                },
            ],
            _ =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Commands = [new SayCommand(Line(form.Text, "The gate is closed.", "closed"))],
                },
                new EventPage { Conditions = [switchOn], Blocks = false, Layer = EventLayer.Below, Picture = after },
            ],
        };

        var definition = new EventDefinition
        {
            Id = new ContentId<EventDefinition>(Guid.NewGuid()),
            Name = name,
            Pages = pages,
        };
        edits.Add(new AddDefinitionEdit<EventDefinition>(definition));
        edits.Add(new SetEventPlacementEdit(map.Id, new EventPlacement(Guid.NewGuid(), definition.Id, tile)));
        return (edits.ToImmutable(), null);
    }

    /// <summary>The edits that take an object off the map, and its event when nothing else places it.</summary>
    public static ImmutableArray<WorkspaceEdit> Remove(ContentSnapshot content, MapDefinition map, TilePosition tile)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(map);

        if (map.Events.FirstOrDefault(placed => placed.Position == tile) is not { } placement)
        {
            return [];
        }

        var removal = new RemoveEventPlacementEdit(map.Id, placement.Key);
        var shared = content.Maps.Items
            .SelectMany(static other => other.Definition.Events)
            .Any(other => other.Event == placement.Event && other.Key != placement.Key);
        return shared || !content.Definitions.Events.TryGet(placement.Event, out _)
            ? [removal]
            : [removal, new RemoveDefinitionEdit<EventDefinition>(placement.Event)];
    }

    /// <summary>The name a kind shows in the editor.</summary>
    public static string Title(ReadyObjectKind kind) =>
        kind switch
        {
            ReadyObjectKind.LockedDoor => "Locked door",
            ReadyObjectKind.Welcome => "Welcome gift",
            _ => kind.ToString(),
        };
}
