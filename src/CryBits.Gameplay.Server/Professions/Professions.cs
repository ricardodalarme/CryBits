using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Professions;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Professions;

/// <summary>What making and gathering ask of a character's professions.</summary>
internal static class ProfessionPractice
{
    /// <summary>Whether the character is good enough. Something with no profession asks nothing.</summary>
    public static bool Reaches(
        World world,
        ContentSnapshot content,
        EntityHandle actor,
        ContentId<ProfessionDefinition>? profession,
        int needed
    ) =>
        profession is not { } id
        || needed <= 1
        || (
            content.Definitions.Professions.TryGet(id, out var definition)
            && world.Has<ProfessionBook>(actor)
            && ProfessionRules.Level(definition, world.Read<ProfessionBook>(actor).Experience(id)) >= needed
        );

    /// <summary>Gives the experience of one thing done, and tells of a new level.</summary>
    public static void Practise(
        in SystemContext context,
        EntityHandle actor,
        ContentId<ProfessionDefinition>? profession,
        int needed,
        int experience
    )
    {
        var world = context.World;
        if (
            profession is not { } id
            || experience <= 0
            || !context.Content.Definitions.Professions.TryGet(id, out var definition)
            || !world.Has<ProfessionBook>(actor)
        )
        {
            return;
        }

        var book = world.Read<ProfessionBook>(actor);
        var had = book.Experience(id);
        var before = ProfessionRules.Level(definition, had);
        var gained = ProfessionRules.Gain(experience, before, needed);
        if (gained == 0)
        {
            return;
        }

        // Past the highest level there is nothing left to gain.
        var total = Math.Min(had + gained, ProfessionRules.ExperienceFor(definition, definition.MaxLevel));
        if (total <= had)
        {
            return;
        }

        using (var write = world.Write<ProfessionBook>(actor))
        {
            write.Value = book.With(id, total);
        }

        var level = ProfessionRules.Level(definition, total);
        if (level > before)
        {
            context.Events?.Emit(new ProfessionLevelEvent(actor, id, level, context.Tick.Tick));
        }
    }
}

/// <summary>The server part of this feature's wire: who is told what happened.</summary>
public sealed class ProfessionServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server.SendEvent(
            static (in ProfessionLevelEvent f, IEventViewer viewer) =>
                f.Entity == viewer.Player && viewer.Sees(f.Entity)
        );
    }
}
