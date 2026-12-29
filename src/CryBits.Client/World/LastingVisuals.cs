using System.Collections.ObjectModel;
using CryBits.Client.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Rendering.Effects;

namespace CryBits.Client.World;

/// <summary>A shot in flight as it is drawn this frame.</summary>
/// <param name="Owner">Who shot it.</param>
/// <param name="Shot">What the server last said about it.</param>
/// <param name="At">Where it is drawn: a little further along than the server last said.</param>
/// <param name="Id">Stays the same while it flies.</param>
public readonly record struct ShownShot(EntityKey Owner, Projectile Shot, WorldPosition At, long Id);

/// <summary>A lasting effect that has just begun, whose sound should play.</summary>
/// <param name="Owner">Whom it belongs to.</param>
/// <param name="Effect">The effect.</param>
/// <param name="At">Where it began.</param>
public readonly record struct BegunVisual(EntityKey Owner, VisualEffectDefinition Effect, WorldPosition At);

/// <summary>
/// The effects that last as long as something does: preparing a spell, a shot in flight, a status. They
/// follow from what the server says is so now, so someone who arrives in the middle sees them too.
/// </summary>
/// <param name="content">The game.</param>
/// <param name="stage">Where the effects play.</param>
public sealed class LastingVisuals(ContentSnapshot content, VisualStage stage)
{
    /// <summary>How many ticks the server runs in a second.</summary>
    public int TickRate { get; set; } = Core.Time.TickRate.DefaultHertz;

    /// <summary>How often the server moves a shot, in steps per second.</summary>
    // Never drawn further ahead of the server than this.
    private const double MaxAheadTicks = 2;

    // Farther than this from where it should be, a shot is another one.
    private const long SameShotUnits = 2 * WorldUnits.PerTile;

    private readonly List<Track> _tracks = [];
    private readonly List<ShownShot> _shots = [];
    private HashSet<VisualHoldKey> _held = [];
    private HashSet<VisualHoldKey> _before = [];
    private long _nextShot;

    /// <summary>The shots in flight, as drawn this frame.</summary>
    public IReadOnlyList<ShownShot> Shots => _shots;

    /// <summary>The effects that began since the list was last cleared.</summary>
    public Collection<BegunVisual> Begun { get; } = [];

    /// <summary>Forgets every shot and effect.</summary>
    public void Clear()
    {
        _tracks.Clear();
        _shots.Clear();
        _held.Clear();
        _before.Clear();
        Begun.Clear();
    }

    /// <summary>Holds the effects of this frame and releases those of things that have ended.</summary>
    /// <param name="entities">The characters as the server last showed them.</param>
    /// <param name="seconds">Time since the last call.</param>
    /// <param name="locate">Where a character is drawn now.</param>
    public void Update(IEnumerable<ReplicaEntity> entities, double seconds, VisualLocator locate)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(locate);
        (_held, _before) = (_before, _held);
        _held.Clear();
        _shots.Clear();
        foreach (var track in _tracks)
        {
            track.Seen = false;
        }

        foreach (var entity in entities)
        {
            var casting = entity.Get<Casting>();
            if (
                casting.IsCasting
                && content.Definitions.Spells.TryGet(casting.Spell, out var spell)
                && spell.CastingVisual is { } preparing
            )
            {
                Hold(
                    new VisualHoldKey(entity.Key, casting.Spell.Value, casting.StartTick),
                    preparing,
                    locate(entity.Key)
                );
            }

            foreach (var status in entity.ActiveStatuses)
            {
                if (
                    content.Definitions.Get<StatusDefinition>().TryGet(status.StatusId, out var definition)
                    && definition.Visual is { } lasting
                )
                {
                    Hold(new VisualHoldKey(entity.Key, status.StatusId.Value), lasting, locate(entity.Key));
                }
            }

            foreach (var shot in casting.Projectiles)
            {
                if (!shot.IsEmpty)
                {
                    Follow(entity.Key, shot, seconds);
                }
            }
        }

        _tracks.RemoveAll(static track => !track.Seen);
        stage.ReleaseUnheld();
    }

    private void Follow(EntityKey owner, Projectile shot, double seconds)
    {
        var track = Find(owner, shot);
        if (track is null)
        {
            track = new Track
            {
                Owner = owner,
                Shot = shot,
                Id = ++_nextShot,
            };
            _tracks.Add(track);
        }
        else if (track.Shot != shot)
        {
            track.Shot = shot;
            track.Ahead = 0;
        }
        else
        {
            track.Ahead = Math.Min(MaxAheadTicks, track.Ahead + (Math.Max(0, seconds) * TickRate));
        }

        track.Seen = true;
        var at = new WorldPosition(
            shot.X + (int)(shot.VelocityX * track.Ahead),
            shot.Y + (int)(shot.VelocityY * track.Ahead)
        );
        _shots.Add(new ShownShot(owner, shot, at, track.Id));

        if (ShotVisual(shot) is { } trail)
        {
            var facing = Heading.FromVector(shot.VelocityX, shot.VelocityY).Facing;
            var anchors = new VisualAnchors(at, at, at) { Angle = VisualAnchors.AngleOf(facing) };
            Hold(
                new VisualHoldKey(owner, shot.Source, -track.Id),
                trail,
                anchors,
                shot.VelocityX * TickRate / 1000.0,
                shot.VelocityY * TickRate / 1000.0
            );
        }
    }

    // The shot of the last frame nearest to where this one is.
    private Track? Find(EntityKey owner, Projectile shot)
    {
        Track? found = null;
        var closest = SameShotUnits * SameShotUnits;
        foreach (var track in _tracks)
        {
            if (track.Seen || track.Owner != owner || track.Shot.Source != shot.Source)
            {
                continue;
            }

            long x = track.Shot.X - shot.X;
            long y = track.Shot.Y - shot.Y;
            var distance = (x * x) + (y * y);
            if (distance <= closest)
            {
                (found, closest) = (track, distance);
            }
        }

        return found;
    }

    /// <summary>The effect that trails a shot of a spell, or of a weapon.</summary>
    /// <param name="shot">The shot.</param>
    public ContentId<VisualEffectDefinition>? ShotVisual(Projectile shot) =>
        content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(shot.Source), out var spell)
            ? spell.ProjectileVisual
            : Weapon(shot)?.ProjectileVisual;

    /// <summary>The weapon that fired a shot, which travels under the identity of its item or its monster.</summary>
    /// <param name="shot">The shot.</param>
    public WeaponProfile? Weapon(Projectile shot) =>
        content.Definitions.Items.TryGet(new ContentId<ItemDefinition>(shot.Source), out var item) ? item.Weapon
        : content.Definitions.Npcs.TryGet(new ContentId<NpcDefinition>(shot.Source), out var archer) ? archer.Weapon
        : null;

    private void Hold(
        in VisualHoldKey key,
        ContentId<VisualEffectDefinition> visual,
        VisualAnchors? at,
        double driftX = 0,
        double driftY = 0
    )
    {
        if (
            at is { } anchors
            && content.Definitions.VisualEffects.TryGet(visual, out var effect)
            && stage.Hold(key, effect, anchors, driftX, driftY)
            && _held.Add(key)
            && !_before.Contains(key)
        )
        {
            Begun.Add(new BegunVisual(key.Owner, effect, anchors.Feet));
        }
    }

    private sealed class Track
    {
        public required EntityKey Owner { get; init; }

        public required Projectile Shot { get; set; }

        public required long Id { get; init; }

        public double Ahead { get; set; }

        public bool Seen { get; set; }
    }
}
