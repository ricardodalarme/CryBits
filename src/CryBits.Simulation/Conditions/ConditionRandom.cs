using CryBits.Contracts.Commands;
using CryBits.Contracts.Events;
using CryBits.Core.Collections;
using CryBits.Core.Determinism;
using CryBits.Core.Ids;
using CryBits.Simulation.Scheduling;

namespace CryBits.Simulation.Conditions;

/// <summary>What a system needs around a condition check: a seeded roll and a way to say why it failed.</summary>
internal static class ConditionRandom
{
    /// <summary>A generator that differs for every tick, actor and salt.</summary>
    internal static DeterministicRandom For(in SystemContext context, EntityHandle actor, uint salt) =>
        DeterministicRandom.Create(Seed(context, actor, salt));

    /// <summary>The seed of <see cref="For"/>, for a check that has to roll the same way again.</summary>
    internal static ulong Seed(in SystemContext context, EntityHandle actor, uint salt) =>
        DeterministicRandom.Create(
            context.Random.Seed(context.Tick.Tick, RandomStream.Effects) ^ 0x636F6E64UL)
            .Fork(((ulong)(uint)actor.Index << 32) | salt)
            .NextUInt64();

    /// <summary>Tells one player why something was refused, on the system chat channel.</summary>
    internal static void Explain(in SystemContext context, EntityHandle actor, string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || context.Events is null)
        {
            return;
        }

        var text = reason.Length > 80 ? reason[..80] : reason;
        context.Events.Emit(
            new ChatMessageEvent(
                actor,
                ChatChannel.System,
                FixedString256.From(text),
                context.Tick.Tick,
                context.World.Entities.Key(actor)));
    }
}
