namespace CryBits.Content.Definitions;

/// <summary>
/// The five primary attributes of a class, item, or NPC.
/// </summary>
/// <param name="Strength">Physical power.</param>
/// <param name="Endurance">Physical resilience.</param>
/// <param name="Intelligence">Magical power and knowledge.</param>
/// <param name="Agility">Speed and precision.</param>
/// <param name="Will">Mental resilience and magical defense.</param>
public readonly record struct StatBlock(
    int Strength,
    int Endurance,
    int Intelligence,
    int Agility,
    int Will)
{
    /// <summary>A stat block with every attribute at zero.</summary>
    public static readonly StatBlock Zero = new(0, 0, 0, 0, 0);
}
