namespace CryBits.Content.Definitions.Items;

/// <summary>The broad category of an item definition.</summary>
public enum ItemKind
{
    /// <summary>An item that is consumed to apply potion effects.</summary>
    Consumable,

    /// <summary>An item that occupies an equipment slot.</summary>
    Equipment,

    /// <summary>A currency item used for trade.</summary>
    Currency,

    /// <summary>A crafting or quest material without active behavior.</summary>
    Material,

    /// <summary>An item that only exists to advance a quest.</summary>
    Quest,
}
