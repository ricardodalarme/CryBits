using CryBits.Core.Collections;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Content.Definitions;
using CryBits.Simulation.Scheduling;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Contracts.Movement;
using CryBits.Gameplay.Shared.Vitals;

namespace CryBits.Gameplay.Server.Chat;

/// <summary>
/// Starts the animation a player names in the chat, and ends it when they move, attack, cast or die.
/// </summary>
[System(
    Name = "rpg.emotes",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(MovementState), typeof(VitalPools), typeof(Casting), typeof(AttackState),
        typeof(PlayerProfile), typeof(Appearance),
    ],
    Writes = [typeof(Emote)],
    RunsAfter = ["rpg.movement", "rpg.combat", "rpg.chat"],
    Cadence = 1)]
public sealed class EmoteSystem : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var pending = context.Commands is { } commands ? commands.Get<PlayerCommand<SendChat>>() : [];
        for (var index = 0; index < pending.Length; index++)
        {
            var command = pending[index];
            if (world.Entities.IsAlive(command.Actor)
                && world.Has<PlayerProfile>(command.Actor)
                && ChatSystem.TrySanitize(FixedString256.From(command.Command.Message), out var said)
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
