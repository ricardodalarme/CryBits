using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Shared.Areas;
using CryBits.Simulation.Modules;

namespace CryBits.Gameplay.Server.Areas;

/// <summary>
/// The server part of the area wire: who learns that an area appeared or applied its effects. Only an
/// observer whose alias table holds the area entity is told, so a future hidden trap stays out of the
/// enemy clients' stream as soon as its entity is kept out of their interest set.
/// </summary>
public sealed class AreasServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .AddVisibilityRule(new TrapVisibility())
            .AddSystem(services => new AreaSystem(
                ZoneServiceLookup.Require<PartyRegistry>(services),
                server.Registry<PlaceRegistrations>().Resolve(services)
            ))
            .View(ShowFriends)
            .SendEvent<AreaSpawnedEvent, AreaSpawnedEvent>(ShowSpawn)
            .SendEvent<AreaEffectEvent, AreaEffectEvent>(ShowEffect);
    }

    private static AreaFriends? ShowFriends(in ViewContext context)
    {
        if (!context.Zone.World.Components.TryGet<AreaFriends>(out var column) || !column.Has(context.Entity))
        {
            return null;
        }

        var friends = column.Read(context.Entity);
        return friends.Count == 0 && !friends.HasChanged ? null : friends;
    }

    private static bool ShowSpawn(in AreaSpawnedEvent fact, IEventViewer viewer, out AreaSpawnedEvent shown)
    {
        shown = fact with { Source = viewer.Sees(fact.Source) ? fact.Source : EntityHandle.None };
        return viewer.Sees(fact.Area);
    }

    private static bool ShowEffect(in AreaEffectEvent fact, IEventViewer viewer, out AreaEffectEvent shown)
    {
        shown = fact with
        {
            Source = viewer.Sees(fact.Source) ? fact.Source : EntityHandle.None,
            Target = viewer.Sees(fact.Target) ? fact.Target : EntityHandle.None,
        };
        return viewer.Sees(fact.Area);
    }
}
