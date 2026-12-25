using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
namespace CryBits.Rendering.Views;

/// <summary>
/// The changed presentation components of one entity.
/// </summary>
/// <remarks>
/// <para>
/// A spawn carries the component set the entity was created with; an update carries only the
/// components that changed. A <see langword="null"/> member therefore means "not part of this
/// record", never "reset to a default".
/// </para>
/// <para>
/// The set is produced by decoding the opaque snapshot component bodies. A component id this build
/// does not understand, or one whose body does not match the expected layout, is dropped while
/// decoding, so an unknown component silently reduces the set instead of rejecting the snapshot.
/// This keeps an older client compatible with a newer server.
/// </para>
/// </remarks>
/// <param name="Position">The placement, when it is part of the record.</param>
/// <param name="Vitals">The health and mana pools, when they are part of the record.</param>
/// <param name="Appearance">The avatar description, when it is part of the record.</param>
/// <param name="Inventory">The inventory, when it is part of the record.</param>
/// <param name="Movement">The in-flight movement, when it is part of the record.</param>
public readonly record struct ReplicaComponentSet(
    PositionView? Position,
    VitalsView? Vitals,
    AppearanceView? Appearance,
    InventoryView? Inventory,
    MovementView? Movement = null)
{
    /// <summary>A set with no components.</summary>
    public static readonly ReplicaComponentSet Empty = new(null, null, null, null, null);


    /// <summary>A player's name and class.</summary>
    public ProfileView? Profile { get; init; }

    /// <summary>The owner's experience and attributes.</summary>
    public ProgressionView? Progression { get; init; }

    /// <summary>The owner's worn items, indexed by equipment slot.</summary>
    public InventoryView? Equipment { get; init; }

    /// <summary>The definition of a non-player character.</summary>
    public ContentId<NpcDefinition>? Npc { get; init; }

    /// <summary>The stack a ground item holds.</summary>
    public GroundItemView? GroundItem { get; init; }

    /// <summary>The owner's accepted quests, or <see langword="null"/> when none is replicated.</summary>
    public QuestLogView? QuestLog { get; init; }

    /// <summary>The owner's hotbar bindings, or <see langword="null"/> when none is replicated.</summary>
    public HotbarView? Hotbar { get; init; }

    /// <summary>The owner's content-defined vital pools, or <see langword="null"/> when none is replicated.</summary>
    public CustomVitalsView? CustomVitals { get; init; }

    /// <summary>Changed inventory slots to merge onto the entity's existing inventory view.</summary>
    public InventoryDeltaView? InventoryDelta { get; init; }

    /// <summary>The entity's active status effects, or <see langword="null"/> when none is replicated.</summary>
    public ActiveStatusesView? ActiveStatuses { get; init; }

    /// <summary>The entity's known spells, or <see langword="null"/> when none is replicated.</summary>
    public SpellbookView? Spellbook { get; init; }

    /// <summary>The entity's cast and projectiles, or <see langword="null"/> when none is replicated.</summary>
    public CastingView? Casting { get; init; }

    /// <summary>What the player sees of map events, or <see langword="null"/> when unchanged.</summary>
    public EventViewsView? Events { get; init; }

    /// <summary>The animation the player started by name, or <see langword="null"/> when unchanged.</summary>
    public EmoteView? Emote { get; init; }

    /// <summary>The title and name colour events gave, when present.</summary>
    public NameStyleView? NameStyle { get; init; }

    /// <summary>The values of the text codes last shown, when present.</summary>
    public ImmutableArray<string>? TextValues { get; init; }

    /// <summary>Returns whether the set carries nothing.</summary>
    public bool IsEmpty =>
        Position is null && Vitals is null && Appearance is null && Inventory is null && InventoryDelta is null
        && Movement is null && Profile is null && Progression is null && Equipment is null && Npc is null
        && GroundItem is null && QuestLog is null && Hotbar is null && CustomVitals is null && ActiveStatuses is null
        && Spellbook is null && Casting is null && Events is null && Emote is null;
}
