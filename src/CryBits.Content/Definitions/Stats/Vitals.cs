namespace CryBits.Content.Definitions.Stats;

/// <summary>
/// The hit and magic point pool of a class or NPC.
/// </summary>
/// <param name="Hp">Current hit points.</param>
/// <param name="Mp">Current magic points.</param>
/// <param name="MaxHp">Maximum hit points.</param>
/// <param name="MaxMp">Maximum magic points.</param>
public readonly record struct Vitals(
    [property: Form("HP", "The starting hit points.")] int Hp,
    [property: Form("MP", "The starting magic points.")] int Mp,
    [property: Form("Max HP", "The maximum hit points.", Min = 0)] int MaxHp,
    [property: Form("Max MP", "The maximum magic points.", Min = 0)] int MaxMp
);
