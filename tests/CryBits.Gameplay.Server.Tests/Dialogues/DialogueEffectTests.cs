using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Localization;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Dialogues;

/// <summary>The effects of one choice happen together or not at all.</summary>
public sealed class DialogueEffectTests
{
    private static readonly DialogueChoice Gift = new()
    {
        Text = new LocalizationKey("dialogue.gift"),
        Conditions = [new VariableCondition("gift_taken", VariableScope.World, ComparisonOperator.Equal, 0)],
        Effects =
        [
            new GiveItemEffect(DialogueQuestTestKit.Blade, 1),
            new SetVariableEffect("gift_taken", VariableScope.World),
        ],
    };

    [Fact]
    public void A_choice_that_cannot_take_its_price_gives_nothing()
    {
        var trade = new DialogueChoice
        {
            Text = new LocalizationKey("dialogue.trade"),
            Effects =
            [
                new TakeItemEffect(DialogueQuestTestKit.Pelt, 5),
                new GiveItemEffect(DialogueQuestTestKit.Blade, 1),
            ],
        };
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent([trade]));
        var player = Talk(zone, 1);

        Choose(zone, player, sequence: 9);

        Assert.Equal(InventoryState.Empty, zone.World.Read<InventoryState>(player));
        Assert.Equal(9u, Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Sequence);
    }

    [Fact]
    public void A_lesson_in_a_spell_already_known_is_not_paid_for()
    {
        var lesson = new DialogueChoice
        {
            Text = new LocalizationKey("dialogue.lesson"),
            Effects = [new TakeItemEffect(DialogueQuestTestKit.Pelt, 5), new LearnSpellEffect("bolt")],
        };
        var bolt = new SpellDefinition
        {
            Id = new ContentId<SpellDefinition>(Guid.Parse("e2201000-0000-4000-8000-0000000000aa")),
            Name = new LocalizationKey("spell.bolt"),
            Key = "bolt",
        };
        var content = DialogueQuestTestKit.NewContent([lesson]);
        content = content.WithDefinitions(
            content.Definitions with
            {
                Spells = new DefinitionCatalog<SpellDefinition>([bolt]),
            }
        );
        var zone = new DialogueQuestZone(content);
        var paid = InventoryState.Empty.WithSlot(0, new ItemStack(DialogueQuestTestKit.Pelt, 5));
        var player = Talk(zone, 1, paid);
        Assert.True(Spellbook.Empty.TryLearn(bolt.Id, out var book));
        zone.World.Add(player, book);

        Choose(zone, player, sequence: 9);

        Assert.Equal(paid, zone.World.Read<InventoryState>(player));
        Assert.Equal(
            CommandRejectionReason.AlreadyKnown,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );
    }

    [Fact]
    public void A_lesson_in_a_recipe_teaches_once_and_is_paid_once()
    {
        var recipe = new RecipeDefinition
        {
            Id = new ContentId<RecipeDefinition>(Guid.Parse("e2801000-0000-4000-8000-0000000000aa")),
            Name = new LocalizationKey("recipe.blade"),
            MustBeLearned = true,
            Results = [new RecipeItem { Item = DialogueQuestTestKit.Blade }],
        };
        var lesson = new DialogueChoice
        {
            Text = new LocalizationKey("dialogue.lesson"),
            Effects = [new TakeItemEffect(DialogueQuestTestKit.Pelt, 2), new LearnRecipeEffect(recipe.Id)],
        };
        var content = DialogueQuestTestKit.NewContent([lesson]);
        content = content.WithDefinitions(
            content.Definitions with
            {
                Recipes = new DefinitionCatalog<RecipeDefinition>([recipe]),
            }
        );
        var zone = new DialogueQuestZone(content);
        var player = zone.AddPlayer(
            1,
            new TilePosition(1, 1),
            InventoryState.Empty.WithSlot(0, new ItemStack(DialogueQuestTestKit.Pelt, 5))
        );
        zone.World.Add(player, default(RecipeBook));
        var teacher = zone.AddNpc(2, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        zone.AddCommand(new PlayerCommand<Interact>(player, 1, new Interact(teacher)));
        zone.RunPhase(SystemPhase.Simulation, 1);

        Choose(zone, player, sequence: 9);
        Assert.True(zone.World.Read<RecipeBook>(player).Knows(recipe.Id));
        Assert.Equal(3, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);

        zone.AddCommand(new PlayerCommand<Interact>(player, 10, new Interact(teacher)));
        zone.RunPhase(SystemPhase.Simulation, 101);
        zone.AddCommand(
            new PlayerCommand<ChooseDialogue>(player, 11, new ChooseDialogue(DialogueQuestTestKit.GreetNode, 0))
        );
        zone.RunPhase(SystemPhase.Simulation, 102);
        Assert.Equal(
            CommandRejectionReason.AlreadyKnown,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );
        Assert.Equal(3, zone.World.Read<InventoryState>(player).GetSlot(0).Amount);
    }

    [Fact]
    public void A_gift_that_does_not_fit_stays_offered()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent([Gift]));
        var full = InventoryState.Empty;
        for (var slot = 0; slot < full.Slots.Length; slot++)
        {
            full = full.WithSlot(slot, new ItemStack(DialogueQuestTestKit.Filler, 1));
        }

        var player = Talk(zone, 1, full);

        Choose(zone, player, sequence: 9);

        Assert.Equal(0, zone.Variables.GetWorldNumber("gift_taken"));
        Assert.Equal(
            CommandRejectionReason.InventoryFull,
            Assert.Single(zone.Events<CommandRejectedEvent>().ToArray()).Reason
        );
    }

    [Fact]
    public void A_world_flag_reward_is_given_once_when_two_players_choose_in_one_tick()
    {
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent([Gift]));
        var first = Talk(zone, 1);
        var second = Talk(zone, 3);

        zone.AddCommand(
            new PlayerCommand<ChooseDialogue>(first, 1, new ChooseDialogue(DialogueQuestTestKit.GreetNode, 0))
        );
        zone.AddCommand(
            new PlayerCommand<ChooseDialogue>(second, 2, new ChooseDialogue(DialogueQuestTestKit.GreetNode, 0))
        );
        zone.RunPhase(SystemPhase.Simulation, 5);

        var given = new[] { first, second }.Count(player =>
            !zone.World.Read<InventoryState>(player).GetSlot(0).IsEmpty
        );
        Assert.Equal(1, given);
    }

    [Fact]
    public void A_chance_choice_is_offered_to_some_and_not_others_and_can_be_answered()
    {
        var lucky = new DialogueChoice
        {
            Text = new LocalizationKey("dialogue.lucky"),
            Conditions = [new ChanceCondition(49)],
            Effects = [new GiveItemEffect(DialogueQuestTestKit.Blade, 1)],
        };
        var zone = new DialogueQuestZone(DialogueQuestTestKit.NewContent([lucky]));
        var offered = 0;
        const int Players = 40;
        for (var index = 0; index < Players; index++)
        {
            var player = Talk(zone, (index * 2) + 1);
            var shown = Assert.Single(zone.Events<DialogueShownEvent>().ToArray());
            if (shown.Choices == 0)
            {
                continue;
            }

            offered++;
            Choose(zone, player, sequence: 1);
            Assert.False(zone.World.Read<InventoryState>(player).GetSlot(0).IsEmpty);
        }

        Assert.InRange(offered, 8, 32);
    }

    private static EntityHandle Talk(DialogueQuestZone zone, int key, InventoryState? inventory = null)
    {
        var player = zone.AddPlayer(key, new TilePosition(1, 1), inventory);
        var npc = zone.AddNpc(key + 1, new TilePosition(2, 1), DialogueQuestTestKit.Speaker);
        zone.AddCommand(new PlayerCommand<Interact>(player, 1, new Interact(npc)));
        zone.RunPhase(SystemPhase.Simulation, key);
        return player;
    }

    private static void Choose(DialogueQuestZone zone, EntityHandle player, uint sequence)
    {
        zone.AddCommand(
            new PlayerCommand<ChooseDialogue>(player, sequence, new ChooseDialogue(DialogueQuestTestKit.GreetNode, 0))
        );
        zone.RunPhase(SystemPhase.Simulation, 100);
    }
}
