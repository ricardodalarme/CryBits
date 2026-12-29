using CryBits.Contracts.Modules;

namespace CryBits.Networking.Snapshots;

/// <summary>
/// Decoder limits that bound allocation before any untrusted length is trusted.
/// </summary>
/// <param name="MaxSnapshotBytes">Largest accepted snapshot payload in bytes.</param>
/// <param name="MaxEntitiesPerSection">Largest accepted spawn, update, or despawn count.</param>
/// <param name="MaxComponentsPerEntity">Largest accepted component count in one set.</param>
/// <param name="Game">The game whose entity-kind table says what a spawn must carry, or <see langword="null"/> to skip that check.</param>
/// <remarks>
/// The defaults are safe for untrusted input. A server may raise a limit for an
/// in-process test, but a public endpoint should keep the protocol ceiling.
/// </remarks>
public readonly record struct SnapshotCodecOptions(
    int MaxSnapshotBytes,
    int MaxEntitiesPerSection,
    int MaxComponentsPerEntity,
    GameModel? Game = null
)
{
    /// <summary>The default decoder limits, without a game's spawn requirements.</summary>
    public static SnapshotCodecOptions Default =>
        new(SnapshotCodec.MaxSnapshotBytes, MaxEntitiesPerSectionDefault, MaxComponentsPerEntityDefault);

    /// <summary>The default limits with a game's spawn requirements.</summary>
    /// <param name="game">The game whose entity-kind table is applied to spawns.</param>
    /// <returns>The options.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="game"/> is <see langword="null"/>.</exception>
    public static SnapshotCodecOptions For(GameModel game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Default with { Game = game };
    }

    /// <summary>Default entity limit per section.</summary>
    public const int MaxEntitiesPerSectionDefault = 4096;

    /// <summary>Default component limit per entity.</summary>
    public const int MaxComponentsPerEntityDefault = 256;
}
