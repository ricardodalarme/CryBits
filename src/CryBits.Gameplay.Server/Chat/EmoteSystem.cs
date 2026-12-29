using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Conditions;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Social;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Chat;

/// <summary>
/// Makes the gestures players name in the chat or pick from the list, and ends a pose when they move,
/// attack, are hit, cast or die.
/// </summary>
[System(
    Name = "rpg.emotes",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(MovementState),
        typeof(VitalPools),
        typeof(Casting),
        typeof(AttackState),
        typeof(Position),
        typeof(PlayerProfile),
        typeof(Appearance),
        typeof(ProgressionState),
        typeof(InventoryState),
        typeof(EquipmentState),
        typeof(QuestLog),
        typeof(CutsceneWatch),
    ],
    Writes = [typeof(Emote)],
    RunsAfter = ["rpg.movement", "rpg.combat", "rpg.chat", "rpg.inventory", "rpg.equipment", "rpg.vitals_regen"],
    Cadence = 1
)]
public sealed class EmoteSystem : ISystem
{
    private readonly VariableStore? _variables;
    private readonly IPartyQuery? _parties;
    private readonly IGameDay? _day;

    /// <summary>Initializes the system.</summary>
    /// <param name="variables">The variables gesture conditions read, or <see langword="null"/>.</param>
    /// <param name="parties">The parties, or <see langword="null"/>.</param>
    /// <param name="day">The game day, or <see langword="null"/>.</param>
    public EmoteSystem(VariableStore? variables = null, IPartyQuery? parties = null, IGameDay? day = null)
    {
        _variables = variables;
        _parties = parties;
        _day = day;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        var world = context.World;
        var chat = context.Commands is { } commands ? commands.Get<PlayerCommand<SendChat>>() : [];
        for (var index = 0; index < chat.Length; index++)
        {
            var command = chat[index];
            if (
                world.Entities.IsAlive(command.Actor)
                && world.Has<PlayerProfile>(command.Actor)
                && ChatSystem.TrySanitize(FixedString256.From(command.Command.Message), out var said)
                && said.ToString() is { } line
                && !SlashLine.IsCommand(context.Content, line)
                && Emotes.Named(context.Content, world, command.Actor, line) is { } name
            )
            {
                var gesture = Emotes.Defined(context.Content, line[1..].Trim().ToLowerInvariant());
                Make(context, command.Actor, command.Sequence, gesture, name);
            }
        }

        var picked = context.Commands is { } buffer ? buffer.Get<PlayerCommand<UseEmote>>() : [];
        for (var index = 0; index < picked.Length; index++)
        {
            var command = picked[index];
            if (!world.Entities.IsAlive(command.Actor) || !world.Has<PlayerProfile>(command.Actor))
            {
                continue;
            }

            if (!context.Content.Definitions.Emotes.TryGet(command.Command.Emote, out var gesture))
            {
                Refuse(context, command.Actor, command.Sequence, CommandRejectionReason.UnknownTarget);
                continue;
            }

            Make(context, command.Actor, command.Sequence, gesture, FixedString32.From(gesture.Animation));
        }

        foreach (var handle in world.Query<Emote>())
        {
            var emote = world.Read<Emote>(handle);
            if (emote.Name.IsEmpty)
            {
                continue;
            }

            if (
                (world.Has<MovementState>(handle) && world.Read<MovementState>(handle).Moving)
                || (world.Has<VitalPools>(handle) && world.Read<VitalPools>(handle).IsDead)
                || (world.Has<Casting>(handle) && world.Read<Casting>(handle).IsCasting)
                || (
                    world.Has<AttackState>(handle)
                    && world.Read<AttackState>(handle) is var fight
                    && (fight.LastSwingTick >= emote.StartTick || fight.LastHitTick >= emote.StartTick)
                )
            )
            {
                using var write = world.Write<Emote>(handle);
                // The start tick stays, so ending a pose does not let the next gesture come sooner.
                write.Value = emote with { Name = default };
            }
        }
    }

    private void Make(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        EmoteDefinition? gesture,
        FixedString32 animation
    )
    {
        var world = context.World;
        if (!world.Has<Emote>(actor))
        {
            return;
        }

        var now = context.Tick.Tick.Value;
        var last = world.Read<Emote>(actor).StartTick;
        CommandRejectionReason? refusal =
            world.Has<VitalPools>(actor) && world.Read<VitalPools>(actor).IsDead ? CommandRejectionReason.InvalidState
            : world.Has<CutsceneWatch>(actor) && world.Read<CutsceneWatch>(actor).IsWatching
                ? CommandRejectionReason.Busy
            : FightRules.InCombat(world, context.Tick, actor) ? CommandRejectionReason.InCombat
            : world.Has<Casting>(actor) && world.Read<Casting>(actor).IsCasting ? CommandRejectionReason.AlreadyCasting
            : last != 0 && now - last < context.Tick.Rate.Hertz ? CommandRejectionReason.OnCooldown
            : gesture is not null && !Has(context, actor, gesture) ? CommandRejectionReason.GestureLocked
            : null;
        if (refusal is { } reason)
        {
            Refuse(context, actor, sequence, reason);
            return;
        }

        using (var write = world.Write<Emote>(actor))
        {
            write.Value = new Emote(animation, now);
        }

        if (gesture?.Visual is { } visual && world.Has<Position>(actor))
        {
            var position = world.Read<Position>(actor);
            context.Events?.Emit(new VisualCueEvent(actor, visual, position.Map, position.World, context.Tick.Tick));
        }
    }

    private bool Has(in SystemContext context, EntityHandle actor, EmoteDefinition gesture)
    {
        if (gesture.Conditions.IsDefaultOrEmpty)
        {
            return true;
        }

        var conditions = new ConditionContext(
            context.World,
            context.Content,
            actor,
            variables: _variables,
            parties: _parties,
            random: ConditionRandom.For(context, actor, 0),
            tick: context.Tick,
            day: _day
        );
        return ConditionEvaluator.EvaluateAll(in conditions, gesture.Conditions).Passed;
    }

    private static void Refuse(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
