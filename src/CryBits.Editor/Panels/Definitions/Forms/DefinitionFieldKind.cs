namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>The kind of cell a generated definition form shows for a field.</summary>
public enum DefinitionFieldKind
{
    /// <summary>A plain single-line text value.</summary>
    Text = 0,

    /// <summary>Translated text stored through a localization key.</summary>
    LocalizationText = 1,

    /// <summary>A whole number.</summary>
    Integer = 2,

    /// <summary>A large whole number.</summary>
    LongInteger = 3,

    /// <summary>A true or false check box.</summary>
    Boolean = 4,

    /// <summary>An enum choice.</summary>
    Enum = 5,

    /// <summary>An optional enum, or any other choice with a clear "none" entry.</summary>
    Choice = 6,

    /// <summary>A typed reference to an asset, map, or definition.</summary>
    Reference = 7,

    /// <summary>An immutable list of rows.</summary>
    List = 8,

    /// <summary>An enum whose flags combine into one value, shown as one check box per flag.</summary>
    Flags = 9,

    /// <summary>A value a list row keeps without showing it.</summary>
    Carried = 100,
}
