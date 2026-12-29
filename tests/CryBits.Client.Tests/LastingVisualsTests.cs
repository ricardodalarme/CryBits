using CryBits.Client.Tests.Replication;
using CryBits.Client.World;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Rendering.Effects;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests;

/// <summary>Effects of things that last follow from what the server says is so now.</summary>
public sealed class LastingVisualsTests
{
    private static readonly EntityKey Caster = SnapshotFactory.NewKey(7);
    private static readonly ContentId<VisualEffectDefinition> Glow = new(
        Guid.Parse("7e000000-0000-4000-8000-000000000001")
    );
    private static readonly ContentId<SpellDefinition> Bolt = new(Guid.Parse("7e000000-0000-4000-8000-000000000002"));
    private static readonly ContentId<StatusDefinition> Burning = new(
        Guid.Parse("7e000000-0000-4000-8000-000000000003")
    );

    [Fact]
    public void Someone_who_arrives_during_a_status_or_a_cast_sees_it_and_it_ends_with_them()
    {
        var (visuals, stage) = Create();
        var world = World(
            (RpgShared.Model.Components.NumberOf<Gameplay.Shared.Statuses.ActiveStatuses>(), Statuses()),
            (RpgShared.Model.Components.NumberOf<Casting>(), Casting(Bolt, []))
        );

        Update(visuals, world, 0.016);
        Update(visuals, world, 0.016);

        Assert.Equal(2, stage.Count);
        Assert.Equal(2, visuals.Begun.Count);

        Update(visuals, new ReplicaWorld(), 0.016);
        stage.Advance(5, static _ => null);

        Assert.Equal(0, stage.Count);
    }

    [Fact]
    public void A_shot_keeps_its_trail_as_it_flies_and_is_drawn_a_little_ahead()
    {
        var (visuals, stage) = Create();

        Update(
            visuals,
            World((RpgShared.Model.Components.NumberOf<Casting>(), Casting(default, [(1000, 2000, 100, 0)]))),
            0.016
        );
        var first = Assert.Single(visuals.Shots);
        Update(
            visuals,
            World((RpgShared.Model.Components.NumberOf<Casting>(), Casting(default, [(1100, 2000, 100, 0)]))),
            0.016
        );
        var moved = Assert.Single(visuals.Shots);
        Update(
            visuals,
            World((RpgShared.Model.Components.NumberOf<Casting>(), Casting(default, [(1100, 2000, 100, 0)]))),
            1
        );
        var waiting = Assert.Single(visuals.Shots);

        Assert.Equal((first.Id, 1100), (moved.Id, moved.At.X));
        Assert.Equal(1300, waiting.At.X);
        Assert.Equal(1, stage.Count);
        Assert.Single(visuals.Begun);
    }

    private static (LastingVisuals Visuals, VisualStage Stage) Create()
    {
        var content = ClientContentFixture.StorySnapshot();
        content = content.WithDefinitions(
            content.Definitions with
            {
                VisualEffects = new DefinitionCatalog<VisualEffectDefinition>([
                    new VisualEffectDefinition
                    {
                        Id = Glow,
                        Name = default,
                        Particles = [new VisualEffectParticles { Count = 4, EmitMs = 400 }],
                    },
                ]),
                Spells = new DefinitionCatalog<SpellDefinition>([
                    new SpellDefinition
                    {
                        Id = Bolt,
                        Name = default,
                        Key = "bolt",
                        CastingVisual = Glow,
                        ProjectileVisual = Glow,
                    },
                ]),
                Statuses = new DefinitionCatalog<StatusDefinition>([
                    new StatusDefinition
                    {
                        Id = Burning,
                        Name = default,
                        Key = "burning",
                        Visual = Glow,
                    },
                ]),
            }
        );
        var stage = new VisualStage();
        return (new LastingVisuals(content, stage), stage);
    }

    private static void Update(LastingVisuals visuals, ReplicaWorld world, double seconds) =>
        visuals.Update(world.Entities, seconds, static _ =>
            VisualAnchors.Standing(new WorldPosition(5000, 5000), 1000)
        );

    private static ReplicaWorld World(params (ushort Id, byte[] Body)[] components)
    {
        var world = new ReplicaWorld();
        var sync = new Client.Replication.ReplicaSynchronizer(world, SnapshotFactory.Zone);
        var spawn = SnapshotFactory.Spawn(
            3,
            Caster,
            EntityKind.Player,
            SnapshotFactory.Set([
                (1, SnapshotFactory.Position(4, 4, 4608, 4608, Direction.Down)),
                (2, SnapshotFactory.Movement()),
                (
                    RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(100, 50, 100, 50)
                ),
                (3, SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 0, 0, 0, 0)),
                (99, [0x01, 0x02]),
                .. components,
            ])
        );
        Assert.True(
            sync.Apply(SnapshotFactory.Decode(SnapshotFactory.Encode(1, keyframe: true, spawns: [spawn]))).Applied
        );
        return world;
    }

    private static byte[] Statuses()
    {
        var statuses = Gameplay.Shared.Statuses.ActiveStatuses.Empty.WithSlot(
            0,
            new Gameplay.Shared.Statuses.StatusInstance(Burning, default, 0, 0, 0, 1)
        );
        return ComponentBytes.Of(in statuses).ToArray();
    }

    private static byte[] Casting(ContentId<SpellDefinition> preparing, (int X, int Y, int Vx, int Vy)[] shots)
    {
        var casting = Gameplay.Shared.Spells.Casting.Empty.Begin(preparing, default, 0, 0, 0, 0);
        for (var index = 0; index < shots.Length; index++)
        {
            var (x, y, vx, vy) = shots[index];
            casting = casting.WithProjectile(
                index,
                new Projectile(Bolt.Value, default, x, y, vx, vy, 0, 0, 0, default, default)
            );
        }

        return ComponentBytes.Of(in casting).ToArray();
    }
}
