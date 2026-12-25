using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Content.Definitions;
using CryBits.Simulation.Scheduling;
using CombatComponent = CryBits.Contracts.Components.Combat;
using MovementComponent = CryBits.Contracts.Components.Movement;
using VitalsComponent = CryBits.Contracts.Components.Vitals;

namespace CryBits.Simulation.Systems.Chat;

/// <summary>
/// Starts the animation a player names in the chat, and ends it when they move, attack, cast or die.
/// </summary>
[System(
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(MovementComponent), typeof(VitalsComponent), typeof(Casting), typeof(CombatComponent),
        typeof(PlayerProfile), typeof(Appearance),
    ],
    Writes = [typeof(Emote)],
    After = [
        typeof(ChatSystem),
        typeof(CryBits.Simulation.Systems.Movement.MovementSystem),
        typeof(CryBits.Simulation.Systems.Combat.CombatSystem),
    ],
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

            if ((world.Has<MovementComponent>(handle) && world.Read<MovementComponent>(handle).Moving)
                || (world.Has<VitalsComponent>(handle) && world.Read<VitalsComponent>(handle).IsDead)
                || (world.Has<Casting>(handle) && world.Read<Casting>(handle).IsCasting)
                || (world.Has<CombatComponent>(handle) && world.Read<CombatComponent>(handle).LastAttackTick >= emote.StartTick))
            {
                using var write = world.Write<Emote>(handle);
                write.Value = Emote.None;
            }
        }
    }
}
