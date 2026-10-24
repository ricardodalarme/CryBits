using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Server.Ticking;
using CryBits.Simulation.Contracts.Components;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Ticking;

internal readonly record struct TickProbe(int Value);

[System(Phase = SystemPhase.Simulation)]
internal sealed class CountingSystem : ISystem
{
    public int Executions { get; private set; }

    public int SeenCommands { get; private set; }

    public void Execute(in SystemContext context)
    {
        Executions++;
        SeenCommands += context.Commands?.Get<TickProbe>().Length ?? 0;
    }
}

[System(Phase = SystemPhase.Simulation)]
internal sealed class ThrowingSystem : ISystem
{
    public int Executions { get; private set; }

    public void Execute(in SystemContext context)
    {
        Executions++;
        throw new InvalidOperationException("The test system failed on purpose.");
    }
}

[System(Phase = SystemPhase.Simulation, Writes = [typeof(Position)])]
internal sealed class MovingSystem : ISystem
{
    public void Execute(in SystemContext context)
    {
        foreach (var handle in context.World.Query<Position>())
        {
            using var writer = context.World.Write<Position>(handle);
            var current = writer.Value;
            writer.Value = current with { World = new WorldPosition(current.World.X + 1, current.World.Y) };
        }
    }
}

internal static class TickTestKit
{
    public static readonly Guid ZoneA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid ZoneB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public static readonly ContentRevision Revision =
        new(Guid.Parse("33333333-3333-3333-3333-333333333333"));

    public static ContentSnapshot NewContent() => new(
        Revision,
        ContentSchemaVersion.Current,
        DefinitionSet.Empty,
        MapCatalog.Empty,
        AssetCatalog.Empty,
        GameRules.Default,
        LocalizationSet.Empty);

    public static ZoneState NewZone(Guid zoneId, ulong worldSeed = 0)
    {
        var zone = new ZoneState(new ZoneId(zoneId), NewContent(), worldSeed);
        zone.World.Components.Register<Position>(ComponentId.Position);
        return zone;
    }

    public static EntityKey Key(int value) => new(new Guid((uint)value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));

    public static EntityHandle AddPlayer(ZoneState zone, int keyValue)
    {
        var handle = zone.World.Create(Key(keyValue));
        zone.World.Add(handle, new Position(new MapId(ZoneA), new TilePosition(1, 1), new WorldPosition(100, 100), Direction.Down));
        return handle;
    }

    public static ZoneTickPlan NewPlan(params ISystem[] systems) =>
        ZoneTickPlan.Create(
            NewZone(ZoneA),
            systems.Length == 0
                ? Array.Empty<SystemDescriptor>()
                : Array.ConvertAll(systems, SystemDescriptor.FromInstance));
}
