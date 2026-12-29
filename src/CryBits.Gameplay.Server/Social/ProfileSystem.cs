using System.Text;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Chat;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Social;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Social;

/// <summary>Keeps what players say about themselves and answers who looks at whom.</summary>
[System(
    Name = "rpg.profiles",
    Phase = SystemPhase.Simulation,
    Reads = [
        typeof(PlayerProfile),
        typeof(Position),
        typeof(ProgressionState),
        typeof(EquipmentState),
        typeof(NameStyle),
    ],
    Writes = [typeof(ProfileCard)],
    RunsAfter = ["rpg.movement", "rpg.equipment", "rpg.emotes"],
    Cadence = 1
)]
public sealed class ProfileSystem : ISystem
{
    /// <summary>How far one player can look at another, in tiles.</summary>
    public const int InspectTiles = 16;

    private readonly IChatModerationQuery? _moderation;

    /// <summary>Initializes the system.</summary>
    /// <param name="moderation">The mute and ban seam, or <see langword="null"/> when none is attached.</param>
    public ProfileSystem(IChatModerationQuery? moderation = null)
    {
        _moderation = moderation;
    }

    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Commands is not { } commands)
        {
            return;
        }

        var world = context.World;
        var changes = commands.Get<PlayerCommand<SetProfile>>();
        for (var index = 0; index < changes.Length; index++)
        {
            var command = changes[index];
            if (world.Entities.IsAlive(command.Actor) && world.Has<ProfileCard>(command.Actor))
            {
                Set(context, command);
            }
        }

        var looks = commands.Get<PlayerCommand<InspectPlayer>>();
        for (var index = 0; index < looks.Length; index++)
        {
            var command = looks[index];
            if (world.Entities.IsAlive(command.Actor) && world.Has<Position>(command.Actor))
            {
                Inspect(context, command);
            }
        }
    }

    private void Set(in SystemContext context, in PlayerCommand<SetProfile> command)
    {
        var world = context.World;
        var change = command.Command;
        var current = world.Read<ProfileCard>(command.Actor);
        // Words that do not fit are refused, never cut short: 120 characters can need more bytes than the card holds.
        var raw = string.Concat((change.About ?? string.Empty).Where(static c => !IsHidden(c)));
        var about = ChatSystem.TrySanitize(FixedString256.From(raw), out var said)
            ? said.ToString() ?? string.Empty
            : string.Empty;
        if (Encoding.UTF8.GetByteCount(raw) > FixedString256.Capacity || about.Length > ProfileCard.MaxAbout)
        {
            Refuse(context, command.Actor, command.Sequence, CommandRejectionReason.InvalidMessage);
            return;
        }

        var words = FixedString256.From(about);
        if (
            words != current.About
            && _moderation is not null
            && _moderation.IsSilenced(world.Entities.Key(command.Actor))
        )
        {
            Refuse(context, command.Actor, command.Sequence, CommandRejectionReason.Muted);
            return;
        }

        using var write = world.Write<ProfileCard>(command.Actor);
        write.Value = new ProfileCard(words, change.HideLevel, change.HideEquipment);
    }

    // Characters nobody sees that reorder or pad the words around them.
    private static bool IsHidden(char c) =>
        c is '\u200B' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\uFEFF';

    private static void Inspect(in SystemContext context, in PlayerCommand<InspectPlayer> command)
    {
        var world = context.World;
        var viewer = command.Actor;
        var target = command.Command.Target;
        if (
            !world.Entities.IsAlive(target)
            || !world.Has<PlayerProfile>(target)
            || !world.Has<Position>(target)
            || !world.Has<ProfileCard>(target)
            || NpcSight.Apart(world, viewer, target)
        )
        {
            Refuse(context, viewer, command.Sequence, CommandRejectionReason.UnknownTarget);
            return;
        }

        var from = world.Read<Position>(viewer);
        var to = world.Read<Position>(target);
        long x = from.World.X - to.World.X;
        long y = from.World.Y - to.World.Y;
        const long Range = InspectTiles * (long)WorldUnits.PerTile;
        if (from.Map != to.Map || (x * x) + (y * y) > Range * Range)
        {
            Refuse(context, viewer, command.Sequence, CommandRejectionReason.OutOfRangeTarget);
            return;
        }

        var card = world.Read<ProfileCard>(target);
        var own = viewer == target;
        var profile = world.Read<PlayerProfile>(target);
        var level =
            (own || !card.HideLevel) && world.Has<ProgressionState>(target)
                ? world.Read<ProgressionState>(target).Level
                : 0;
        var shows = (own || !card.HideEquipment) && world.Has<EquipmentState>(target);
        var items = default(InspectedItems);
        if (shows)
        {
            var worn = world.Read<EquipmentState>(target);
            for (var slot = 0; slot < EquipmentState.Capacity; slot++)
            {
                items[slot] = worn.Get(slot).Item;
            }
        }

        var title = world.Has<NameStyle>(target) ? world.Read<NameStyle>(target).Title : default;
        context.Events?.Emit(
            new PlayerInspectedEvent(
                viewer,
                profile.Name,
                profile.Class,
                title,
                level,
                shows,
                items,
                card.About,
                context.Tick.Tick
            )
        );
    }

    private static void Refuse(
        in SystemContext context,
        EntityHandle actor,
        uint sequence,
        CommandRejectionReason reason
    ) => context.Events?.Emit(new CommandRejectedEvent(actor, sequence, reason, context.Tick.Tick));
}
