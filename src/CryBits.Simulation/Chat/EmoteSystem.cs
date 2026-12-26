using CryBits.Contracts.Characters;
using CryBits.Contracts.Chat;
using CryBits.Simulation.Common;
using CryBits.Contracts.Spells;
using CryBits.Content.Definitions;
using CryBits.Simulation.Scheduling;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Vitals;

namespace CryBits.Simulation.Chat;

/// <summary>
/// Starts the animation a player names in the chat, and ends it when they move, attack, cast or die.
/// </summary>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(MovementState), typeof(VitalPools), typeof(Casting), typeof(AttackState),
        typeof(PlayerProfile), typeof(Appearance),
    ],
    Writes = [typeof(Emote)],
    After = [typeof(ChatSystem)],
    RunsAfter = [SystemNames.Movement, SystemNames.Combat],
    Cadence = 1)]
public sealed class EmoteSystem : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var pending = context.Commands is { } commands ? commands.Get<ChatCommand>() : [];
        for (var index = 0; index < pending.Length; index++)
        {
            var command = pending[index];
            if (world.Entities.IsAlive(command.Actor)
                && world.Has<PlayerProfile>(command.Actor)
                && ChatSystem.TrySanitize(command.Message, out var said)
                && said.ToString() is { } line
                && !SlashLine.IsCommand(context.Content, line)
                && Emotes.Named(context.Content, world, command.Actor, line) is { } name)
            {
                using var write = world.Write<Emote>(command.Actor);
                write.Value = new Emote(name, context.Tick.Tick.Value);
            }
        }

        foreach (var handle in world.Query<Emote>())
        {
            var emote = world.Read<Emote>(handle);
            if (emote.Name.IsEmpty)
            {
                continue;
            }

            if ((world.Has<MovementState>(handle) && world.Read<MovementState>(handle).Moving)
                || (world.Has<VitalPools>(handle) && world.Read<VitalPools>(handle).IsDead)
                || (world.Has<Casting>(handle) && world.Read<Casting>(handle).IsCasting)
                || (world.Has<AttackState>(handle) && world.Read<AttackState>(handle).LastAttackTick >= emote.StartTick))
            {
                using var write = world.Write<Emote>(handle);
                write.Value = Emote.None;
            }
        }
    }
}
