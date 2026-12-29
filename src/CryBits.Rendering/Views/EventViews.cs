using System.Collections.Immutable;
using CryBits.Content.Definitions.Events;
using CryBits.Core.Ids;

namespace CryBits.Rendering.Views;

/// <summary>One event copy the player sees.</summary>
/// <param name="Placement">The index of the copy in its map's event list.</param>
/// <param name="Page">The index of the page seen.</param>
public readonly record struct EventSeen(int Placement, int Page);

/// <summary>What the player sees of the events on their map, and what one of them asks.</summary>
/// <param name="Map">The map.</param>
/// <param name="Seen">The copies and their pages.</param>
/// <param name="Prompt">The event that shows a line or a question, or empty.</param>
/// <param name="PromptPage">The page that runs.</param>
/// <param name="PromptStep">The step with the text.</param>
/// <param name="PromptChoices">One bit for each choice offered.</param>
public sealed record EventViewsView(
    MapId Map,
    ImmutableArray<EventSeen> Seen,
    ContentId<EventDefinition> Prompt,
    int PromptPage,
    int PromptStep,
    int PromptChoices
)
{
    /// <summary>Nothing seen.</summary>
    public static EventViewsView Empty { get; } = new(default, [], default, 0, 0, 0);

    /// <summary>Whether an event is showing something.</summary>
    public bool Asks => !Prompt.IsEmpty;

    /// <inheritdoc />
    public bool Equals(EventViewsView? other) =>
        other is not null
        && Map == other.Map
        && Prompt == other.Prompt
        && PromptPage == other.PromptPage
        && PromptStep == other.PromptStep
        && PromptChoices == other.PromptChoices
        && Seen.AsSpan().SequenceEqual(other.Seen.AsSpan());

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Map, Prompt, PromptStep, Seen.Length);
}
