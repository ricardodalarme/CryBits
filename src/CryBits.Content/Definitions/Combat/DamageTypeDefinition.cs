using CryBits.Core.Ids;

namespace CryBits.Content.Definitions.Combat;

/// <summary>
/// A kind of damage, such as fire or poison, with the colour, icon, sound and effect of its hits.
/// </summary>
[Definition("damageType", List = "damageTypes", Title = "Damage")]
public sealed record DamageTypeDefinition : Definition<DamageTypeDefinition>
{
    /// <summary>The highest number of damage types one game can hold.</summary>
    public const int MaxCount = 32;

    /// <summary>The stable lowercase key used in saves, such as <c>fire</c>.</summary>
    public required string Key
    {
        get;
        init => field = ValidateKey(value);
    } = string.Empty;

    /// <summary>The icon shown for the damage type, or <see langword="null"/> when it has none.</summary>
    [Form(Asset = AssetFamily.Image)]
    public AssetId? Icon { get; init; }

    /// <summary>
    /// Which defence answers this damage: physical uses strength against endurance, magical uses
    /// intelligence against will, and pure ignores defence.
    /// </summary>
    public DamageCategory Category { get; init; }

    /// <summary>The colour of the damage number.</summary>
    public LookTint Color { get; init; } = LookTint.White;

    /// <summary>The sound played when a hit of this type lands, or <see langword="null"/> for none.</summary>
    [Form(Asset = AssetFamily.Audio)]
    public AssetId? HitSound { get; init; }

    /// <summary>The effect played when a hit of this type lands, or <see langword="null"/> for none.</summary>
    [Form(Asset = AssetFamily.Image)]
    public AssetId? HitEffect { get; init; }

    private static string ValidateKey(string value)
    {
        var key = value?.Trim() ?? string.Empty;
        if (key.Length is 0 or > 32)
        {
            throw new ArgumentException("A damage type key must be 1 to 32 characters long.", nameof(Key));
        }

        foreach (var character in key)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character != '_')
            {
                throw new ArgumentException(
                    "A damage type key may contain only lowercase ASCII letters, digits and '_'.",
                    nameof(Key)
                );
            }
        }

        return key;
    }
}

/// <summary>
/// How one actor or item reacts to a damage type.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="PerMille"/> is measured in parts per thousand of the incoming damage that remains:
/// </para>
/// <list type="bullet">
/// <item><description><c>0</c> is neutral.</description></item>
/// <item><description><c>500</c> halves damage; <c>1000</c> is immune.</description></item>
/// <item><description><c>-500</c> adds half again; <c>-1000</c> doubles damage.</description></item>
/// <item><description>Below <c>-1000</c> heals instead of harming.</description></item>
/// </list>
/// </remarks>
/// <param name="Type">The damage type.</param>
/// <param name="PerMille">The damage multiplier in parts per thousand, from -2000 to 1000.</param>
public readonly record struct DamageResistance(ContentId<DamageTypeDefinition> Type, int PerMille)
{
    /// <summary>The most negative multiplier: damage heals for twice the amount.</summary>
    public const int MinPerMille = -2000;

    /// <summary>The largest multiplier: the actor is immune.</summary>
    public const int MaxPerMille = 1000;

    /// <summary>Returns <see langword="true"/> when the multiplier is in its allowed range.</summary>
    public bool IsValid => PerMille is >= MinPerMille and <= MaxPerMille;
}
