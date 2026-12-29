using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Views;

/// <summary>
/// The minimal, gameplay-free view of an entity that the renderer draws and animates.
/// </summary>
public interface IRenderActor
{
    /// <summary>The durable identity used to break sort ties deterministically.</summary>
    EntityKey Key { get; }

    /// <summary>What kind of entity this actor represents.</summary>
    EntityKind Kind { get; }

    /// <summary>The latest placement, facing and floor of the actor.</summary>
    PositionView Position { get; }

    /// <summary>The sprite and look description.</summary>
    AppearanceView Appearance { get; }

    /// <summary>The latest movement heading, pace and motion flag, or <see langword="null"/> when idle.</summary>
    MovementView? Movement { get; }

    /// <summary>The current emote, or default when none is active.</summary>
    EmoteView Emote { get; }

    /// <summary>The character class used to resolve a layered look, or <see langword="null"/>.</summary>
    ContentId<ClassDefinition>? ClassId { get; }

    /// <summary>The NPC definition used for NPC tinting, or <see langword="null"/>.</summary>
    ContentId<NpcDefinition>? Npc { get; }

    /// <summary>The worn equipment layers, or <see langword="null"/> when none are worn.</summary>
    InventoryView? Equipment { get; }

    /// <summary>The active status definitions used for status tinting.</summary>
    ImmutableArray<ContentId<StatusDefinition>> StatusIds { get; }

    /// <summary>Whether the actor is currently dead.</summary>
    bool IsDead { get; }

    /// <summary>
    /// Gets the non-negative travel distance in world units through <paramref name="shown"/>,
    /// used to advance walk and run cycles in step with movement.
    /// </summary>
    /// <param name="shown">The world position the actor is being drawn at this frame.</param>
    /// <returns>The non-negative distance in world units.</returns>
    long TravelDistanceAt(WorldPosition shown);
}
