using CryBits.Contracts.Common;
using CryBits.Contracts.Maps;
using CryBits.Contracts.Movement;
using CryBits.Simulation.Common;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Variables;

namespace CryBits.Simulation.Maps;

/// <summary>Writes and takes away the notes players keep on the map they stand on.</summary>
[System(
    Name = SystemNames.MapNotes,
    Phase = SystemPhase.Persistence,
    Reads = [typeof(Position)],
    Writes = [])]
[Handles(typeof(SetMapNote))]
public sealed class MapNoteSystem(VariableStore? variables = null) : ISystem
{
    /// <inheritdoc />
    public void Execute(in SystemContext context)
    {
        if (context.Commands is not { } commands)
        {
            return;
        }

        var world = context.World;
        foreach (ref readonly var sent in commands.Get<PlayerCommand<SetMapNote>>())
        {
            var map = new MapId(sent.Command.Map);
            if (variables is null
                || !world.Entities.IsAlive(sent.Actor)
                || !context.Content.Maps.TryGet(map, out _)
                || !world.Has<Position>(sent.Actor)
                || world.Read<Position>(sent.Actor).Map != map)
            {
                ModuleCommands.Reject(context, sent, CommandRejectionReason.InvalidState);
                continue;
            }

            var character = world.Entities.Key(sent.Actor);
            var at = new WorldPosition(sent.Command.X, sent.Command.Y);
            var done = sent.Command.Remove
                ? MapNotes.Remove(variables, character, map, at)
                : MapNotes.Add(variables, character, map, at, sent.Command.Text);
            if (!done)
            {
                ModuleCommands.Reject(context, sent, CommandRejectionReason.InvalidState);
            }
        }
    }
}
