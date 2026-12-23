using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Simulation.Effects;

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
public readonly record struct EffectRequest(
    EntityHandle Source,
    EntityHandle Target,
    Effect Effect,
    int Depth = 0,
    ConsumedItem Consumed = default);

/// <summary>
/// The item a consumption spent on an effect request. When none of one consumption's requests applies, the
/// <see cref="EffectSystem"/> gives the item back and rejects the command.
/// </summary>
/// <param name="Item">The item spent, or empty when there is nothing to give back.</param>
/// <param name="Slot">The inventory slot it came from.</param>
/// <param name="Sequence">The command's sequence number.</param>
public readonly record struct ConsumedItem(ContentId<ItemDefinition> Item, int Slot, uint Sequence);
