using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CryBits.Content.Definitions.Spells;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Saving;

namespace CryBits.Gameplay.Shared.Spells;

/// <summary>A projectile of a spell or a weapon in flight, owned by the character that threw it.</summary>
/// <param name="Source">
/// The identity of the spell or of the weapon item that launched it, or empty for a free slot. Content
/// identities never collide, so it names exactly one of the two.
/// </param>
/// <param name="Target">The character it follows, or none.</param>
/// <param name="X">Horizontal position in world units.</param>
/// <param name="Y">Vertical position in world units.</param>
/// <param name="VelocityX">Horizontal travel per tick in world units.</param>
/// <param name="VelocityY">Vertical travel per tick in world units.</param>
/// <param name="Remaining">World units left before it falls.</param>
/// <param name="Hits">How many more characters it may hit.</param>
/// <param name="Floor">The floor it was launched from and flies on.</param>
/// <param name="LastHit">The character it passed through last, which is not hit again.</param>
/// <param name="Map">The map it flies over.</param>
public readonly record struct Projectile(
    Guid Source,
    EntityHandle Target,
    int X,
    int Y,
    int VelocityX,
    int VelocityY,
    int Remaining,
    short Hits,
    short Floor,
    EntityHandle LastHit,
    MapId Map
)
{
    /// <summary>Whether the slot holds no projectile.</summary>
    public bool IsEmpty => Source == Guid.Empty;
}

/// <summary>The spell a character is preparing and the projectiles it has in flight.</summary>
[Component("rpg.casting", SeenBy = Audience.Everyone, EveryPlayer = true)]
public readonly struct Casting : IEquatable<Casting>, IClientForm<Casting>, IPlaceBound<Casting>
{
    /// <summary>The most projectiles one character has in flight.</summary>
    public const int ProjectileCapacity = 4;

    private readonly ProjectileBuffer _projectiles;

    private Casting(
        ContentId<SpellDefinition> spell,
        EntityHandle target,
        long startTick,
        long finishTick,
        int startX,
        int startY,
        ProjectileBuffer projectiles
    )
    {
        Spell = spell;
        Target = target;
        StartTick = startTick;
        FinishTick = finishTick;
        StartX = startX;
        StartY = startY;
        _projectiles = projectiles;
    }

    /// <summary>Nothing being cast and nothing in flight.</summary>
    public static Casting Empty => default;

    /// <summary>The spell being prepared, or empty.</summary>
    public ContentId<SpellDefinition> Spell { get; }

    /// <summary>The chosen target of the spell being prepared, or none.</summary>
    public EntityHandle Target { get; }

    /// <summary>The tick the preparation started.</summary>
    public long StartTick { get; }

    /// <summary>The tick the spell goes off.</summary>
    public long FinishTick { get; }

    /// <summary>Where the caster stood when the preparation started.</summary>
    public int StartX { get; }

    /// <summary>Where the caster stood when the preparation started.</summary>
    public int StartY { get; }

    /// <summary>Whether a spell is being prepared.</summary>
    public bool IsCasting => !Spell.IsEmpty;

    /// <summary>All projectile slots, free ones included.</summary>
    public ReadOnlySpan<Projectile> Projectiles => _projectiles.AsReadOnlySpan();

    /// <summary>Returns the value without the handles of who is aimed at and who was passed through.</summary>
    /// <remarks>Entity handles are the server's own: clients know entities by their alias and key.</remarks>
    public static Casting ForClients(Casting value)
    {
        var projectiles = value._projectiles;
        for (var index = 0; index < ProjectileCapacity; index++)
        {
            projectiles[index] = projectiles[index] with { Target = default, LastHit = default };
        }

        return new Casting(
            value.Spell,
            default,
            value.StartTick,
            value.FinishTick,
            value.StartX,
            value.StartY,
            projectiles
        );
    }

    /// <summary>A spell being prepared and projectiles in flight stay behind.</summary>
    public static Casting AtNewPlace(Casting value) => Empty;

    /// <summary>Returns a copy preparing a spell.</summary>
    public Casting Begin(
        ContentId<SpellDefinition> spell,
        EntityHandle target,
        long startTick,
        long finishTick,
        int startX,
        int startY
    ) => new(spell, target, startTick, finishTick, startX, startY, _projectiles);

    /// <summary>Returns a copy that prepares nothing.</summary>
    public Casting Stop() => new(default, default, 0, 0, 0, 0, _projectiles);

    /// <summary>Returns a copy with one projectile slot replaced.</summary>
    public Casting WithProjectile(int index, Projectile value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, ProjectileCapacity);
        var copy = _projectiles;
        copy[index] = value;
        return new Casting(Spell, Target, StartTick, FinishTick, StartX, StartY, copy);
    }

    /// <summary>The first free projectile slot, or -1.</summary>
    public int FreeProjectile()
    {
        var projectiles = Projectiles;
        for (var index = 0; index < projectiles.Length; index++)
        {
            if (projectiles[index].IsEmpty)
            {
                return index;
            }
        }

        return -1;
    }

    /// <inheritdoc />
    public bool Equals(Casting other) =>
        Spell == other.Spell
        && Target == other.Target
        && StartTick == other.StartTick
        && FinishTick == other.FinishTick
        && StartX == other.StartX
        && StartY == other.StartY
        && Projectiles.SequenceEqual(other.Projectiles);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Casting other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCasting(this);

    private static int HashCasting(in Casting value)
    {
        const int Head = StableValueHash.GuidSize + 8 + 8 + 8 + 4 + 4;
        const int Entry = StableValueHash.GuidSize + 8 + (5 * 4) + 4 + 8;
        Span<byte> buffer = stackalloc byte[Head + (ProjectileCapacity * Entry)];
        value.Spell.Value.TryWriteBytes(buffer);
        StableValueHash.WriteHandle(buffer[StableValueHash.GuidSize..], value.Target);
        BinaryPrimitives.WriteInt64LittleEndian(buffer[(StableValueHash.GuidSize + 8)..], value.StartTick);
        BinaryPrimitives.WriteInt64LittleEndian(buffer[(StableValueHash.GuidSize + 16)..], value.FinishTick);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[(StableValueHash.GuidSize + 24)..], value.StartX);
        BinaryPrimitives.WriteInt32LittleEndian(buffer[(StableValueHash.GuidSize + 28)..], value.StartY);
        var projectiles = value.Projectiles;
        for (var i = 0; i < projectiles.Length; i++)
        {
            var dst = buffer[(Head + (i * Entry))..];
            var shot = projectiles[i];
            shot.Source.TryWriteBytes(dst);
            StableValueHash.WriteHandle(dst[StableValueHash.GuidSize..], shot.Target);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(StableValueHash.GuidSize + 8)..], shot.X);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(StableValueHash.GuidSize + 12)..], shot.Y);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(StableValueHash.GuidSize + 16)..], shot.VelocityX);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(StableValueHash.GuidSize + 20)..], shot.VelocityY);
            BinaryPrimitives.WriteInt32LittleEndian(dst[(StableValueHash.GuidSize + 24)..], shot.Remaining);
            BinaryPrimitives.WriteInt16LittleEndian(dst[(StableValueHash.GuidSize + 28)..], shot.Hits);
            BinaryPrimitives.WriteInt16LittleEndian(dst[(StableValueHash.GuidSize + 30)..], shot.Floor);
            StableValueHash.WriteHandle(dst[(StableValueHash.GuidSize + 32)..], shot.LastHit);
        }

        return StableValueHash.ToHash(buffer);
    }

    [InlineArray(ProjectileCapacity)]
    private struct ProjectileBuffer
    {
        private Projectile _element0;

        public readonly ReadOnlySpan<Projectile> AsReadOnlySpan() =>
            MemoryMarshal.CreateReadOnlySpan(ref Unsafe.AsRef(in _element0), ProjectileCapacity);
    }
}
