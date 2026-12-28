using System.Collections.Immutable;
using System.ComponentModel;
using CryBits.Core.Ids;

namespace CryBits.Content.Definitions;

/// <summary>
/// One gesture a player can make, such as waving or sitting down: typed as <c>/wave</c> or picked from the
/// list. It is only for show and never changes the game. A game without any has no gesture list.
/// </summary>
[FormType(
    TextKey = "emote",
    NameHelp = "The name players read in the gesture list.",
    DescriptionHelp = "A short note for the makers."
)]
[Definition("emote", List = "emotes", Title = "Gestures")]
public sealed record EmoteDefinition : Definition<EmoteDefinition>, IValidatedDefinition
{
    /// <summary>The longest command and animation name, in characters.</summary>
    public const int MaxName = 31;

    /// <summary>What a player types after the slash.</summary>
    [Description("What players type after the slash, such as wave. Small letters, digits and dashes.")]
    public string Command { get; init; } = string.Empty;

    /// <summary>The animation of the character's picture, or empty for none.</summary>
    [Description(
        "The animation of the character's picture to play, such as sit. Empty for none. A character whose picture has no sit animation is drawn lower instead."
    )]
    public string Animation { get; init; } = string.Empty;

    /// <summary>What appears and sounds over the character.</summary>
    [DisplayName("Balloon and sound")]
    [Description("The effect shown over the character: a balloon picture, particles and a sound.")]
    public ContentId<VisualEffectDefinition>? Visual { get; init; }

    /// <summary>What a player needs to make it, so that some can be found or bought.</summary>
    [Description("What a player must have or have done to use it. Empty means everyone.")]
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <inheritdoc />
    public IEnumerable<string> Validate()
    {
        if (!IsName(Command))
        {
            yield return "command must be 1 to 31 small letters, digits or dashes, such as wave";
        }

        if (Animation.Length > 0 && !IsName(Animation))
        {
            yield return "animation must be up to 31 small letters, digits or dashes, such as sit, or empty";
        }

        if (Animation.Length == 0 && Visual is null)
        {
            yield return "choose an animation or a balloon and sound, or nothing is seen";
        }
    }

    private static bool IsName(string name) =>
        name.Length is > 0 and <= MaxName
        && name.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_');
}
