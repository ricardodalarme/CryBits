using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Views;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Scenes;

/// <summary>
/// The inputs of one <see cref="SceneBuilder"/> pass.
/// </summary>
/// <remarks>
/// <para>
/// The request is a value object: the builder reads it, produces a <see cref="SceneFrame"/>, and keeps
/// no reference to it. A host can therefore reuse one request shape per frame with a new camera or a
/// new placement function without a builder-side reset.
/// </para>
/// <para>
/// <see cref="Placement"/> is the interpolation seam. A host that owns an
/// <see cref="CryBits.Rendering.Interpolation.InterpolationClock"/> passes the resolved world
/// position here; the scene builder never reads the clock or the protocol itself. Leaving it
/// <see langword="null"/> uses the newest replicated position, which is the freeze-on-stall behaviour
/// the interpolation layer documents.
/// </para>
/// </remarks>
public sealed record SceneBuildRequest
{
    /// <summary>The published map to draw.</summary>
    public required MapContent Map { get; init; }

    /// <summary>The content revision the map belongs to.</summary>
    public required ContentRevision Revision { get; init; }

    /// <summary>The camera the frame is built for.</summary>
    public required CameraView Camera { get; init; }

    /// <summary>The replica to draw entities from, or <see langword="null"/> for map-only frames.</summary>
    public ReplicaWorld? Replica { get; init; }

    /// <summary>Characters drawn beside the replicated ones, such as the actors of a cutscene.</summary>
    public IReadOnlyList<ReplicaEntity>? Puppets { get; init; }

    /// <summary>Which replicated entities are not drawn now, or <see langword="null"/> for none.</summary>
    public Func<ReplicaEntity, bool>? Hidden { get; init; }

    /// <summary>
    /// The shared animation clock tick used for character and animated tile frames. Hosts advance it
    /// from the same simulation timeline they use for interpolation and input.
    /// </summary>
    public ulong AnimationTick { get; init; }

    /// <summary>
    /// Returns the transient one-shot animation cue for an entity, such as an attack or hurt reaction,
    /// or <see langword="null"/> when none is active. The builder never reads an event stream itself.
    /// </summary>
    public Func<ReplicaEntity, CharacterAnimationCue?>? AnimationCue { get; init; }

    /// <summary>Resolves a render position for an entity, or <see langword="null"/> for the replicated one.</summary>
    public Func<ReplicaEntity, WorldPosition>? Placement { get; init; }

    /// <summary>The floor an entity is drawn on, when it differs from its last replicated one.</summary>
    public Func<ReplicaEntity, int>? Floor { get; init; }

    /// <summary>
    /// How strongly a character flashes white now, from zero to 255, or <see langword="null"/> for none.
    /// </summary>
    public Func<ReplicaEntity, byte>? Flash { get; init; }

    /// <summary>Extra commands appended above the fringe layer, or <see langword="null"/> for none.</summary>
    /// <remarks>
    /// The list is appended verbatim, so a structural command in it keeps its position. A screen-space
    /// overlay can append <see cref="SetCamera"/> with an identity camera and/or
    /// <see cref="SetScissor"/> and only the following overlay draws are affected; the world camera and
    /// clip stay in force for everything already emitted.
    /// </remarks>
    public DrawList? Overlays { get; init; }

    /// <summary>Whether chunks outside the camera are skipped. Defaults to <see langword="true"/>.</summary>
    public bool CullChunks { get; init; } = true;
}
