namespace CryBits.Content.Definitions;

/// <summary>Genders a class or NPC is allowed to use.</summary>
/// <remarks>The enum is a bit mask so a class can allow more than one gender.</remarks>
[Flags]
public enum Gender
{
    /// <summary>The male gender.</summary>
    Male = 1,

    /// <summary>The female gender.</summary>
    Female = 2,

    /// <summary>Both genders are allowed.</summary>
    Unisex = Male | Female,
}
