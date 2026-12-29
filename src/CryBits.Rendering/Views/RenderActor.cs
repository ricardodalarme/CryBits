using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Views;

/// <summary>
/// A standalone renderable actor that is not backed by a live replica, such as a cutscene puppet,
/// a character-screen portrait, or a test fixture.
/// </summary>
public sealed record RenderActor : IRenderActor
{
    /// <inheritdoc />
    public EntityKey Key { get; init; }

    /// <inheritdoc />
    public EntityKind Kind { get; init; }

    /// <inheritdoc />
    public PositionView Position { get; init; } = PositionView.Zero;

    /// <inheritdoc />
    public AppearanceView Appearance { get; init; } = AppearanceView.Blank;

    /// <inheritdoc />
    public MovementView? Movement { get; init; }

    /// <inheritdoc />
    public EmoteView Emote { get; init; }

    /// <inheritdoc />
    public ContentId<ClassDefinition>? ClassId { get; init; }

    /// <inheritdoc />
    public ContentId<NpcDefinition>? Npc { get; init; }

    /// <inheritdoc />
    public InventoryView? Equipment { get; init; }

    /// <inheritdoc />
    public ImmutableArray<ContentId<StatusDefinition>> StatusIds { get; init; } = [];

    /// <inheritdoc />
    public bool IsDead { get; init; }

    /// <summary>How far the actor has already walked, in world units.</summary>
    public long Walked { get; init; }

    /// <inheritdoc />
    public long TravelDistanceAt(WorldPosition shown) => Math.Max(0, Walked + Distance(Position.World, shown));

    /// <summary>Makes a puppet that looks like a kind of NPC.</summary>
    /// <param name="key">A durable identity among what is drawn.</param>
    /// <param name="npc">The NPC definition.</param>
    /// <param name="at">Where it stands.</param>
    /// <param name="facing">Which way it faces.</param>
    /// <param name="walking">Whether it is walking.</param>
    /// <param name="walked">How far it has walked, in world units.</param>
    /// <returns>The actor.</returns>
    public static RenderActor NpcPuppet(
        EntityKey key,
        NpcDefinition npc,
        WorldPosition at,
        Direction facing,
        bool walking = false,
        long walked = 0
    )
    {
        ArgumentNullException.ThrowIfNull(npc);
        return new RenderActor
        {
            Key = key,
            Kind = EntityKind.Npc,
            Position = new PositionView(at.ToTile(), at, facing),
            Movement = new MovementView(0, MovementPace.Walk, walking),
            Appearance = new AppearanceView(npc.Sprite, 0, 0, 0, 0),
            Npc = npc.Id,
            Walked = walked,
        };
    }

    /// <summary>Makes a standing player actor for portrait rendering.</summary>
    /// <param name="characterClass">The character's class definition.</param>
    /// <param name="sprite">The fallback sprite asset.</param>
    /// <param name="look">The chosen look definition, or empty for the fallback sprite.</param>
    /// <param name="equipment">The worn item ids indexed by equipment slot.</param>
    /// <returns>The standing actor.</returns>
    public static RenderActor Standing(
        ContentId<ClassDefinition> characterClass,
        AssetId sprite,
        ContentId<LookDefinition> look,
        IReadOnlyList<Guid> equipment
    )
    {
        ArgumentNullException.ThrowIfNull(equipment);
        InventoryView? worn = null;
        if (equipment.Count > 0)
        {
            var slots = ImmutableArray.CreateBuilder<InventorySlotView>(equipment.Count);
            for (var index = 0; index < equipment.Count; index++)
            {
                var item = equipment[index];
                slots.Add(
                    item == Guid.Empty
                        ? InventorySlotView.Empty
                        : new InventorySlotView(new ContentId<ItemDefinition>(item), 1)
                );
            }

            worn = new InventoryView(slots.MoveToImmutable());
        }

        return new RenderActor
        {
            Key = new EntityKey(Guid.Empty),
            Kind = EntityKind.Player,
            ClassId = characterClass,
            Appearance = new AppearanceView(sprite, 0, 0, 0, 0, look),
            Equipment = worn,
        };
    }

    private static long Distance(WorldPosition from, WorldPosition to)
    {
        var deltaX = Math.Abs((long)to.X - from.X);
        var deltaY = Math.Abs((long)to.Y - from.Y);
        if (deltaX > int.MaxValue / 2L || deltaY > int.MaxValue / 2L)
        {
            return Math.Max(deltaX, deltaY);
        }

        return IntegerMath.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
    }
}
