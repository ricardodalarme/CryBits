using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Tests.Ai;
using CryBits.Gameplay.Server.Tests.Chat;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Social;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Gameplay.Server.Tests.Social;

/// <summary>Gestures and what players may see of each other.</summary>
public sealed class SocialTests
{
    private static readonly ContentId<EmoteDefinition> Wave = new(new Guid("e0000000-0000-4000-8000-000000000001"));
    private static readonly ContentId<EmoteDefinition> Secret = new(new Guid("e0000000-0000-4000-8000-000000000002"));
    private static readonly ContentId<VisualEffectDefinition> Balloon = new(
        new Guid("e0000000-0000-4000-8000-0000000000e1")
    );
    private static readonly ContentId<ItemDefinition> Sword = new(new Guid("e0000000-0000-4000-8000-0000000000f1"));

    private static ChatZone NewZone() =>
        new(
            null,
            null,
            emotes: true,
            AiTestKit
                .NewContent()
                .Definitions.With(
                    new DefinitionCatalog<EmoteDefinition>([
                        new EmoteDefinition
                        {
                            Id = Wave,
                            Name = new("wave"),
                            Command = "wave",
                            Visual = Balloon,
                        },
                        new EmoteDefinition
                        {
                            Id = Secret,
                            Name = new("secret"),
                            Command = "secret",
                            Visual = Balloon,
                            Conditions = [new LevelCondition(10)],
                        },
                    ])
                )
        );

    private static EntityHandle Player(ChatZone zone, int key, string name)
    {
        var player = zone.AddPlayer(key, name);
        zone.World.Add(player, new Appearance(CoreSystemTestKit.Asset, 0, 0, 0, 0));
        zone.World.Add(player, Emote.None);
        zone.World.Add(player, default(Casting));
        zone.World.Add(player, default(ProfileCard));
        zone.World.Add(player, default(CutsceneWatch));
        zone.World.Add(player, new ProgressionState() with { Level = 4 });
        zone.World.Add(player, InventoryState.Empty);
        zone.World.Add(player, EquipmentState.Empty.With(EquipmentSlot.Weapon, new ItemStack(Sword, 1)));
        return player;
    }

    private static void Use(ChatZone zone, EntityHandle player, ContentId<EmoteDefinition> emote) =>
        zone.Boundary.Commands.Add(new PlayerCommand<UseEmote>(player, 1, new UseEmote(emote)));

    private static CommandRejectionReason Refused(ChatZone zone) =>
        Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason;

    /// <summary>A typed or picked gesture shows its balloon and is not said.</summary>
    [Fact]
    public void Gestures_show_a_balloon_and_are_not_said()
    {
        var zone = NewZone();
        var alice = Player(zone, 1, "Alice");
        var bruna = Player(zone, 2, "Bruna");

        zone.Send(alice, 1, ChatChannel.Local, "/wave");
        Use(zone, bruna, Wave);
        zone.Run(100);

        Assert.Empty(zone.Events<ChatMessageEvent>().ToArray());
        Assert.Equal([alice, bruna], zone.Events<VisualCueEvent>().ToArray().Select(static cue => cue.Entity));
    }

    /// <summary>Fighting, hurrying and not having earned a gesture each say why.</summary>
    [Fact]
    public void A_gesture_is_refused_with_its_reason()
    {
        var zone = NewZone();
        var player = Player(zone, 1, "Alice");

        Use(zone, player, Secret);
        zone.Run(100);
        Assert.Equal(CommandRejectionReason.GestureLocked, Refused(zone));

        Use(zone, player, Wave);
        zone.Run(101);
        Use(zone, player, Wave);
        zone.Run(102);
        Assert.Equal(CommandRejectionReason.OnCooldown, Refused(zone));

        zone.World.Add(player, new AttackState(default, 0, 0, FightUntilTick: 500));
        Use(zone, player, Wave);
        zone.Run(200);
        Assert.Equal(CommandRejectionReason.InCombat, Refused(zone));
        Assert.Empty(zone.Events<VisualCueEvent>().ToArray());
    }

    /// <summary>Another player sees only what is open; the words about oneself are kept and saved.</summary>
    [Fact]
    public void Looking_at_a_player_shows_only_what_is_open()
    {
        var zone = NewZone();
        var alice = Player(zone, 1, "Alice");
        var bruna = Player(zone, 2, "Bruna");

        zone.Boundary.Commands.Add(new PlayerCommand<InspectPlayer>(alice, 1, new InspectPlayer(bruna)));
        zone.Run(100);
        var seen = Assert.Single(zone.Events<PlayerInspectedEvent>().ToArray());
        Assert.Equal((alice, "Bruna", 4, true), (seen.Viewer, seen.Name.ToString(), seen.Level, seen.ShowsEquipment));
        Assert.Equal(Sword, seen.Items[(int)EquipmentSlot.Weapon]);

        zone.Boundary.Commands.Add(
            new PlayerCommand<SetProfile>(bruna, 2, new SetProfile("  I  like fires ", true, true))
        );
        zone.Run(101);
        zone.Boundary.Commands.Add(new PlayerCommand<InspectPlayer>(alice, 3, new InspectPlayer(bruna)));
        zone.Run(102);
        seen = Assert.Single(zone.Events<PlayerInspectedEvent>().ToArray());
        Assert.Equal(("I like fires", 0, false), (seen.About.ToString(), seen.Level, seen.ShowsEquipment));
        Assert.True(seen.Items[(int)EquipmentSlot.Weapon].IsEmpty);

        var card = zone.World.Read<ProfileCard>(bruna);
        var scope = new SaveScope(zone.Content, default);
        Assert.Equal(card, ProfileCard.Load(ProfileCard.Save(card, scope), default, scope));
    }

    /// <summary>Words longer than the card holds are refused and nothing changes.</summary>
    [Fact]
    public void Words_that_are_too_long_are_refused()
    {
        var zone = NewZone();
        var player = Player(zone, 1, "Alice");

        zone.Boundary.Commands.Add(
            new PlayerCommand<SetProfile>(
                player,
                1,
                new SetProfile(new string('a', ProfileCard.MaxAbout + 1), false, false)
            )
        );
        zone.Run(100);

        Assert.Equal(CommandRejectionReason.InvalidMessage, Refused(zone));
        Assert.True(zone.World.Read<ProfileCard>(player).About.IsEmpty);
    }

    /// <summary>Characters that need more room than the card has are refused, and hidden ones are dropped.</summary>
    [Fact]
    public void Words_are_kept_whole_or_refused_and_hidden_characters_are_dropped()
    {
        var zone = NewZone();
        var player = Player(zone, 1, "Alice");

        zone.Boundary.Commands.Add(
            new PlayerCommand<SetProfile>(player, 1, new SetProfile(new string('\u706B', 110), false, false))
        );
        zone.Run(100);
        Assert.Equal(CommandRejectionReason.InvalidMessage, Refused(zone));

        zone.Boundary.Commands.Add(
            new PlayerCommand<SetProfile>(player, 2, new SetProfile("fi\u202Ere\u200Bs", false, false))
        );
        zone.Run(101);
        Assert.Equal("fires", zone.World.Read<ProfileCard>(player).About.ToString());
    }

    /// <summary>Nobody gestures during a cutscene, and ending a pose does not shorten the wait.</summary>
    [Fact]
    public void A_cutscene_and_an_ended_pose_still_refuse_a_gesture()
    {
        var zone = NewZone();
        var player = Player(zone, 1, "Alice");

        using (var watch = zone.World.Write<CutsceneWatch>(player))
        {
            watch.Value = new CutsceneWatch(
                new(new Guid("e0000000-0000-4000-8000-0000000000c1")),
                default,
                default,
                default
            );
        }

        Use(zone, player, Wave);
        zone.Run(100);
        Assert.Equal(CommandRejectionReason.Busy, Refused(zone));

        using (var watch = zone.World.Write<CutsceneWatch>(player))
        {
            watch.Value = default;
        }

        using (var write = zone.World.Write<Emote>(player))
        {
            write.Value = new Emote(default, 100);
        }

        Use(zone, player, Wave);
        zone.Run(101);
        Assert.Equal(CommandRejectionReason.OnCooldown, Refused(zone));
    }
}
