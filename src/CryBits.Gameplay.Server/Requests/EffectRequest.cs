using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Server.Requests;

/// <summary>
/// A request to apply one content effect to a target on behalf of a source.
/// </summary>
/// <remarks>
/// Producers such as item use, dialogue rewards, and future spell casts append requests to the
/// tick's command buffer. The source is carried separately from the effect so kill credit and logs
/// can attribute the outcome to the entity that caused it without storing runtime state in content.
/// </remarks>
/// <param name="Source">The entity that caused the effect, or <see cref="EntityHandle.None"/> for an environment.</param>
/// <param name="Target">The entity that receives the effect.</param>
/// <param name="Effect">The content effect to apply.</param>
/// <param name="Depth">The zero-based chain depth; a root request starts at zero.</param>
/// <param name="Consumed">The item spent on this request, given back when its consumption applies nothing.</param>
/// <param name="Action">The action this request is one part of, or <see langword="null"/> on its own.</param>
public readonly record struct EffectRequest(
    EntityHandle Source,
    EntityHandle Target,
    Effect Effect,
    int Depth = 0,
    ConsumedItem Consumed = default,
    EffectAction? Action = null
);

/// <summary>
/// One thing a player did that carries several effects, such as using an item or choosing an answer. The
/// requests that share an instance are appended together and apply together or not at all: when one cannot
/// move its items, none applies.
/// </summary>
/// <param name="Sequence">The command sequence a refusal answers.</param>
/// <param name="Gate">Conditions the actor must still meet when the effects apply.</param>
/// <param name="GateSeed">The seed that makes chance conditions in the gate roll as they did before.</param>
public sealed record EffectAction(uint Sequence, ImmutableArray<Condition> Gate, ulong GateSeed)
{
    /// <summary>Called in the same tick when the action is refused, so its author can take its own step back.</summary>
    public Action? OnRefused { get; init; }

    /// <summary>Who is told of a refusal when the requests have another source.</summary>
    public EntityHandle? Actor { get; init; }
}

/// <summary>
/// The item a consumption spent on an effect request. When none of one consumption's requests applies, the
/// <c>EffectSystem</c> gives the item back and rejects the command.
/// </summary>
/// <param name="Item">The item spent, or empty when there is nothing to give back.</param>
/// <param name="Slot">The inventory slot it came from.</param>
/// <param name="Sequence">The command's sequence number.</param>
public readonly record struct ConsumedItem(ContentId<ItemDefinition> Item, int Slot, uint Sequence);
