namespace CryBits.Content.Rules;

/// <summary>What the game lets players see on the minimap and the map.</summary>
/// <param name="ShowEnemies">
/// Whether nearby monsters are marked. Friendly characters, shops, quests and the party are always marked.
/// </param>
public readonly record struct MapRules(bool ShowEnemies);
