namespace CryBits.Content.Rules;

/// <summary>What dying costs and how long it keeps a player down. A map can change both.</summary>
public sealed record DeathRules
{
    /// <summary>The longest wait before coming back, in seconds.</summary>
    public const int MaxRespawnSeconds = 3600;

    /// <summary>
    /// The wait of a game that names none, in seconds. Long enough to see the death animation.
    /// </summary>
    public const int DefaultRespawnSeconds = 2;

    /// <summary>No cost and a short wait.</summary>
    public static DeathRules Default { get; } = new();

    /// <summary>
    /// The share of the current level's experience lost, in percent. A character never drops below the start
    /// of its level.
    /// </summary>
    public int ExperiencePercent { get; init; }

    /// <summary>Seconds a player stays down before coming back.</summary>
    public int RespawnSeconds { get; init; } = DefaultRespawnSeconds;

    /// <summary>Characters below this level lose nothing; zero protects no one.</summary>
    public int ProtectedBelowLevel { get; init; }

    /// <summary>Whether every value is in range.</summary>
    public bool IsValid =>
        ExperiencePercent is >= 0 and <= 100
        && RespawnSeconds is >= 0 and <= MaxRespawnSeconds
        && ProtectedBelowLevel >= 0;
}
