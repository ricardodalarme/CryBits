namespace CryBits.Content.Definitions;

/// <summary>
/// The hit and magic point pool of a class or NPC.
/// </summary>
/// <param name="Hp">Current hit points.</param>
/// <param name="Mp">Current magic points.</param>
/// <param name="MaxHp">Maximum hit points.</param>
/// <param name="MaxMp">Maximum magic points.</param>
public readonly record struct Vitals(int Hp, int Mp, int MaxHp, int MaxMp);
