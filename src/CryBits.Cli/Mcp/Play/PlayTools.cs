using System.ComponentModel;
using System.Globalization;
using CryBits.Client.Bank;
using CryBits.Client.Chat;
using CryBits.Client.Combat;
using CryBits.Client.Commands;
using CryBits.Client.Crafting;
using CryBits.Client.Dialogues;
using CryBits.Client.Inventory;
using CryBits.Client.Items;
using CryBits.Client.Party;
using CryBits.Client.Progression;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Shops;
using CryBits.Client.Spells;
using CryBits.Client.Trade;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Networking.Messages;
using CryBits.Rendering.Views;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace CryBits.Cli.Mcp.Play;

/// <summary>The play tools. Their names are a public interface (ADR-084).</summary>
[McpServerToolType]
public sealed class PlayTools(PlaySession game)
{
    private static readonly string[] Names = ["Alice", "Bruna", "Carla", "Dario"];

    [
        McpServerTool(Name = "start_game"),
        Description(
            "Build the sample game, start a real development server with an empty database, join players, and optionally pause it. Replaces a running game. Takes up to a minute after code changes."
        )
    ]
    public Task<string> StartGame(
        [Description("How many players to join, 0 to 4")] int players = 2,
        [Description("Deterministic world seed, 0 or above")] long seed = 1,
        [Description("Pause the tick loop after the players join")] bool paused = false,
        [Description(
            "A module of the sample to build and add, a folder of samples/StarterGame/modules such as MiningModule"
        )]
            string module = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            if (seed < 0)
            {
                throw new InvalidOperationException("The seed must be zero or above.");
            }

            await game.StartAsync((ulong)seed, cancellationToken, module).ConfigureAwait(false);
            var joined = new List<string>();
            foreach (var name in Names.Take(Math.Clamp(players, 0, Names.Length)))
            {
                var player = await game.JoinAsync(name, register: true, cancellationToken).ConfigureAwait(false);
                joined.Add(game.With(() => game.Status(player)));
            }

            var pauseLine = paused
                ? "\n" + await game.PauseAsync(cancellationToken).ConfigureAwait(false)
                : string.Empty;
            return $"server on 127.0.0.1:{game.Server.Port} seed {game.Seed}{pauseLine}\n{string.Join('\n', joined)}";
        });

    /// <summary>Pauses the development tick loop.</summary>
    /// <returns>The server's pause confirmation.</returns>
    [
        McpServerTool(Name = "pause"),
        Description(
            "Pause the development server tick loop. Development servers only; a normal server refuses pause and step."
        )
    ]
    public Task<string> Pause(CancellationToken cancellationToken = default) =>
        Run(async () => await game.PauseAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Resumes the development tick loop.</summary>
    /// <returns>The server's resume confirmation.</returns>
    [McpServerTool(Name = "resume"), Description("Resume the paused development server tick loop.")]
    public Task<string> Resume(CancellationToken cancellationToken = default) =>
        Run(async () => await game.ResumeAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>Runs a number of ticks on the development server.</summary>
    /// <param name="ticks">The positive number of ticks to run.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The last tick that completed.</returns>
    [
        McpServerTool(Name = "step_ticks"),
        Description(
            "Run exactly this many ticks on the development server, pausing first if needed. A normal server refuses pause and step."
        )
    ]
    public Task<string> StepTicks(
        [Description("How many ticks to run, 1 or more")] int ticks = 1,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            if (ticks <= 0)
            {
                throw new InvalidOperationException("The number of ticks must be one or more.");
            }

            var tick = await game.StepTicksAsync(ticks, cancellationToken).ConfigureAwait(false);
            return FormattableString.Invariant($"stepped {ticks} tick(s), now at tick {tick}");
        });

    /// <summary>Alias of <see cref="StepTicks"/>.</summary>
    /// <param name="ticks">The positive number of ticks to run.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The last tick that completed.</returns>
    [
        McpServerTool(Name = "step"),
        Description("Alias of step_ticks: run exactly this many ticks on the development server.")
    ]
    public Task<string> Step(
        [Description("How many ticks to run, 1 or more")] int ticks = 1,
        CancellationToken cancellationToken = default
    ) => StepTicks(ticks, cancellationToken);

    /// <summary>Sets the deterministic world seed of the development game.</summary>
    /// <param name="seed">The deterministic world seed, zero or above.</param>
    /// <param name="cancellationToken">Cancels the restart.</param>
    /// <returns>The restart summary.</returns>
    [
        McpServerTool(Name = "set_seed"),
        Description(
            "Set the deterministic world seed. Restarts the development server with it and rejoins the players. A normal server refuses development controls."
        )
    ]
    public Task<string> SetSeed(
        [Description("Deterministic world seed, 0 or above")] long seed,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            if (seed < 0)
            {
                throw new InvalidOperationException("The seed must be zero or above.");
            }

            return await game.SetSeedAsync((ulong)seed, cancellationToken).ConfigureAwait(false);
        });

    /// <summary>Alias of <see cref="SetSeed"/>.</summary>
    /// <param name="seed">The deterministic world seed, zero or above.</param>
    /// <param name="cancellationToken">Cancels the restart.</param>
    /// <returns>The restart summary.</returns>
    [
        McpServerTool(Name = "seed"),
        Description("Alias of set_seed: set the deterministic world seed and restart the development server.")
    ]
    public Task<string> Seed(
        [Description("Deterministic world seed, 0 or above")] long seed,
        CancellationToken cancellationToken = default
    ) => SetSeed(seed, cancellationToken);

    [McpServerTool(Name = "add_player"), Description("Create an account and character and join the running game.")]
    public Task<string> AddPlayer(
        [Description("Character name, letters only, at least 3")] string name,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var player = await game.JoinAsync(name, register: true, cancellationToken).ConfigureAwait(false);
            return game.With(() => game.Observe(player));
        });

    [
        McpServerTool(Name = "observe"),
        Description(
            "What one player sees: own state, inventory, dialogue, shop, quests, nearby characters and items, new messages."
        )
    ]
    public Task<string> Observe(string player) =>
        Run(() =>
        {
            var who = game.Find(player);
            return Task.FromResult(game.With(() => game.Observe(who)));
        });

    /// <summary>Reports the accepted quests with objectives and progress.</summary>
    /// <param name="player">The character name.</param>
    /// <returns>The quest log text.</returns>
    [
        McpServerTool(Name = "quests"),
        Description("The player's accepted quests with active, ready and done state, objectives and kills.")
    ]
    public Task<string> Quests(string player) =>
        Run(() =>
        {
            var who = game.Find(player);
            return Task.FromResult(game.With(() => game.QuestLog(who)));
        });

    [
        McpServerTool(Name = "move"),
        Description("Walk to a tile (x and y) or next to a target (#id or part of its name). Walks around walls.")
    ]
    public Task<string> Move(
        string player,
        int? x = null,
        int? y = null,
        string? target = null,
        bool run = false,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            Func<WorldPosition> goal;
            var reach = Walking.OnSpot;
            if (target is not null)
            {
                var entity = await LookUpTargetAsync(who, target, kind: null, cancellationToken).ConfigureAwait(false);
                reach = entity.Kind == EntityKind.GroundItem ? Walking.OnSpot : Walking.Beside;
                goal = Follow(who, entity);
            }
            else
            {
                var tile = new TilePosition(
                    x ?? throw new InvalidOperationException("Give x and y, or a target."),
                    y ?? throw new InvalidOperationException("Give x and y, or a target.")
                );
                goal = () => tile.ToWorldCenter();
            }

            var ended = await Walking.ToAsync(game, who, goal, reach, run, 30, cancellationToken).ConfigureAwait(false);
            return game.With(() => $"{ended}\n{game.Status(who)}\n{PlaySession.News(who)}");
        });

    [McpServerTool(Name = "say"), Description("Say something to nearby players.")]
    public Task<string> Say(string player, string text, CancellationToken cancellationToken = default) =>
        Act(
            player,
            who => new ChatSender(who.Session.Commands).SendChatAsync(text, cancellationToken),
            cancellationToken,
            waitForEvent: true
        );

    /// <summary>Walks to an NPC and starts a conversation with it.</summary>
    /// <param name="player">The character name.</param>
    /// <param name="target">An entity id or part of the NPC name.</param>
    /// <param name="cancellationToken">Cancels the walk or the command.</param>
    /// <returns>The dialogue or shop the client shows.</returns>
    [
        McpServerTool(Name = "talk"),
        Description(
            "Walk next to an NPC (#id or part of its name) and talk to it. Returns the shown speaker, text, offered choices and any open shop, bank or crafting place."
        )
    ]
    public Task<string> Talk(
        string player,
        [Description("#id or part of an NPC name")] string target,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var walked = "arrived";
            var answered = false;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var npc = await LookUpTargetAsync(who, target, EntityKind.Npc, cancellationToken).ConfigureAwait(false);
                walked = await Walking
                    .ToAsync(game, who, Follow(who, npc), Walking.Beside, run: false, 30, cancellationToken)
                    .ConfigureAwait(false);
                if (walked != "arrived")
                {
                    break;
                }

                await Walking.FaceAsync(game, who, Follow(who, npc), cancellationToken).ConfigureAwait(false);
                var before = game.With(() => who.InteractionChanges);
                var rejections = game.With(() => who.Rejections);
                await game.SendAsync(() =>
                        new InteractionSender(who.Session.Commands).InteractAsync(npc.Key, cancellationToken)
                    )
                    .ConfigureAwait(false);
                answered = await PlaySession
                    .UntilAsync(
                        () => game.With(() => who.InteractionChanges > before || who.Rejections > rejections),
                        3,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                if (answered && game.With(() => who.Rejections == rejections))
                {
                    break;
                }

                // The NPC may have stepped away between the walk and the interaction tick; walk to it again.
            }

            if (walked != "arrived")
            {
                return game.With(() =>
                    $"{walked}, could not reach {target}\n{game.Status(who)}\n{game.Dialogue(who)}\n{PlaySession.News(who)}"
                );
            }

            return game.With(() =>
            {
                var shown =
                    answered
                    && (
                        who.Screens.State<DialogueState>().IsOpen
                        || who.Screens.Get<ShopWindow>().Shop is not null
                        || who.Screens.State<BankState>().Current is not null
                        || who.Screens.State<CraftingState>().Current is not null
                    );
                var lead = shown ? $"arrived, talked to {target}" : $"{walked}, but {target} did not answer";
                return $"{lead}\n{game.Dialogue(who)}\n{game.Status(who)}\n{PlaySession.News(who)}";
            });
        });

    /// <summary>Walks to a map event and uses it.</summary>
    /// <param name="player">The character name.</param>
    /// <param name="target">The <c>#index</c> from observe, or part of the event name.</param>
    /// <param name="cancellationToken">Cancels the walk or the command.</param>
    /// <returns>What the event shows, the player's state and messages.</returns>
    [
        McpServerTool(Name = "use_event"),
        Description(
            "Walk next to a map event (#index from observe, or part of its name) and press the talk key on it. Returns what it says or asks; answer with choose."
        )
    ]
    public Task<string> UseEvent(
        string player,
        [Description("#index from observe, or part of the event name")] string target,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            (int Index, TilePosition Tile) found = game.With(() =>
            {
                var views = who.Self?.Events ?? EventViewsView.Empty;
                if (game.Content.Maps.TryGet(views.Map, out var map))
                {
                    foreach (var seen in views.Seen)
                    {
                        var placement = map.Definition.Events[seen.Placement];
                        if (
                            (target == FormattableString.Invariant($"#{seen.Placement}"))
                            || (
                                game.Content.Definitions.Events.TryGet(placement.Event, out var definition)
                                && game.EventName(definition).Contains(target, StringComparison.OrdinalIgnoreCase)
                            )
                        )
                        {
                            return (seen.Placement, placement.Position);
                        }
                    }
                }

                throw new InvalidOperationException($"{who.Name} sees no event '{target}'.");
            });

            var walked = await Walking
                .ToAsync(game, who, () => found.Tile.ToWorldCenter(), Walking.Beside, run: false, 30, cancellationToken)
                .ConfigureAwait(false);
            await Walking
                .FaceAsync(game, who, () => found.Tile.ToWorldCenter(), cancellationToken)
                .ConfigureAwait(false);
            var rejections = game.With(() => who.Rejections);
            await game.SendAsync(() =>
                    new DialogueSender(who.Session.Commands).UseEventAsync(found.Index, cancellationToken)
                )
                .ConfigureAwait(false);
            await PlaySession
                .UntilAsync(
                    () => game.With(() => who.Screens.State<DialogueState>().IsOpen || who.Rejections > rejections),
                    1.5,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() => $"{walked}\n{game.Dialogue(who)}\n{game.Status(who)}\n{PlaySession.News(who)}");
        });

    /// <summary>Answers or leaves the open dialogue.</summary>
    /// <param name="player">The character name.</param>
    /// <param name="choice">The offered position or definition choice index.</param>
    /// <param name="ordinal">Whether <paramref name="choice"/> is a 1-based offered position.</param>
    /// <param name="leave">Whether to close the conversation instead of choosing.</param>
    /// <param name="cancellationToken">Cancels the send or the wait.</param>
    /// <returns>The new dialogue state, quests and messages.</returns>
    [
        McpServerTool(Name = "choose"),
        Description(
            "Answer the open dialogue: 1-based position from talk when ordinal is true (default), or the definition choice index when false. Set leave to close it. Returns the new dialogue state, quests and messages."
        )
    ]
    public Task<string> Choose(
        string player,
        [Description(
            "The answer to pick: 1-based offered position by default, or the definition choice index with ordinal=false"
        )]
            int choice = 1,
        [Description(
            "Pick by the 1-based position in the offered list (default); false picks by definition choice index"
        )]
            bool ordinal = true,
        [Description("Close the conversation instead of picking a choice")] bool leave = false,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            if (game.With(() => who.Screens.State<DialogueState>().ShowsEvent))
            {
                var shown = game.With(() => game.Dialogue(who));
                game.With(() =>
                {
                    var window = who.Screens.State<DialogueState>();
                    if (leave || window.Choices.All(static option => option.Locked))
                    {
                        window.Confirm();
                    }
                    else if (ordinal)
                    {
                        window.ChooseOrdinal(choice - 1);
                    }
                    else
                    {
                        window.Choose(choice);
                    }

                    return 0;
                });
                await PlaySession
                    .UntilAsync(() => game.With(() => game.Dialogue(who) != shown), 2, cancellationToken)
                    .ConfigureAwait(false);
                return game.With(() => $"{game.Dialogue(who)}\n{game.Status(who)}\n{PlaySession.News(who)}");
            }

            var picked = game.With<(int Node, int Choice)?>(() =>
            {
                if (!who.Screens.State<DialogueState>().IsOpen)
                {
                    throw new InvalidOperationException($"{who.Name} has no open dialogue to answer. Use talk first.");
                }

                if (who.Screens.State<DialogueState>().SingleLine)
                {
                    if (!leave)
                    {
                        throw new InvalidOperationException(
                            $"{who.Name} has a single-line message with no choices. Use leave to close it."
                        );
                    }

                    who.Screens.State<DialogueState>().Cancel();
                    return null;
                }

                if (leave)
                {
                    return (who.DialogueNode, ChooseDialogue.Leave);
                }

                var choices = who.Screens.State<DialogueState>().Choices;
                if (choices.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"{who.Name} has no choices in this dialogue. Use leave to close it."
                    );
                }

                if (ordinal)
                {
                    if (choice < 1 || choice > choices.Count)
                    {
                        throw new InvalidOperationException(
                            $"{who.Name} has no choice {choice}. Choices: {DescribeChoices(choices)}."
                        );
                    }

                    return (who.DialogueNode, choices[choice - 1].Choice);
                }

                foreach (var option in choices)
                {
                    if (option.Choice == choice)
                    {
                        return (who.DialogueNode, choice);
                    }
                }

                throw new InvalidOperationException(
                    $"{who.Name} has no choice index {choice}. Choices: {DescribeChoices(choices)}."
                );
            });

            if (picked is not { } send)
            {
                return game.With(() =>
                    $"dialogue: (closed)\nquests:\n{game.Quests(who)}\n{game.Status(who)}\n{PlaySession.News(who)}"
                );
            }

            var before = game.With(() => who.InteractionChanges);
            var rejections = game.With(() => who.Rejections);
            await game.SendAsync(() =>
                    new DialogueSender(who.Session.Commands).ChooseDialogueAsync(
                        send.Node,
                        send.Choice,
                        cancellationToken
                    )
                )
                .ConfigureAwait(false);
            await PlaySession
                .UntilAsync(
                    () => game.With(() => who.InteractionChanges > before || who.Rejections > rejections),
                    3,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() =>
                $"{game.Dialogue(who)}\nquests:\n{game.Quests(who)}\n{game.Status(who)}\n{PlaySession.News(who)}"
            );
        });

    [
        McpServerTool(Name = "attack"),
        Description("Walk next to a target and attack it until it dies, you die or the swings run out.")
    ]
    public Task<string> Attack(
        string player,
        [Description("#id or part of a name")] string target,
        int swings = 30,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var enemy = await LookUpTargetAsync(who, target, kind: null, cancellationToken).ConfigureAwait(false);
            var done = 0;
            var ended = "ran out of swings";
            var deaths = game.With(() => who.Deaths);
            var cooldownTicks = game.With(() => game.Snapshot.Rules.Combat.AttackCycleTicks);
            var swingDelay = Math.Max(50, (cooldownTicks * 1000 / TickRate.DefaultHertz) + 80);
            while (done < swings)
            {
                if (game.With(() => who.Deaths != deaths || who.Self is not { } self || self.Vitals.Hp <= 0))
                {
                    ended = "you died";
                    break;
                }

                var current = game.With(() => who.World.TryGet(enemy.Key, out var live) ? live : null);
                if (current is null || current.Vitals.Hp <= 0)
                {
                    ended = "target is dead or gone";
                    break;
                }

                enemy = current;
                var walked = await Walking
                    .ToAsync(game, who, Follow(who, enemy), Walking.Beside, run: false, 10, cancellationToken)
                    .ConfigureAwait(false);
                if (walked != "arrived")
                {
                    ended = walked;
                    break;
                }

                if (game.With(() => who.Deaths != deaths))
                {
                    ended = "you died";
                    break;
                }

                await game.SendAsync(() =>
                        new CombatSender(who.Session.Commands).AttackAsync(enemy.Key, cancellationToken)
                    )
                    .ConfigureAwait(false);
                done++;
                await Task.Delay(swingDelay, cancellationToken).ConfigureAwait(false);
            }

            if (game.With(() => who.Deaths != deaths))
            {
                ended = "you died";
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            return game.With(() => $"{done} swings, {ended}\n{game.Status(who)}\n{PlaySession.News(who)}");
        });

    [
        McpServerTool(Name = "pick_up"),
        Description("Walk to an item on the ground and pick it up. Without a target, the nearest item.")
    ]
    public Task<string> PickUp(string player, string target = "", CancellationToken cancellationToken = default) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var item = await LookUpTargetAsync(who, target, EntityKind.GroundItem, cancellationToken)
                .ConfigureAwait(false);
            var walked = await Walking
                .ToAsync(game, who, Follow(who, item), Walking.OnSpot, run: false, 20, cancellationToken)
                .ConfigureAwait(false);
            await game.SendAsync(() =>
                    new InventorySender(who.Session.Commands).PickUpAsync(item.Key, cancellationToken)
                )
                .ConfigureAwait(false);
            var gone = await PlaySession
                .UntilAsync(() => game.With(() => !who.World.TryGet(item.Key, out _)), 2, cancellationToken)
                .ConfigureAwait(false);
            return game.With(() => $"{walked}, {(gone ? "picked up" : "the item is still there")}\n{Inventory(who)}");
        });

    [
        McpServerTool(Name = "drop_item"),
        Description("Drop items from the inventory onto the ground. Default amount is 1.")
    ]
    public Task<string> DropItem(
        string player,
        string item,
        int amount = 1,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var slot = game.With(() => game.Slot(who, item));
            var before = game.With(() =>
                who.Self?.Inventory is { } inventory && slot < inventory.Slots.Length ? inventory[slot].Amount : 0
            );
            await game.SendAsync(() =>
                    new InventorySender(who.Session.Commands).DropItemAsync(slot, amount, cancellationToken)
                )
                .ConfigureAwait(false);
            var changed = await PlaySession
                .UntilAsync(
                    () =>
                        game.With(() =>
                            who.Self?.Inventory is not { } inventory
                            || slot >= inventory.Slots.Length
                            || inventory[slot].Amount < before
                        ),
                    2,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() =>
                $"{(changed ? "dropped" : "the inventory did not change:")} {amount} {item}\n{Inventory(who)}\n{PlaySession.News(who)}"
            );
        });

    [McpServerTool(Name = "drop"), Description("Alias of drop_item: drop items from the inventory onto the ground.")]
    public Task<string> Drop(
        string player,
        string item,
        int amount = 1,
        CancellationToken cancellationToken = default
    ) => DropItem(player, item, amount, cancellationToken);

    [
        McpServerTool(Name = "buy"),
        Description(
            "Buy an item from the shop that sells it. When no shop is open, walks to the trader, talks and chooses the trade answer first."
        )
    ]
    public Task<string> Buy(
        string player,
        string item,
        int amount = 1,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var wanted = game.With(() => game.Item(item));
            var shop = game.With(() => game.ShopSelling(wanted));
            RequireOffer(shop, wanted, selling: false, item);
            await EnsureShopOpenAsync(who, shop, cancellationToken).ConfigureAwait(false);
            return await Act(
                    player,
                    w => new ShopSender(w.Session.Commands).BuyAsync(shop.Id, wanted.Id, amount, cancellationToken),
                    cancellationToken,
                    waitForEvent: true
                )
                .ConfigureAwait(false);
        });

    [
        McpServerTool(Name = "sell"),
        Description(
            "Sell an item from the inventory to a shop. When no shop is open, walks to the trader, talks and chooses the trade answer first."
        )
    ]
    public Task<string> Sell(
        string player,
        string item,
        int amount = 1,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var wanted = game.With(() => game.Item(item));
            var shop = game.With(() => game.ShopSelling(wanted));
            RequireOffer(shop, wanted, selling: true, item);
            await EnsureShopOpenAsync(who, shop, cancellationToken).ConfigureAwait(false);
            return await Act(
                    player,
                    w =>
                        new InventorySender(w.Session.Commands).SellAsync(
                            shop.Id,
                            wanted.Id,
                            amount,
                            cancellationToken
                        ),
                    cancellationToken,
                    waitForEvent: true
                )
                .ConfigureAwait(false);
        });

    [
        McpServerTool(Name = "bank_deposit"),
        Description(
            "Put an inventory item, or money (item \"money\"), into the part of the open bank being looked at (see bank_do). Talk to a banker first. amount 0 means all."
        )
    ]
    public Task<string> BankDeposit(
        string player,
        string item,
        int amount = 0,
        CancellationToken cancellationToken = default
    ) =>
        item.Equals("money", StringComparison.OrdinalIgnoreCase)
            ? Act(
                player,
                who =>
                    who.Session.Commands.SendModuleCommandAsync(
                        new MoveBankMoney(
                            game.OpenBank(who).Place,
                            amount > 0 ? amount : game.Money(who),
                            Withdraw: false
                        ),
                        cancellationToken
                    ),
                cancellationToken
            )
            : Act(
                player,
                who =>
                {
                    var slot = game.Slot(who, item);
                    var all = who.Self!.Inventory![slot].Amount;
                    return who.Session.Commands.SendModuleCommandAsync(
                        new MoveBankItem(
                            BankPlace.Bag,
                            slot,
                            game.OpenBank(who).Place,
                            MoveBankItem.AnySlot,
                            amount > 0 ? amount : all,
                            0
                        ),
                        cancellationToken
                    );
                },
                cancellationToken
            );

    [
        McpServerTool(Name = "bank_withdraw"),
        Description(
            "Take an item, or money (item \"money\"), out of the open bank. observe lists what it holds. amount 0 means all."
        )
    ]
    public Task<string> BankWithdraw(
        string player,
        string item,
        int amount = 0,
        CancellationToken cancellationToken = default
    ) =>
        item.Equals("money", StringComparison.OrdinalIgnoreCase)
            ? Act(
                player,
                who =>
                    who.Session.Commands.SendModuleCommandAsync(
                        new MoveBankMoney(
                            game.OpenBank(who).Place,
                            amount > 0 ? amount : game.OpenBank(who).Money,
                            Withdraw: true
                        ),
                        cancellationToken
                    ),
                cancellationToken
            )
            : Act(
                player,
                who =>
                {
                    var stack = game.Banked(who, item);
                    return who.Session.Commands.SendModuleCommandAsync(
                        new MoveBankItem(
                            game.OpenBank(who).Place,
                            stack.Slot,
                            BankPlace.Bag,
                            MoveBankItem.AnySlot,
                            amount > 0 ? amount : stack.Amount,
                            0
                        ),
                        cancellationToken
                    );
                },
                cancellationToken
            );

    [
        McpServerTool(Name = "bank_do"),
        Description(
            "Other things in the open bank. action: mine or account (which part to look at), sort or buy_tab. tab counts from 0."
        )
    ]
    public Task<string> BankDo(
        string player,
        string action,
        int tab = 0,
        CancellationToken cancellationToken = default
    ) =>
        Act(
            player,
            who =>
                action switch
                {
                    "mine" => who.Session.Commands.SendModuleCommandAsync(
                        new ViewBank(BankPlace.Personal),
                        cancellationToken
                    ),
                    "account" => who.Session.Commands.SendModuleCommandAsync(
                        new ViewBank(BankPlace.Shared),
                        cancellationToken
                    ),
                    "sort" => who.Session.Commands.SendModuleCommandAsync(
                        new SortBank(game.OpenBank(who).Place, tab),
                        cancellationToken
                    ),
                    "buy_tab" => who.Session.Commands.SendModuleCommandAsync(
                        new BuyBankTab(game.OpenBank(who).Place),
                        cancellationToken
                    ),
                    _ => throw new InvalidOperationException("action must be mine, account, sort or buy_tab."),
                },
            cancellationToken
        );

    [
        McpServerTool(Name = "craft"),
        Description(
            "Make a recipe, or several one after another. Talk to the anvil or other crafting place first for its recipes; those that need none work anywhere; one that must be learned exists only once the player learned it. observe shows what is being made. Moving or being hit stops it."
        )
    ]
    public Task<string> Craft(
        string player,
        [Description("Part of the recipe's name, or 'stop' to stop making")] string recipe,
        [Description("How many to make")] int count = 1,
        CancellationToken cancellationToken = default
    ) =>
        Act(
            player,
            who =>
                recipe.Equals("stop", StringComparison.OrdinalIgnoreCase)
                    ? who.Session.Commands.SendModuleCommandAsync(new StopCrafting(), cancellationToken)
                    : who.Session.Commands.SendModuleCommandAsync(
                        new CraftRecipe(game.Recipe(who, recipe).Id, count),
                        cancellationToken
                    ),
            cancellationToken
        );

    [McpServerTool(Name = "use_item"), Description("Use an inventory item, such as a potion.")]
    public Task<string> UseItem(string player, string item, CancellationToken cancellationToken = default) =>
        Act(
            player,
            who => new InventorySender(who.Session.Commands).UseItemAsync(game.Slot(who, item), cancellationToken),
            cancellationToken
        );

    [
        McpServerTool(Name = "cast"),
        Description(
            "Cast a known spell, at a target (#id or part of a name) or with none. observe lists the spells and their cooldowns."
        )
    ]
    public Task<string> Cast(
        string player,
        string spell,
        string target = "",
        CancellationToken cancellationToken = default
    ) =>
        Run(() =>
        {
            var who = game.Find(player);
            var wanted = game.With(() => game.Spell(who, spell));
            var at = game.With(() => target.Length == 0 ? EntityKey.Empty : game.Target(who, target).Key);
            return Act(
                player,
                w => new SpellSender(w.Session.Commands).CastSpellAsync(wanted, at, cancellationToken),
                cancellationToken
            );
        });

    [McpServerTool(Name = "equip"), Description("Equip an inventory item.")]
    public Task<string> Equip(string player, string item, CancellationToken cancellationToken = default) =>
        Act(
            player,
            who => new ItemSender(who.Session.Commands).EquipAsync(game.Slot(who, item), cancellationToken),
            cancellationToken
        );

    [
        McpServerTool(Name = "allocate_stat"),
        Description("Spend one stat point: strength, endurance, intelligence, agility or will.")
    ]
    public Task<string> AllocateStat(string player, string attribute, CancellationToken cancellationToken = default) =>
        Run(() =>
            Enum.TryParse(attribute, ignoreCase: true, out AttributeKind kind) && Enum.IsDefined(kind)
                ? Act(
                    player,
                    who => new ProgressionSender(who.Session.Commands).AllocateStatAsync(kind, cancellationToken),
                    cancellationToken
                )
                : throw new InvalidOperationException("Unknown attribute.")
        );

    /// <summary>Invites another nearby player into a party.</summary>
    /// <param name="player">The player inviting.</param>
    /// <param name="target">The other player's character name or #id.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The inviter's state and messages.</returns>
    [
        McpServerTool(Name = "party_invite"),
        Description(
            "Invite another player in view into the party. They join with party_accept. A party shares experience and, on maps made one copy per party, the same private copy."
        )
    ]
    public Task<string> PartyInvite(
        string player,
        [Description("The other player's character name or #id")] string target,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var partner = await WaitForPlayerAsync(who, target, cancellationToken).ConfigureAwait(false);
            return await Act(
                    player,
                    p => new PartySender(p.Session.Commands).PartyInviteAsync(partner.Key, cancellationToken),
                    cancellationToken
                )
                .ConfigureAwait(false);
        });

    /// <summary>Accepts the party invite of another player in view.</summary>
    /// <param name="player">The player accepting.</param>
    /// <param name="leader">The inviter's character name or #id.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The player's state and messages.</returns>
    [McpServerTool(Name = "party_accept"), Description("Accept the party invite of another player in view.")]
    public Task<string> PartyAccept(
        string player,
        [Description("The inviter's character name or #id")] string leader,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var inviter = await WaitForPlayerAsync(who, leader, cancellationToken).ConfigureAwait(false);
            return await Act(
                    player,
                    p => new PartySender(p.Session.Commands).PartyAcceptAsync(inviter.Key, cancellationToken),
                    cancellationToken
                )
                .ConfigureAwait(false);
        });

    /// <summary>Leaves the current party.</summary>
    /// <param name="player">The player leaving.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The player's state and messages.</returns>
    [McpServerTool(Name = "party_leave"), Description("Leave the current party.")]
    public Task<string> PartyLeave(string player, CancellationToken cancellationToken = default) =>
        Run(() =>
            Act(
                player,
                who => new PartySender(who.Session.Commands).PartyLeaveAsync(cancellationToken),
                cancellationToken
            )
        );

    /// <summary>Invites another nearby player to trade.</summary>
    /// <param name="player">The player inviting.</param>
    /// <param name="target">The other player's character name or #id.</param>
    /// <param name="cancellationToken">Cancels the walk or the command.</param>
    /// <returns>The trade window state and messages.</returns>
    [
        McpServerTool(Name = "trade_invite"),
        Description(
            "Walk next to another player and invite them to trade. They answer with trade_accept, or trade_cancel to decline."
        )
    ]
    public Task<string> TradeInvite(
        string player,
        [Description("The other player's character name or #id")] string target,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var partner = await WaitForPlayerAsync(who, target, cancellationToken).ConfigureAwait(false);
            var walked = await Walking
                .ToAsync(game, who, Follow(who, partner), Walking.Beside, run: false, 20, cancellationToken)
                .ConfigureAwait(false);
            if (walked != "arrived")
            {
                throw new InvalidOperationException($"{who.Name} could not reach {target}: {walked}.");
            }

            partner = await WaitForPlayerAsync(who, target, cancellationToken).ConfigureAwait(false);
            var rejections = game.With(() => who.Rejections);
            await game.SendAsync(() =>
                    new TradeSender(who.Session.Commands).TradeInviteAsync(partner.Key, cancellationToken)
                )
                .ConfigureAwait(false);
            await PlaySession
                .UntilAsync(
                    () =>
                        game.With(() =>
                            !who.Screens.State<ClientTradeState>().Partner.IsEmpty || who.Rejections > rejections
                        ),
                    3,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() => $"{game.Trade(who)}\n{game.Status(who)}\n{PlaySession.News(who)}");
        });

    /// <summary>Accepts another player's trade invite.</summary>
    /// <param name="player">The invited player.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The trade state and messages.</returns>
    [McpServerTool(Name = "trade_accept"), Description("Accept the trade invite another player sent you.")]
    public Task<string> TradeAccept(string player, CancellationToken cancellationToken = default) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var partner = game.With(() => who.Screens.State<ClientTradeState>().Partner);
            if (partner.IsEmpty)
            {
                throw new InvalidOperationException($"{who.Name} has no trade invite to accept.");
            }

            var rejections = game.With(() => who.Rejections);
            await game.SendAsync(() =>
                    new TradeSender(who.Session.Commands).TradeAcceptAsync(partner, cancellationToken)
                )
                .ConfigureAwait(false);
            await PlaySession
                .UntilAsync(
                    () => game.With(() => who.Screens.State<ClientTradeState>().IsOpen || who.Rejections > rejections),
                    3,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() => $"{game.Trade(who)}\n{PlaySession.News(who)}");
        });

    /// <summary>Offers an item stack in the open trade.</summary>
    /// <param name="player">The player offering.</param>
    /// <param name="item">Part of the inventory item's name.</param>
    /// <param name="amount">How many to offer; defaults to one.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The trade offers and inventory.</returns>
    [
        McpServerTool(Name = "trade_offer"),
        Description("Offer an item stack from the inventory in the open player trade. Default amount is 1.")
    ]
    public Task<string> TradeOffer(
        string player,
        string item,
        int amount = 1,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var partner = game.With(() => who.Screens.State<ClientTradeState>().Partner);
            if (partner.IsEmpty)
            {
                throw new InvalidOperationException($"{who.Name} has no open trade. Use trade_invite first.");
            }

            var slot = game.With(() => game.Slot(who, item));
            var before = game.With(() => who.Screens.State<ClientTradeState>().Offers.Count);
            var rejections = game.With(() => who.Rejections);
            await game.SendAsync(() =>
                    new TradeSender(who.Session.Commands).TradeOfferAsync(partner, slot, amount, cancellationToken)
                )
                .ConfigureAwait(false);
            await PlaySession
                .UntilAsync(
                    () =>
                        game.With(() =>
                            who.Screens.State<ClientTradeState>().Offers.Count > before || who.Rejections > rejections
                        ),
                    3,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() => $"{game.Trade(who)}\n{Inventory(who)}\n{PlaySession.News(who)}");
        });

    /// <summary>Confirms the local player's side of the open trade.</summary>
    /// <param name="player">The player confirming.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The trade state, inventory and messages.</returns>
    [
        McpServerTool(Name = "trade_confirm"),
        Description("Confirm your side of the open player trade. Both sides confirming commits the swap.")
    ]
    public Task<string> TradeConfirm(string player, CancellationToken cancellationToken = default) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var partner = game.With(() => who.Screens.State<ClientTradeState>().Partner);
            if (partner.IsEmpty)
            {
                throw new InvalidOperationException($"{who.Name} has no open trade. Use trade_invite first.");
            }

            var version = game.With(() => who.Screens.State<ClientTradeState>().Version);
            var rejections = game.With(() => who.Rejections);
            var completes = game.With(() => who.Screens.State<ClientTradeState>().PartnerConfirmed);
            await game.SendAsync(() =>
                    new TradeSender(who.Session.Commands).TradeConfirmAsync(partner, version, cancellationToken)
                )
                .ConfigureAwait(false);

            // The second confirmation commits, so the answer waits until the window has closed.
            await PlaySession
                .UntilAsync(
                    () =>
                        game.With(() =>
                            who.Rejections > rejections
                            || !who.Screens.State<ClientTradeState>().IsOpen
                            || (!completes && who.Screens.State<ClientTradeState>().OwnConfirmed)
                        ),
                    3,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() =>
                $"{game.Trade(who)}\n{(who.Screens.State<ClientTradeState>().IsOpen ? string.Empty : who.Screens.State<ClientTradeState>().Summary + "\n")}{Inventory(who)}\n{PlaySession.News(who)}"
            );
        });

    /// <summary>Cancels the open player trade.</summary>
    /// <param name="player">The player cancelling.</param>
    /// <param name="cancellationToken">Cancels the command.</param>
    /// <returns>The trade state and messages.</returns>
    [
        McpServerTool(Name = "trade_cancel"),
        Description("Cancel the open player trade, releasing both sides' reservations.")
    ]
    public Task<string> TradeCancel(string player, CancellationToken cancellationToken = default) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var partner = game.With(() => who.Screens.State<ClientTradeState>().Partner);
            if (partner.IsEmpty)
            {
                throw new InvalidOperationException($"{who.Name} has no open trade to cancel.");
            }

            var rejections = game.With(() => who.Rejections);
            await game.SendAsync(() =>
                    new TradeSender(who.Session.Commands).TradeCancelAsync(partner, cancellationToken)
                )
                .ConfigureAwait(false);
            await PlaySession
                .UntilAsync(
                    () =>
                        game.With(() =>
                            who.Rejections > rejections
                            || (
                                !who.Screens.State<ClientTradeState>().IsOpen
                                && who.Screens.State<ClientTradeState>().Partner.IsEmpty
                            )
                        ),
                    3,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() => $"{game.Trade(who)}\n{PlaySession.News(who)}");
        });

    [
        McpServerTool(Name = "list_staff_roles"),
        Description(
            "List the staff roles the game content defines, with their id, mark, colour, rights, limits and rules."
        )
    ]
    public Task<string> ListStaffRoles() =>
        Run(() =>
        {
            StaffRoleDefinition[] roles = [.. game.Content.Definitions.StaffRoles.All];
            if (roles.Length == 0)
            {
                return Task.FromResult("The game defines no staff roles.");
            }

            var lines = roles.Select(role =>
                $"{game.StaffRoleName(role)} ({role.Id.Value:D}): mark='{role.Mark}' color=#{role.Color.R:X2}{role.Color.G:X2}{role.Color.B:X2} rights={role.Rights} maxBanHours={role.MaxBanHours.ToString(CultureInfo.InvariantCulture)} maxMuteHours={role.MaxMuteHours.ToString(CultureInfo.InvariantCulture)} maps={(role.AllowedMaps.IsDefaultOrEmpty ? "all" : string.Join(",", role.AllowedMaps.Select(static map => map.Value.ToString("D"))))} rules={StaffRules(role)}"
            );
            return Task.FromResult(string.Join('\n', lines));
        });

    [
        McpServerTool(Name = "describe_staff_role"),
        Description("Describe one staff role of the game content by its id, name or localized name.")
    ]
    public Task<string> DescribeStaffRole(string role) =>
        Run(() =>
        {
            StaffRoleDefinition[] roles = [.. game.Content.Definitions.StaffRoles.All];
            var found = roles.FirstOrDefault(candidate =>
                candidate.Id.Value.ToString("D").Equals(role, StringComparison.OrdinalIgnoreCase)
                || candidate.Name.Value.Equals(role, StringComparison.OrdinalIgnoreCase)
                || game.StaffRoleName(candidate).Equals(role, StringComparison.OrdinalIgnoreCase)
            )
                ?? throw new InvalidOperationException(
                    $"No staff role '{role}'. Roles: {string.Join(", ", roles.Select(game.StaffRoleName))}."
                );
            var lines = new List<string>
            {
                $"{game.StaffRoleName(found)} ({found.Id.Value:D})",
                $"mark: {found.Mark}",
                $"color: #{found.Color.R:X2}{found.Color.G:X2}{found.Color.B:X2}",
                $"rights: {found.Rights}",
                $"maxBanHours: {found.MaxBanHours.ToString(CultureInfo.InvariantCulture)}",
                $"maxMuteHours: {found.MaxMuteHours.ToString(CultureInfo.InvariantCulture)}",
                $"allowedMaps: {(found.AllowedMaps.IsDefaultOrEmpty ? "all" : string.Join(",", found.AllowedMaps.Select(static map => map.Value.ToString("D"))))}",
                $"rules: {StaffRules(found)}",
            };
            if (found.Description is { } description)
            {
                lines.Insert(2, $"{description.Value}: {DescriptionText(description)}");
            }

            return Task.FromResult(string.Join('\n', lines));
        });

    [
        McpServerTool(Name = "assign_staff_role"),
        Description(
            "Assign a developer-defined staff role to an account, or to a joined player's account, using the host console. Changes what that account may do on its next command."
        )
    ]
    public Task<string> AssignStaffRole(
        [Description("Account name, or the character name of a joined player")] string account,
        [Description("Staff role id, name or localized name")] string role,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var found = FindStaffRole(role);
            var resolved = game.ResolveAccount(account);
            return await game
                .Server.AdminAsync(
                    $"assign-role {Quote(resolved)} {Quote(found.Id.Value.ToString("D"))}",
                    "role=",
                    cancellationToken
                )
                .ConfigureAwait(false);
        });

    [
        McpServerTool(Name = "revoke_staff_role"),
        Description(
            "Remove an account's staff role using the host console. The account returns to its built-in access level."
        )
    ]
    public Task<string> RevokeStaffRole(
        [Description("Account name, or the character name of a joined player")] string account,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var resolved = game.ResolveAccount(account);
            return await game
                .Server.AdminAsync($"revoke-role {Quote(resolved)}", "account=", cancellationToken)
                .ConfigureAwait(false);
        });

    [McpServerTool(Name = "report"), Description("Send a player report to the staff as this player.")]
    public Task<string> Report(
        string player,
        string target,
        string reason,
        CancellationToken cancellationToken = default
    ) =>
        Act(
            player,
            who =>
                new StaffSender(who.Session.Commands).SendAdminCommandAsync(
                    AdminActionKind.Report,
                    target,
                    reason,
                    cancellationToken: cancellationToken
                ),
            cancellationToken,
            waitForEvent: true
        );

    [
        McpServerTool(Name = "reports"),
        Description("List the staff reports as this player. Returns the server's result and report page messages.")
    ]
    public Task<string> Reports(
        string player,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default
    ) =>
        Act(
            player,
            who =>
                new StaffSender(who.Session.Commands).SendAdminCommandAsync(
                    AdminActionKind.Reports,
                    string.Empty,
                    string.Empty,
                    Guid.Empty,
                    page,
                    pageSize,
                    cancellationToken
                ),
            cancellationToken,
            waitForEvent: true
        );

    [
        McpServerTool(Name = "mute"),
        Description(
            "Mute a player as this staff member, with an optional duration such as 30m, 12h or 3d and a reason."
        )
    ]
    public Task<string> Mute(
        string player,
        string target,
        string duration = "",
        string reason = "",
        CancellationToken cancellationToken = default
    ) =>
        Act(
            player,
            who =>
                new StaffSender(who.Session.Commands).SendModerationCommandAsync(
                    AdminActionKind.Mute,
                    target,
                    reason,
                    duration,
                    cancellationToken
                ),
            cancellationToken,
            waitForEvent: true
        );

    [McpServerTool(Name = "unmute"), Description("Lift a mute as this staff member.")]
    public Task<string> Unmute(string player, string target, CancellationToken cancellationToken = default) =>
        Act(
            player,
            who =>
                new StaffSender(who.Session.Commands).SendModerationCommandAsync(
                    AdminActionKind.Unmute,
                    target,
                    string.Empty,
                    string.Empty,
                    cancellationToken
                ),
            cancellationToken,
            waitForEvent: true
        );

    [
        McpServerTool(Name = "ban"),
        Description(
            "Ban a player, account, character or address as this staff member, with an optional duration such as 30m, 12h or 3d and a reason."
        )
    ]
    public Task<string> Ban(
        string player,
        string target,
        string duration = "",
        string reason = "",
        CancellationToken cancellationToken = default
    ) =>
        Act(
            player,
            who =>
                new StaffSender(who.Session.Commands).SendModerationCommandAsync(
                    AdminActionKind.Ban,
                    target,
                    reason,
                    duration,
                    cancellationToken
                ),
            cancellationToken,
            waitForEvent: true
        );

    [McpServerTool(Name = "unban"), Description("Remove a ban as this staff member.")]
    public Task<string> Unban(string player, string target, CancellationToken cancellationToken = default) =>
        Act(
            player,
            who =>
                new StaffSender(who.Session.Commands).SendModerationCommandAsync(
                    AdminActionKind.Unban,
                    target,
                    string.Empty,
                    string.Empty,
                    cancellationToken
                ),
            cancellationToken,
            waitForEvent: true
        );

    [
        McpServerTool(Name = "wait_for"),
        Description("Wait until a new message or the player's observation contains a text, instead of guessing a time.")
    ]
    public Task<string> WaitFor(
        string player,
        string text,
        [Description("Wait for the text to disappear instead")] bool gone = false,
        double seconds = 30,
        CancellationToken cancellationToken = default
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var from = game.With(() => who.Reported);
            bool Holds() =>
                game.With(() =>
                {
                    var reported = who.Reported;
                    who.Reported = from;
                    var contains = game.Observe(who).Contains(text, StringComparison.OrdinalIgnoreCase);
                    who.Reported = reported;
                    return contains != gone;
                });
            var found = await PlaySession.UntilAsync(Holds, seconds, cancellationToken).ConfigureAwait(false);
            var result = found ? "happened" : string.Create(CultureInfo.InvariantCulture, $"not within {seconds}s");
            return game.With(() => $"{result}\n{game.Observe(who)}");
        });

    [McpServerTool(Name = "leave"), Description("Disconnect one player. Join again with rejoin to test saving.")]
    public Task<string> Leave(string player) =>
        Run(async () =>
        {
            game.Find(player);
            await game.LeaveAsync(player).ConfigureAwait(false);
            return $"{player} left";
        });

    [McpServerTool(Name = "rejoin"), Description("Log an existing account back in.")]
    public Task<string> Rejoin(string player, CancellationToken cancellationToken = default) =>
        Run(async () =>
        {
            var who = await game.JoinAsync(player, register: false, cancellationToken).ConfigureAwait(false);
            return game.With(() => game.Observe(who));
        });

    [McpServerTool(Name = "server_log"), Description("The newest lines the server wrote.")]
    public Task<string> ServerLog(int lines = 40) => Run(() => Task.FromResult(game.Server.Log(lines)));

    [McpServerTool(Name = "stop_game"), Description("Disconnect the players and stop the server.")]
    public Task<string> StopGame() =>
        Run(async () =>
        {
            await game.StopAsync().ConfigureAwait(false);
            return "stopped";
        });

    // The SDK hides exception text from the client unless it is an McpException, and the agent needs it.
    private static async Task<T> Run<T>(Func<Task<T>> tool)
    {
        try
        {
            return await tool().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or InvalidDataException)
        {
            throw new McpException(exception.Message);
        }
    }

    private StaffRoleDefinition FindStaffRole(string selector)
    {
        StaffRoleDefinition[] roles = [.. game.Content.Definitions.StaffRoles.All];
        return roles.FirstOrDefault(candidate =>
            candidate.Id.Value.ToString("D").Equals(selector, StringComparison.OrdinalIgnoreCase)
            || candidate.Name.Value.Equals(selector, StringComparison.OrdinalIgnoreCase)
            || game.StaffRoleName(candidate).Equals(selector, StringComparison.OrdinalIgnoreCase)
        )
            ?? throw new InvalidOperationException(
                $"No staff role '{selector}'. Roles: {string.Join(", ", roles.Select(game.StaffRoleName))}."
            );
    }

    private static string StaffRules(StaffRoleDefinition role) =>
        $"twoStaff={role.NeedsSecondStaff} extraLogin={role.ExtraLoginStep} noTradeOrDrop={role.CannotTradeOrDrop} hiddenFromRankings={role.HiddenFromRankings}";

    private string DescriptionText(LocalizationKey description) =>
        game.Content.Localization.TryGet(description, out var text) && !string.IsNullOrWhiteSpace(text)
            ? text
            : description.Value;

    private static string Quote(string value) => "\"" + value.Replace("\"", "'", StringComparison.Ordinal) + "\"";

    private Task<string> Act(
        string player,
        Func<Player, Task<ClientCommandResult>> send,
        CancellationToken cancellationToken,
        bool waitForEvent = false
    ) =>
        Run(async () =>
        {
            var who = game.Find(player);
            var messages = game.With(() => who.Messages.Count);
            var rejections = game.With(() => who.Rejections);
            var before = game.With(() => State(who));
            await game.SendAsync(() => send(who)).ConfigureAwait(false);
            await PlaySession
                .UntilAsync(
                    () =>
                        game.With(() =>
                            who.Messages.Count > messages
                            || who.Rejections > rejections
                            || (!waitForEvent && State(who) != before)
                        ),
                    1.5,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return game.With(() => $"{game.Status(who)}\n{Inventory(who)}\n{PlaySession.News(who)}");
        });

    private async Task<ReplicaEntity> WaitForPlayerAsync(Player who, string target, CancellationToken cancellationToken)
    {
        ReplicaEntity? found = null;
        var seen = await PlaySession
            .UntilAsync(
                () =>
                {
                    found = game.With(() => game.FindTarget(who, target, EntityKind.Player));
                    return found is not null;
                },
                3,
                cancellationToken
            )
            .ConfigureAwait(false);
        return seen && found is not null
            ? found
            : throw new InvalidOperationException(
                $"{who.Name} sees no player '{target}'. Nearby players can be moved to first."
            );
    }

    private async Task<ReplicaEntity> LookUpTargetAsync(
        Player who,
        string target,
        EntityKind? kind,
        CancellationToken cancellationToken
    )
    {
        ReplicaEntity? found = null;
        var seen = await PlaySession
            .UntilAsync(
                () =>
                {
                    found = game.With(() => who.Self is null ? null : game.FindTarget(who, target, kind));
                    return found is not null;
                },
                2,
                cancellationToken
            )
            .ConfigureAwait(false);
        return seen && found is not null ? found : game.With(() => game.Target(who, target, kind));
    }

    private static Func<WorldPosition> Follow(Player player, ReplicaEntity entity)
    {
        var key = entity.Key;
        return () => player.World.TryGet(key, out var current) ? current.Position.World : entity.Position.World;
    }

    private string State(Player player) => $"{game.Status(player)}\n{Inventory(player)}\n{Equipped(player)}";

    private string Inventory(Player player) => "inventory: " + game.Slots(player.Self?.Inventory);

    private string Equipped(Player player) => "equipped: " + game.Slots(player.Self?.Equipment);

    private static void RequireOffer(ShopDefinition shop, ItemDefinition item, bool selling, string name)
    {
        foreach (var entry in shop.Items)
        {
            if (entry.Item == item.Id)
            {
                if (selling ? entry.SellPrice > 0 : entry.BuyPrice >= 0)
                {
                    return;
                }

                throw new InvalidOperationException(
                    $"'{name}' cannot be {(selling ? "sold" : "bought")} at this shop."
                );
            }
        }

        throw new InvalidOperationException($"No shop {(selling ? "buys" : "sells")} '{name}'.");
    }

    private async Task EnsureShopOpenAsync(Player who, ShopDefinition shop, CancellationToken cancellationToken)
    {
        if (game.With(() => who.Screens.Get<ShopWindow>().Shop is { } open && open == shop.Id))
        {
            return;
        }

        var keeper = game.With(() => game.Shopkeeper(who, shop.Id));
        var walked = await Walking
            .ToAsync(game, who, Follow(who, keeper), Walking.Beside, run: false, 30, cancellationToken)
            .ConfigureAwait(false);
        if (walked != "arrived")
        {
            throw new InvalidOperationException($"{who.Name} could not reach the trader: {walked}.");
        }

        await Walking.FaceAsync(game, who, Follow(who, keeper), cancellationToken).ConfigureAwait(false);
        var before = game.With(() => who.InteractionChanges);
        var rejections = game.With(() => who.Rejections);
        await game.SendAsync(() =>
                new InteractionSender(who.Session.Commands).InteractAsync(keeper.Key, cancellationToken)
            )
            .ConfigureAwait(false);
        await PlaySession
            .UntilAsync(
                () => game.With(() => who.InteractionChanges > before || who.Rejections > rejections),
                3,
                cancellationToken
            )
            .ConfigureAwait(false);

        if (game.With(() => who.Screens.Get<ShopWindow>().Shop is { } open && open == shop.Id))
        {
            return;
        }

        if (game.With(() => who.Rejections > rejections))
        {
            throw new InvalidOperationException(
                $"The trader refused to talk: {game.With(() => PlaySession.News(who))}"
            );
        }

        if (!game.With(() => who.Screens.State<DialogueState>().IsOpen))
        {
            throw new InvalidOperationException(
                $"The trader did not open a shop or dialogue.\n{game.With(() => game.Dialogue(who))}"
            );
        }

        int? opensShop = game.With(() => game.OpenShopChoice(who))
            ?? throw new InvalidOperationException(
                $"The trader does not offer to open a shop.\n{game.With(() => game.Dialogue(who))}"
            );

        var node = game.With(() => who.DialogueNode);
        var rejectBefore = game.With(() => who.Rejections);
        await game.SendAsync(() =>
                new DialogueSender(who.Session.Commands).ChooseDialogueAsync(node, opensShop.Value, cancellationToken)
            )
            .ConfigureAwait(false);
        await PlaySession
            .UntilAsync(
                () => game.With(() => who.Screens.Get<ShopWindow>().Shop is not null || who.Rejections > rejectBefore),
                10,
                cancellationToken
            )
            .ConfigureAwait(false);

        var opened = game.With(() => who.Screens.Get<ShopWindow>().Shop);
        if (opened is { } actual && actual == shop.Id)
        {
            return;
        }

        if (opened is not null)
        {
            throw new InvalidOperationException(
                $"The nearest trader runs a different shop.\n{game.With(() => game.Dialogue(who))}"
            );
        }

        if (game.With(() => who.Rejections > rejectBefore))
        {
            throw new InvalidOperationException(
                $"The server refused the shop choice: {game.With(() => PlaySession.News(who))}"
            );
        }

        throw new InvalidOperationException($"The shop did not open.\n{game.With(() => game.Dialogue(who))}");
    }

    private static string DescribeChoices(IReadOnlyList<DialogueChoiceOption> choices) =>
        string.Join(", ", choices.Select((option, index) => $"{index + 1}. {option.Text} (choice {option.Choice})"));
}
