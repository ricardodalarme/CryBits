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

    /// <summary>Applies a named status to the target.</summary>
    public const string ApplyStatus = "apply_status";

    /// <summary>Removes a named status from the target.</summary>
    public const string RemoveStatus = "remove_status";
}
