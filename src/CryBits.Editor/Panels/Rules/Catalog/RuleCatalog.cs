namespace CryBits.Editor.Panels.Rules.Catalog;

/// <summary>Every rule the screen edits, in the order it shows them.</summary>
internal static class RuleCatalog
{
    /// <summary>The group that also shows the damage formula and its tools.</summary>
    public const string Combat = "Combat";

    /// <summary>The group that also shows the experience curve.</summary>
    public const string Levels = "Levels";

    public static IReadOnlyList<RuleGroup> Create(RuleWriter writer) =>
        [
            Group(Combat, CombatFields.All, writer),
            Group("Health and mana", VitalsFields.All, writer),
            Group(Levels, LevelFields.All, writer),
            Group("Death", DeathFields.All, writer),
            Group("Fair play", FairPlayFields.All, writer),
            Group("Chat", ChatFields.All, writer),
            Group("Day and night", ClockFields.All, writer),
            Group("Screen", ScreenFields.All, writer),
            Group("Sizes", SizeFields.All, writer),
            Group("Loot and shops", LootFields.All, writer),
            Group("Movement", MovementFields.All, writer),
        ];

    private static RuleGroup Group(string name, Func<IReadOnlyList<RuleField>> fields, RuleWriter writer)
    {
        var made = fields();
        foreach (var field in made)
        {
            field.Attach(name, writer);
        }

        return new RuleGroup(name, made);
    }
}
