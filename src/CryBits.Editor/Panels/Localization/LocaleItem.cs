using System.Globalization;

namespace CryBits.Editor.Panels.Localization;

/// <summary>One locale of the list: its language and how much of it is translated.</summary>
/// <param name="Code">The locale code.</param>
/// <param name="Missing">How many keys it lacks.</param>
public sealed record LocaleItem(string Code, int Missing)
{
    /// <summary>The language as its speakers write it.</summary>
    public string Name
    {
        get
        {
            try
            {
                var name = CultureInfo.GetCultureInfo(Code).NativeName;
                return name.Length == 0 ? Code : char.ToUpperInvariant(name[0]) + name[1..];
            }
            catch (CultureNotFoundException)
            {
                return Code;
            }
        }
    }

    /// <summary>Whether it answers for the texts other languages lack.</summary>
    public bool IsFallback { get; init; }

    /// <summary>Whether no key is missing.</summary>
    public bool IsComplete => Missing == 0;

    /// <summary>Whether any key is missing.</summary>
    public bool HasMissing => Missing > 0;

    /// <summary>How many keys are missing.</summary>
    public string MissingText => FormattableString.Invariant($"{Missing} missing");

    /// <inheritdoc />
    public override string ToString() => Code;
}
