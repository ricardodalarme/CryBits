using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Events;
using CryBits.Gameplay.Server.Places;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Tests.Dialogues;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Server.Vitals;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Places;

public sealed class PlaceRegistryTests
{
    private static readonly ContentId<EventDefinition> WaitScene = new(
        Guid.Parse("f1000000-0000-4000-8000-0000000000a1")
    );
    private static readonly Guid WaitPlacement = Guid.Parse("f2000000-0000-4000-8000-0000000000a1");

    [Fact]
    public void A_custom_waiting_event_command_saves_its_state_and_resumes_in_a_new_event_system()
    {
        var seenStates = new List<string>();
        var model = new GameBuilder()
            .Add<RpgShared>()
            .Add<WaitModule>()
            .AddServer<RpgServer>()
            .AddServer(new WaitServer(seenStates))
            .Build();

        var baseContent = DialogueQuestTestKit.NewContent();
        var map = baseContent.Maps.Items.Single(one => one.Definition.Id == CoreSystemTestKit.Map);
        var content = new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            baseContent.Definitions with
            {
                Events = new DefinitionCatalog<EventDefinition>([
                    new EventDefinition
                    {
                        Id = WaitScene,
                        Name = new("event.wait"),
                        Pages = [new EventPage { HoldsPlayer = true, Commands = [new TwoTickWaitCommand("ready")] }],
                    },
                ]),
            },
            new MapCatalog([
                new MapContent(
                    map.Definition with
                    {
                        Events = [new EventPlacement(WaitPlacement, WaitScene, new TilePosition(3, 3))],
                    },
                    map.Chunks
                ),
            ]),
            baseContent.Assets,
            baseContent.Rules,
            LocalizationSet.Empty
        );

        var variables = new VariableStore();
        var eventState = new EventStateStore();
        var world = RpgWorld.Create();
        var spatial = new ZoneSpatialIndex();
        var boundary = new BuffersPhaseBoundary(world);
        var random = new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone);
        var services = new ZoneServiceProvider(
            new Server.Trade.TradeRegistry(
                Server.Trade.TradeRules.Default,
                CoreSystemTestKit.Zone,
                new RecordingTradeJournal()
            ),
            new Server.Party.PartyRegistry(Server.Party.PartyRules.Default),
            new RecordingSaveSink(),
            variables: variables,
            characterStates: [variables, eventState]
        );

        // First EventSystem starts the command and waits with saved state.
        var first = model.Server().CreateSystems(world, services, boundary);
        var player = AddPlayer(world, spatial, content, 1, new TilePosition(3, 4));
        TurnUp(world, player);
        boundary.Commands.Add(new PlayerCommand<UseEvent>(player, 1, new UseEvent(0)));
        var tick1 = Context(world, content, spatial, random, boundary, 1);
        first.ExecutePhase(SystemPhase.Simulation, in tick1);
        boundary.Commands.Clear();

        Assert.Equal([""], seenStates);
        var saved = eventState.GetText(world.Entities.Key(player).Value, "run");
        Assert.Contains("ready", saved, StringComparison.Ordinal);
        Assert.True(world.Read<EventViews>(player).Prompt.IsOpen);

        // A fresh EventSystem (simulating a restart) resumes with the saved state and finishes.
        var second = model.Server().CreateSystems(world, services, boundary);
        var tick2 = Context(world, content, spatial, random, boundary, 2);
        second.ExecutePhase(SystemPhase.Simulation, in tick2);
        boundary.Commands.Clear();
        var tick3 = Context(world, content, spatial, random, boundary, 3);
        second.ExecutePhase(SystemPhase.Simulation, in tick3);
        boundary.Commands.Clear();

        Assert.Equal(["", "ready"], seenStates);
        Assert.False(world.Read<EventViews>(player).Prompt.IsOpen);
        Assert.Equal(string.Empty, eventState.GetText(world.Entities.Key(player).Value, "run"));
    }

    [Fact]
    public void A_custom_place_registered_with_add_place_protects_the_player_while_open()
    {
        var model = new GameBuilder()
            .Add<RpgShared>()
            .Add<LockerModule>()
            .AddServer<RpgServer>()
            .AddServer<LockerServer>()
            .Build();

        var services = new ZoneServiceProvider(
            new Server.Trade.TradeRegistry(
                Server.Trade.TradeRules.Default,
                CoreSystemTestKit.Zone,
                new RecordingTradeJournal()
            ),
            new Server.Party.PartyRegistry(Server.Party.PartyRules.Default),
            new RecordingSaveSink()
        );
        var places = model.Server().ResolvePlaces(services);
        var content = CoreSystemTestKit.NewContent(
            GameRules.Default with
            {
                FairPlay = new FairPlayRules { PlayersCanFight = true, ProtectionSeconds = 0 },
            }
        );
        var world = RpgWorld.Create();
        world.Components.Register<LockerSession>(model.Components.NumberOf<LockerSession>());

        var alice = AddPlayer(world, null, content, 1, new TilePosition(2, 2));
        var bruna = AddPlayer(world, null, content, 2, new TilePosition(2, 3));
        world.Add(bruna, new LockerSession(IsOpen: true));

        var tick = new TickContext(
            new Tick(1000),
            new TickRate(30),
            CoreSystemTestKit.Revision,
            CoreSystemTestKit.WorldSeed
        );
        Assert.True(places.HasOpenPlace(world, bruna));
        Assert.False(FightRules.MayHurt(content, world, tick, alice, bruna, null, out var reason, places));
        Assert.Equal(CommandRejectionReason.TargetProtected, reason);

        var context = new SystemContext(
            world,
            content,
            tick,
            new ZoneSpatialIndex(),
            new ZoneRandomStreams(CoreSystemTestKit.WorldSeed, CoreSystemTestKit.Zone),
            null,
            null,
            null
        );
        places.CloseAll(in context, bruna);

        Assert.False(places.HasOpenPlace(world, bruna));
        Assert.True(FightRules.MayHurt(content, world, tick, alice, bruna, null, out _, places));
    }

    private static SystemContext Context(
        World world,
        ContentSnapshot content,
        ZoneSpatialIndex spatial,
        ZoneRandomStreams random,
        BuffersPhaseBoundary boundary,
        long tick
    ) =>
        new(
            world,
            content,
            new TickContext(new Tick(tick), new TickRate(30), CoreSystemTestKit.Revision, CoreSystemTestKit.WorldSeed),
            spatial,
            random,
            boundary.Commands,
            boundary.Events,
            boundary.Structural
        );

    private static EntityHandle AddPlayer(
        World world,
        ZoneSpatialIndex? spatial,
        ContentSnapshot content,
        int key,
        TilePosition tile
    )
    {
        var handle = world.Create(CoreSystemTestKit.Key(key));
        var position = new Position(CoreSystemTestKit.Map, tile.ToWorldCenter(), Direction.Down);
        world.Add(handle, position);
        world.Add(handle, CoreSystemTestKit.IdleMovement(content.Rules.Movement.WalkUnitsPerTick));
        world.Add(handle, new Shared.Vitals.VitalPools(100, 50, 100, 50));
        world.Add(
            handle,
            new Shared.Characters.PlayerProfile(
                Core.Collections.FixedString64.From("Hero"),
                CoreSystemTestKit.ClassId,
                0
            )
        );
        world.Add(handle, new Shared.Progression.ProgressionState(0, 1, 0, 0, 0, 0, 0, 0));
        world.Add(handle, Shared.Inventory.InventoryState.Empty);
        world.Add(handle, Shared.Equipment.EquipmentState.Empty);
        world.Add(handle, default(Shared.Quests.QuestLog));
        world.Add(handle, default(EventViews));
        world.Add(handle, default(Shared.Cutscenes.CutsceneWatch));
        world.Add(handle, default(Shared.Spawning.HiddenNpcs));
        world.Add(handle, default(Shared.Characters.NameStyle));
        world.Add(handle, default(Shared.Characters.TextValues));
        world.Add(handle, new Shared.Combat.AttackState(EntityHandle.None, 0, content.Rules.Combat.AttackCycleTicks));
        world.Add(handle, new Shared.Ai.Aggro(EntityHandle.None, 0, 0));
        spatial?.Add(handle, position, collidable: false);
        return handle;
    }

    private static void TurnUp(World world, EntityHandle player)
    {
        using var write = world.Write<Position>(player);
        write.Value = write.Value with { Facing = Direction.Up };
    }

    private sealed record TwoTickWaitCommand(string Token) : EventCommand;

    private sealed class WaitModule : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddEventCommand<TwoTickWaitCommand>("test.two_tick_wait");
    }

    private sealed class WaitServer(List<string> seenStates) : IServerModule
    {
        public void Configure(ServerBuilder server) =>
            server.AddEventCommandHandler(new TwoTickWaitHandler(seenStates));
    }

    private sealed class TwoTickWaitHandler(List<string> seenStates) : IEventCommandHandler<TwoTickWaitCommand>
    {
        public EventCommandResult Run(in EventCommandContext context, TwoTickWaitCommand command)
        {
            seenStates.Add(context.State);
            return context.State.Length == 0
                ? EventCommandResult.Wait(command.Token, hold: context.HoldsPlayer, shown: true)
                : EventCommandResult.Next;
        }
    }

    [Component("test.locker")]
    private readonly record struct LockerSession(bool IsOpen);

    private sealed class LockerModule : IGameModule
    {
        public void Configure(GameBuilder game) => game.AddComponent<LockerSession>();
    }

    private sealed class LockerServer : IServerModule
    {
        public void Configure(ServerBuilder server) => server.AddPlace(new LockerPlaceHandler());
    }

    private sealed class LockerPlaceHandler : IPlaceHandler
    {
        public string Name => "locker";

        public Type SessionComponent => typeof(LockerSession);

        public bool IsOpen(World world, EntityHandle actor) =>
            world.Has<LockerSession>(actor) && world.Read<LockerSession>(actor).IsOpen;

        public bool TryOpenFromNpc(
            in SystemContext context,
            EntityHandle actor,
            EntityHandle npc,
            NpcDefinition speaker,
            out CommandRejectionReason refusal
        )
        {
            refusal = CommandRejectionReason.InvalidState;
            return false;
        }

        public bool TryOpen(
            in SystemContext context,
            EntityHandle actor,
            Guid targetId,
            EntityHandle source,
            out CommandRejectionReason refusal
        )
        {
            refusal = CommandRejectionReason.InvalidState;
            return false;
        }

        public void Close(in SystemContext context, EntityHandle actor)
        {
            using var write = context.World.Write<LockerSession>(actor);
            write.Value = new LockerSession(IsOpen: false);
        }
    }
}
