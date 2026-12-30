using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace CryBits.Content.Rules;

/// <summary>
/// The complete set of integer game tunables carried by a content snapshot.
/// </summary>
/// <remarks>
/// <para>
/// Rules contain values only: no delegates, no formulas, and no floating point. Systems interpret
/// them with integer arithmetic so every host reaches the same result.
/// </para>
/// <para>
/// The struct is a plain value type and the compiler-generated default is <em>not</em> a valid rule
/// set; it has zero speeds, zero progression, and a zero attack reach. Construct it explicitly or
/// use <see cref="Default"/>. Check <see cref="IsInitialized"/> before using a value received from
/// untrusted or unvalidated input. Content validation (W2-C/W2-D) owns the full field-level checks;
/// this property only distinguishes an inert default from a constructed rule set.
/// </para>
/// </remarks>
/// <param name="Movement">The movement tunables.</param>
/// <param name="Combat">The combat tunables.</param>
/// <param name="Vitals">The vital regeneration tunables.</param>
/// <param name="Progression">The character progression tunables.</param>
/// <param name="Loot">The loot tunables.</param>
/// <param name="Shops">The shop price tunables.</param>
[method: JsonConstructor]
public readonly record struct GameRules(
    MovementRules Movement,
    CombatRules Combat,
    VitalsRules Vitals,
    ProgressionRules Progression,
    LootRules Loot,
    ShopRules Shops
)
{
    /// <summary>The tile size of a game that does not choose one.</summary>
    public const int DefaultTileSize = 32;

    /// <summary>The smallest tile size a game can choose.</summary>
    public const int MinTileSize = 8;

    /// <summary>The largest tile size a game can choose.</summary>
    public const int MaxTileSize = 256;

    // Zero means the default, so a default struct and one that names 32 are equal.

    /// <summary>
    /// The edge of one tile in art pixels. It only changes how the game is drawn: one tile is always
    /// the same number of world units.
    /// </summary>
    public int TileSize
    {
        get => field == 0 ? DefaultTileSize : field;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, MinTileSize);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxTileSize);
            field = value == DefaultTileSize ? 0 : value;
        }
    }

    /// <summary>The size of the bag, the hotbar and the quest log.</summary>
    [AllowNull]
    public SizeRules Sizes
    {
        get => field ?? SizeRules.Default;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!value.IsValid)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A size is out of range.");
            }

            field = value == SizeRules.Default ? null : value;
        }
    }

    /// <summary>What dying costs and how long it keeps a player down.</summary>
    [AllowNull]
    public DeathRules Death
    {
        get => field ?? DeathRules.Default;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!value.IsValid)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A death rule is out of range.");
            }

            field = value == DeathRules.Default ? null : value;
        }
    }

    // Null means the default, so naming the default values does not make two rule sets differ.

    /// <summary>Player combat, the combat state, and loot ownership.</summary>
    [AllowNull]
    public FairPlayRules FairPlay
    {
        get => field ?? FairPlayRules.Default;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!value.IsValid)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A fair play rule is out of range.");
            }

            field = value == FairPlayRules.Default ? null : value;
        }
    }

    /// <summary>The settings of the chat channels.</summary>
    [AllowNull]
    public ChatRules Chat
    {
        get => field ?? ChatRules.Default;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!value.IsValid)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "A chat rule is out of range.");
            }

            field = value == ChatRules.Default ? null : value;
        }
    }

    /// <summary>
    /// The baseline rules used by an empty content snapshot.
    /// </summary>
    /// <remarks>
    /// Values are tuned for the 30 Hz authoritative tick: walk 64 and run 128 world units per tick
    /// with a 3:2 diagonal cost, base damage 10, a 5% critical chance (50 per mille) at a 150% damage
    /// multiplier (1500 per mille), a 23-tick attack cycle with no wind-up, one hit tick and 22
    /// recovery ticks, and one-tile reach, regeneration every 30 ticks, level 1 experience 100 growing
    /// by 150 per mille up to level 99, three attribute points per level with full party sharing,
    /// neutral loot and buy multipliers, and a half-price sell multiplier.
    /// </remarks>
    public static GameRules Default { get; } =
        new(
            new MovementRules(64, 128, 3, 2),
            new CombatRules(10, 1, 50, 1500, 0, 1, 22, 1),
            new VitalsRules(30, 1, 1),
            new ProgressionRules(100, 150, 99, 3, 100),
            new LootRules(1000),
            new ShopRules(1000, 500)
        );

    /// <summary>What players see on the minimap and the map.</summary>
    public MapRules Map { get; init; }

    /// <summary>Day and night. The default value has no clock.</summary>
    public ClockRules Clock
    {
        get;
        init
        {
            if (!value.IsValid)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "A clock value is out of range, or dawnHour is not earlier than duskHour."
                );
            }

            field = value;
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when the rule set was constructed rather than defaulted.
    /// </summary>
    /// <remarks>
    /// This does not re-run the range validation of every nested rule and does not replace W2-D
    /// content validation. It only answers whether the value carries a usable movement, combat, and
    /// progression configuration, which is exactly what <c>default(GameRules)</c> lacks.
    /// </remarks>
    public bool IsInitialized =>
        Movement.WalkUnitsPerTick > 0
        && Movement.RunUnitsPerTick >= Movement.WalkUnitsPerTick
        && Movement.DiagonalCostNumerator > 0
        && Movement.DiagonalCostDenominator > 0
        && Combat.CriticalMultiplierPerMille >= 1000
        && Combat.AttackRangeTiles > 0
        && Progression.BaseExperience > 0
        && Progression.MaxLevel > 0;
}
