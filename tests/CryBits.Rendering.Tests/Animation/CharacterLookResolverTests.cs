using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules;
using CryBits.Core.Collections;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Tests.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Tests.Animation;

/// <summary>GPU-free tests for composing looks, tints, direction order, equipment and animation frames.</summary>
public sealed class CharacterLookResolverTests
{
    private const int FrameSize = 16;
    private const int WorldUnitsPerPixel = 64;

    private static readonly AssetId BodySheet = new(Guid.Parse("00000000-0000-0000-0000-000000000101"));
    private static readonly AssetId HairSheet = new(Guid.Parse("00000000-0000-0000-0000-000000000102"));
    private static readonly AssetId WeaponSheet = new(Guid.Parse("00000000-0000-0000-0000-000000000103"));
    private static readonly AssetId FallbackSheet = new(Guid.Parse("00000000-0000-0000-0000-000000000104"));

    private static readonly ContentId<ClassDefinition> Class = new(Guid.Parse("00000000-0000-0000-0000-000000000201"));
    private static readonly ContentId<LookDefinition> Look = new(Guid.Parse("00000000-0000-0000-0000-000000000202"));
    private static readonly ContentId<ItemDefinition> Sword = new(Guid.Parse("00000000-0000-0000-0000-000000000203"));
    private static readonly ContentId<ItemDefinition> Helmet = new(Guid.Parse("00000000-0000-0000-0000-000000000204"));
    private static readonly ContentId<EquipmentSlotDefinition> RingSlot = new(
        Guid.Parse("00000000-0000-0000-0000-000000000205")
    );
    private static readonly ContentId<ItemDefinition> Ring = new(Guid.Parse("00000000-0000-0000-0000-000000000206"));

    private static readonly AssetCatalog Assets = new([
        Sheet(BodySheet, "body"),
        Sheet(HairSheet, "hair"),
        Sheet(WeaponSheet, "weapon"),
        Sheet(FallbackSheet, "fallback"),
        SceneFixture.Descriptor(SceneFixture.Tileset, 64, 32),
        SceneFixture.Descriptor(SceneFixture.Fringe, 64, 32),
    ]);

    private static readonly DefinitionSet Definitions = new DefinitionSet(
        new DefinitionCatalog<ClassDefinition>([
            new ClassDefinition
            {
                Id = Class,
                Name = new LocalizationKey("class.look.test"),
                Sprite = FallbackSheet,
                AllowedGenders = Gender.Unisex,
                BaseStats = StatBlock.Zero,
                BaseVitals = new Vitals(100, 0, 100, 0),
                StartMap = SceneFixture.MapId,
                StartPosition = TilePosition.Zero,
                StartDirection = Direction.Down,
                Looks =
                [
                    new LookDefinition
                    {
                        Id = Look,
                        Name = new LocalizationKey("look.test"),
                        Layers =
                        [
                            new LookLayer
                            {
                                Role = LookLayerRole.Body,
                                Sheet = BodySheet,
                                Order = 0,
                            },
                            new LookLayer
                            {
                                Role = LookLayerRole.Hair,
                                Sheet = HairSheet,
                                Order = 10,
                                Tint = new LookTint(255, 128, 0),
                                DirectionOrder = [-5, 10, 10, 10],
                            },
                            new LookLayer
                            {
                                Role = LookLayerRole.Clothes,
                                Sheet = WeaponSheet,
                                Order = 20,
                            },
                        ],
                    },
                ],
            },
        ]),
        new DefinitionCatalog<ItemDefinition>([
            new ItemDefinition
            {
                Id = Sword,
                Name = new LocalizationKey("item.sword.test"),
                Icon = WeaponSheet,
                Kind = ItemKind.Equipment,
                Stackable = false,
                MaxStack = 1,
                EquipSlot = EquipmentSlot.Weapon,
                Price = 1,
                Appearance = new ItemAppearance
                {
                    AddLayers =
                    [
                        new LookLayer
                        {
                            Role = LookLayerRole.Weapon,
                            Sheet = WeaponSheet,
                            Order = 30,
                            DirectionOrder = [-10, 30, 30, 30],
                        },
                    ],
                },
            },
            new ItemDefinition
            {
                Id = Helmet,
                Name = new LocalizationKey("item.helmet.test"),
                Icon = HairSheet,
                Kind = ItemKind.Equipment,
                Stackable = false,
                MaxStack = 1,
                EquipSlot = EquipmentSlot.Helmet,
                Price = 1,
                Appearance = new ItemAppearance { HideRoles = [LookLayerRole.Hair] },
            },
            new ItemDefinition
            {
                Id = Ring,
                Name = new LocalizationKey("item.ring.test"),
                Icon = WeaponSheet,
                Kind = ItemKind.Equipment,
                Stackable = false,
                MaxStack = 1,
                EquipSlotId = RingSlot,
                Price = 1,
                Appearance = new ItemAppearance
                {
                    AddLayers =
                    [
                        new LookLayer
                        {
                            Role = LookLayerRole.Extra,
                            Sheet = WeaponSheet,
                            Order = 40,
                        },
                    ],
                },
            },
        ]),
        new DefinitionCatalog<NpcDefinition>([]),
        new DefinitionCatalog<ShopDefinition>([]),
        new DefinitionCatalog<TilesetDefinition>([])
    ) with
    {
        EquipmentSlots = new DefinitionCatalog<EquipmentSlotDefinition>([
            new EquipmentSlotDefinition
            {
                Id = RingSlot,
                Key = "ring",
                Name = new LocalizationKey("slot.ring.test"),
                Copies = 2,
                LookRole = LookLayerRole.Accessory,
            },
        ]),
    };

    /// <summary>Layers follow their order and keep the authored tint and frame.</summary>
    [Fact]
    public void ResolveLayers_orders_by_order_applies_tint_and_animates_frames()
    {
        var entity = Player(Direction.Down, Look);

        var layers = CharacterLookResolver.ResolveLayers(
            entity,
            Assets,
            Definitions,
            cue: null,
            tick: 0,
            new WorldPosition(0, 0),
            WorldUnitsPerPixel
        );

        Assert.Equal(
            [LookLayerRole.Body, LookLayerRole.Hair, LookLayerRole.Clothes],
            layers.Select(layer => layer.Role)
        );
        Assert.Equal([BodySheet, HairSheet, WeaponSheet], layers.Select(layer => layer.Sheet));
        Assert.Equal(Rgba.White, layers[0].Tint);
        Assert.Equal(new Rgba(255, 128, 0, 255), layers[1].Tint);
        Assert.Equal(new RectF(0, 2 * FrameSize, FrameSize, FrameSize), layers[0].Source);

        var later = CharacterLookResolver.ResolveLayers(
            entity,
            Assets,
            Definitions,
            cue: null,
            tick: 4,
            new WorldPosition(0, 0),
            WorldUnitsPerPixel
        );

        Assert.Equal(new RectF(FrameSize, 2 * FrameSize, FrameSize, FrameSize), later[0].Source);
    }

    /// <summary>A per-direction order moves a layer behind or in front of the body.</summary>
    [Fact]
    public void ResolveLayers_uses_the_direction_order_for_the_facing()
    {
        var up = Player(Direction.Up, Look);
        var down = Player(Direction.Down, Look);

        var facingUp = Resolve(up);
        var facingDown = Resolve(down);

        Assert.Equal(
            [LookLayerRole.Hair, LookLayerRole.Body, LookLayerRole.Clothes],
            facingUp.Select(layer => layer.Role)
        );
        Assert.Equal(
            [LookLayerRole.Body, LookLayerRole.Hair, LookLayerRole.Clothes],
            facingDown.Select(layer => layer.Role)
        );
        Assert.Equal(-5, facingUp[0].Order);
        Assert.Equal(10, facingDown[1].Order);
    }

    /// <summary>A character shown alone wears its look and its equipment, framed on the body.</summary>
    [Fact]
    public void PortraitBuilder_draws_the_look_and_equipment_centred_on_the_body()
    {
        var bare = PortraitBuilder.Build(
            Assets,
            Definitions,
            Class.Value,
            Look.Value,
            [],
            artSize: 24,
            WorldUnitsPerPixel
        );
        var armed = PortraitBuilder.Build(
            Assets,
            Definitions,
            Class.Value,
            Look.Value,
            [Sword.Value],
            artSize: 24,
            WorldUnitsPerPixel
        );

        DrawSprite[] plain = [.. bare!.Value.DrawList.Commands.OfType<DrawSprite>()];
        DrawSprite[] worn = [.. armed!.Value.DrawList.Commands.OfType<DrawSprite>()];
        Assert.Equal(3, plain.Length);
        Assert.Equal(plain.Length + 1, worn.Length);
        var body = plain.Single(sprite => sprite.Asset == BodySheet);
        var camera = armed.Value.Camera;
        Assert.Equal(body.Destination.X + (body.Destination.Width / 2), camera.OriginX + (12 * WorldUnitsPerPixel));
        Assert.Null(
            PortraitBuilder.Build(Assets, Definitions, Guid.NewGuid(), Look.Value, [], artSize: 24, WorldUnitsPerPixel)
        );
    }

    /// <summary>Equipped items add their layers and hide the roles they cover.</summary>
    [Fact]
    public void ResolveLayers_applies_equipment_adds_and_hides()
    {
        var entity = Player(
            Direction.Down,
            Look,
            equipment: new InventoryView([
                new InventorySlotView(Sword, 1),
                InventorySlotView.Empty,
                new InventorySlotView(Helmet, 1),
            ])
        );

        var layers = Resolve(entity);

        Assert.Equal(
            [LookLayerRole.Body, LookLayerRole.Clothes, LookLayerRole.Weapon],
            layers.Select(layer => layer.Role)
        );
        Assert.DoesNotContain(layers, layer => layer.Role == LookLayerRole.Hair);
        Assert.Equal(30, layers[^1].Order);
    }

    /// <summary>A content slot gives its look role to an item layer that left the role as Extra.</summary>
    [Fact]
    public void ResolveLayers_uses_the_content_slot_look_role_for_an_extra_layer()
    {
        var slots = ImmutableArray.CreateBuilder<InventorySlotView>(7);
        for (var index = 0; index < 7; index++)
        {
            slots.Add(InventorySlotView.Empty);
        }

        slots[6] = new InventorySlotView(Ring, 1);
        var entity = Player(Direction.Down, Look, equipment: new InventoryView(slots.MoveToImmutable()));

        var layers = Resolve(entity);

        var ring = Assert.Single(layers, layer => layer.Order == 40);
        Assert.Equal(LookLayerRole.Accessory, ring.Role);
    }

    /// <summary>Without a resolvable look the fallback sprite is one body layer for players and NPCs.</summary>
    [Fact]
    public void ResolveLayers_falls_back_to_the_sprite_for_players_and_npcs()
    {
        var player = Player(Direction.Down, look: default);
        var npc = Spawn(EntityKind.Npc, Direction.Down, new AppearanceView(FallbackSheet, 0, 0, 0, 0), profile: null);

        var playerLayers = Resolve(player);
        var npcLayers = Resolve(npc);

        var playerLayer = Assert.Single(playerLayers);
        Assert.Equal(LookLayerRole.Body, playerLayer.Role);
        Assert.Equal(FallbackSheet, playerLayer.Sheet);
        var npcLayer = Assert.Single(npcLayers);
        Assert.Equal(FallbackSheet, npcLayer.Sheet);
    }

    /// <summary>The scene draw list emits one sprite per layer in the resolved order with its tint.</summary>
    [Fact]
    public void SceneBuilder_emits_a_draw_for_each_look_layer()
    {
        var entity = Player(Direction.Down, Look);
        var replica = new ReplicaWorld();
        Assert.True(
            replica
                .Apply(
                    new ReplicaSnapshot(
                        serverTick: 1,
                        snapshotSequence: 1,
                        baselineSequence: 0,
                        ackInputSequence: 0,
                        keyframe: true,
                        [
                            new ReplicaSpawn(
                                new WireEntityId(1),
                                new EntityKey(Guid.Parse("00000000-0000-0000-0000-000000000301")),
                                EntityKind.Player,
                                ReplicaSets
                                    .Of(
                                        new PositionView(
                                            default,
                                            new WorldPosition(2 * 1024, 2 * 1024),
                                            Direction.Down
                                        ),
                                        entity.Appearance,
                                        null
                                    )
                                    .With(
                                        new Gameplay.Shared.Characters.PlayerProfile(
                                            FixedString64.From("Aria"),
                                            Class,
                                            0
                                        )
                                    )
                            ),
                        ],
                        updates: [],
                        despawns: []
                    )
                )
                .Applied
        );

        var frame = new SceneBuilder(new MapSceneBuilder(Assets, 32), Assets, Definitions).Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(SceneFixture.MapId, new ChunkCoord(0, 0)),
                Revision = SceneFixture.RevisionA,
                Camera = new CameraView(0, 0, 1, 32, 800, 608),
                Replica = replica,
            }
        );

        var draws = frame
            .DrawList.Commands.OfType<DrawSprite>()
            .Where(sprite => sprite.Asset == BodySheet || sprite.Asset == HairSheet || sprite.Asset == WeaponSheet)
            .ToArray();

        Assert.Equal([BodySheet, HairSheet, WeaponSheet], draws.Select(draw => draw.Asset));
        Assert.Equal(Rgba.White, draws[0].Tint);
        Assert.Equal(new Rgba(255, 128, 0, 255), draws[1].Tint);
    }

    /// <summary>A held picture follows the body's hand and is flipped when the character faces left.</summary>
    [Theory]
    [InlineData(Direction.Right, false, 8 + 2)]
    [InlineData(Direction.Left, true, 8 + 2)]
    public void A_held_layer_follows_the_hand(Direction facing, bool mirrored, int handY)
    {
        var row = facing == Direction.Right ? 1 : 3;
        var body = Sheet(BodySheet, "body");
        var held = new AssetDescriptor(
            WeaponSheet,
            AssetKind.Texture,
            ContentHash.FromUtf8("sword"),
            6,
            4,
            0,
            0,
            0,
            [],
            null
        );
        var assets = new AssetCatalog([
            new AssetDescriptor(
                body.Id,
                body.Kind,
                body.ContentHash,
                body.Width,
                body.Height,
                body.PivotX,
                body.PivotY,
                0,
                body.Frames,
                new SpriteSheetDefinition(
                    body.SpriteSheet!.Directions,
                    body.SpriteSheet.Animations,
                    [new SheetAnchor(0, row * FrameSize, false, AnchorPoint.Hand, 12, handY)]
                )
            ),
            held,
        ]);
        var definitions = new DefinitionSet(
            new DefinitionCatalog<ClassDefinition>([]),
            new DefinitionCatalog<ItemDefinition>([
                Definitions.Items.Items.Single(item => item.Id == Sword) with
                {
                    Appearance = new ItemAppearance
                    {
                        AddLayers =
                        [
                            new LookLayer
                            {
                                Role = LookLayerRole.Weapon,
                                Sheet = WeaponSheet,
                                Order = 30,
                                HeldAt = AnchorPoint.Hand,
                            },
                        ],
                    },
                },
            ]),
            new DefinitionCatalog<NpcDefinition>([]),
            new DefinitionCatalog<ShopDefinition>([]),
            new DefinitionCatalog<TilesetDefinition>([])
        );
        var entity = Player(facing, look: default, new InventoryView([new InventorySlotView(Sword, 1)]));
        entity = Spawn(
            EntityKind.Player,
            facing,
            new AppearanceView(BodySheet, 0, 0, 0, 0),
            new ProfileView("Aria", Class),
            entity.Equipment
        );

        var layers = CharacterLookResolver.ResolveLayers(
            entity,
            assets,
            definitions,
            cue: null,
            tick: 0,
            new WorldPosition(0, 0),
            WorldUnitsPerPixel
        );

        var sword = layers.Single(layer => layer.Sheet == WeaponSheet);
        Assert.Equal(mirrored, sword.Mirrored);
        // The middle of the 6 x 4 picture is on the hand; the body's pivot is at 8, 10.
        Assert.Equal(
            new RectF(
                (12 - 8 - 3) * WorldUnitsPerPixel,
                (handY - 10 - 2) * WorldUnitsPerPixel,
                6 * WorldUnitsPerPixel,
                4 * WorldUnitsPerPixel
            ),
            sword.Destination
        );
    }

    /// <summary>A freshly imported 3x4 sheet has no sheet block, and held things still show on it.</summary>
    [Theory]
    [InlineData(Direction.Right, false, 12 - 8 - 3)]
    [InlineData(Direction.Left, true, 4 - 8 - 3)]
    public void A_held_layer_shows_on_a_sheet_that_was_never_cut(Direction facing, bool mirrored, int x)
    {
        var body = new AssetDescriptor(
            BodySheet,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8("body"),
            3 * FrameSize,
            4 * FrameSize,
            8,
            10,
            0,
            [],
            null
        );
        var assets = new AssetCatalog([
            body,
            new AssetDescriptor(WeaponSheet, AssetKind.Texture, ContentHash.FromUtf8("sword"), 6, 4, 0, 0, 0, [], null),
        ]);
        var sword = new LookLayer
        {
            Role = LookLayerRole.Weapon,
            Sheet = WeaponSheet,
            Order = 30,
            HeldAt = AnchorPoint.Hand,
        };
        var definitions = new DefinitionSet(
            new DefinitionCatalog<ClassDefinition>([]),
            new DefinitionCatalog<ItemDefinition>([
                Definitions.Items.Items.Single(item => item.Id == Sword) with
                {
                    Appearance = new ItemAppearance { AddLayers = [sword] },
                },
            ]),
            new DefinitionCatalog<NpcDefinition>([]),
            new DefinitionCatalog<ShopDefinition>([]),
            new DefinitionCatalog<TilesetDefinition>([])
        );
        var entity = Spawn(
            EntityKind.Player,
            facing,
            new AppearanceView(BodySheet, 0, 0, 0, 0),
            new ProfileView("Aria", Class),
            new InventoryView([new InventorySlotView(Sword, 1)])
        );

        var layers = CharacterLookResolver.ResolveLayers(
            entity,
            assets,
            definitions,
            cue: null,
            tick: 0,
            new WorldPosition(0, 0),
            WorldUnitsPerPixel
        );

        var held = layers.Single(layer => layer.Sheet == WeaponSheet);
        Assert.Equal(mirrored, held.Mirrored);
        Assert.Equal(
            new RectF(x * WorldUnitsPerPixel, -2 * WorldUnitsPerPixel, 6 * WorldUnitsPerPixel, 4 * WorldUnitsPerPixel),
            held.Destination
        );
    }

    /// <summary>A sheet without a "sit" animation shows a seated character lower, cut at the ground.</summary>
    [Fact]
    public void Sitting_on_a_sheet_without_the_pose_draws_the_character_lower()
    {
        var standing = Resolve(Player(Direction.Down, Look));
        var seated = Resolve(
            Spawn(
                EntityKind.Player,
                Direction.Down,
                new AppearanceView(FallbackSheet, 0, 0, 0, 0, Look),
                new ProfileView("Aria", Class),
                emote: new Emote(FixedString32.From("sit"), 1)
            )
        );

        var (stood, sat) = (standing[0].Destination, seated[0].Destination);
        Assert.True(sat.Y > stood.Y);
        Assert.Equal(stood.Y + stood.Height, sat.Y + sat.Height);
    }

    private static ResolvedLookLayer[] Resolve(ReplicaEntity entity) =>
        CharacterLookResolver.ResolveLayers(
            entity,
            Assets,
            Definitions,
            cue: null,
            tick: 0,
            new WorldPosition(0, 0),
            WorldUnitsPerPixel
        );

    private static ReplicaEntity Player(
        Direction facing,
        ContentId<LookDefinition> look,
        InventoryView? equipment = null
    ) =>
        Spawn(
            EntityKind.Player,
            facing,
            new AppearanceView(FallbackSheet, 0, 0, 0, 0, look),
            new ProfileView("Aria", Class),
            equipment
        );

    private static ReplicaEntity Spawn(
        EntityKind kind,
        Direction facing,
        AppearanceView appearance,
        ProfileView? profile,
        InventoryView? equipment = null,
        Emote? emote = null
    )
    {
        var replica = new ReplicaWorld();
        var result = replica.Apply(
            new ReplicaSnapshot(
                serverTick: 1,
                snapshotSequence: 1,
                baselineSequence: 0,
                ackInputSequence: 0,
                keyframe: true,
                [
                    new ReplicaSpawn(
                        new WireEntityId(1),
                        new EntityKey(Guid.Parse("00000000-0000-0000-0000-000000000302")),
                        kind,
                        ReplicaSets
                            .Of(new PositionView(default, new WorldPosition(0, 0), facing), appearance, null)
                            .With(
                                profile is { } named
                                    ? new CryBits.Gameplay.Shared.Characters.PlayerProfile(
                                        CryBits.Core.Collections.FixedString64.From(named.Name),
                                        named.Class,
                                        0
                                    )
                                    : null,
                                ReplicaSets.Worn(equipment),
                                emote
                            )
                    ),
                ],
                updates: [],
                despawns: []
            )
        );
        if (!result.Applied)
        {
            throw new InvalidOperationException("Fixture keyframe was rejected.");
        }

        return replica.Entities.Single();
    }

    private static AssetDescriptor Sheet(AssetId id, string name)
    {
        var frames = new List<AnimationFrame>(8);
        for (var direction = 0; direction < 4; direction++)
        {
            for (var frame = 0; frame < 2; frame++)
            {
                frames.Add(
                    new AnimationFrame(frame * FrameSize, direction * FrameSize, FrameSize, FrameSize, DurationTicks: 4)
                );
            }
        }

        var sheet = new SpriteSheetDefinition(
            SpriteSheetDirections.Four,
            [new SpriteSheetAnimation("idle", [0, 1, 2, 3, 4, 5, 6, 7], loop: true, frameTicks: 4)]
        );
        return new AssetDescriptor(
            id,
            AssetKind.SpriteSheet,
            ContentHash.FromUtf8(name),
            2 * FrameSize,
            4 * FrameSize,
            8,
            10,
            0,
            [.. frames],
            sheet
        );
    }
}
