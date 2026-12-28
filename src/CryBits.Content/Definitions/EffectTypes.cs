namespace CryBits.Content.Definitions;

/// <summary>
/// The discriminator names of the built-in effect kinds.
/// </summary>
/// <remarks>
/// These names are the stable <c>type</c> values content authors write in JSON. Modules add their own
/// names; they are not reserved to this list.
/// </remarks>
public static class EffectTypes
{
    /// <summary>Lowers the target's hit points.</summary>
    public const string Damage = "damage";

    /// <summary>Raises the target's hit points up to its maximum.</summary>
    public const string Heal = "heal";

    /// <summary>Changes a target vital pool by a signed amount.</summary>
    public const string ChangeVital = "change_vital";

    /// <summary>Adds items to the target's inventory.</summary>
    public const string GiveItem = "give_item";

    /// <summary>Removes items from the target's inventory.</summary>
    public const string TakeItem = "take_item";

    /// <summary>Awards experience to the target.</summary>
    public const string GiveExperience = "give_experience";

    /// <summary>Moves the target to a tile on another or the same map.</summary>
    public const string Warp = "warp";

    /// <summary>Binds where the target comes back after dying.</summary>
    public const string SetRespawn = "set_respawn";

    /// <summary>Applies a named status to the target.</summary>
    public const string ApplyStatus = "apply_status";

    /// <summary>Removes a named status from the target.</summary>
    public const string RemoveStatus = "remove_status";

    /// <summary>Teaches a spell.</summary>
    public const string LearnSpell = "learn_spell";

    /// <summary>Teaches a recipe.</summary>
    public const string LearnRecipe = "learn_recipe";

    /// <summary>Moves a target forward.</summary>
    public const string Dash = "dash";

    /// <summary>Mutates a character or world variable or switch.</summary>
    public const string SetVariable = "set_variable";

    /// <summary>Restores the target's hit points and magic points to full.</summary>
    public const string FullRestore = "full_restore";

    /// <summary>Damages the target and heals the source for a percentage of the damage dealt.</summary>
    public const string Drain = "drain";

    /// <summary>Revives a dead target with a percentage of its maximum hit points.</summary>
    public const string Revive = "revive";

    /// <summary>Grants unspent stat points to the target.</summary>
    public const string GiveStatPoints = "give_stat_points";

    /// <summary>Changes the target's character class.</summary>
    public const string ChangeClass = "change_class";

    /// <summary>Refunds all allocated stat points back to unspent stat points.</summary>
    public const string ResetStats = "reset_stats";

    /// <summary>Shows a visual effect on the target.</summary>
    public const string PlayVisual = "play_visual";

    /// <summary>Calls a temporary summon owned by the applying source.</summary>
    public const string Summon = "summon";
}
