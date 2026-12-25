using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Text;

namespace CryBits.Editor.Panels.Maps;

public static partial class ReadyObjects
{
    private static ImmutableArray<EventPage> BuildPages(
        ContentSnapshot content,
        MapDefinition map,
        TilePosition tile,
        ReadyObject form,
        Func<string, string, string, LocalizationKey> line)
    {
        var after = form.PictureAfter.IsEmpty ? form.Picture : form.PictureAfter;
        var switchName = GameText.Slug(form.Switch, "gate").Replace('-', '_');
        var switchOn = new VariableCondition(switchName, VariableScope.World);
        var opened = new VariableCondition("self.opened");

        return form.Kind switch
        {
            ReadyObjectKind.Chest => BuildChestPages(
                form,
                after,
                line,
                new SetVariableEffect("self.opened", VariableScope.Character, VariableOperation.Set, 1),
                opened,
                "It is empty."),
            ReadyObjectKind.DailyChest => BuildChestPages(
                form,
                after,
                line,
                new SetVariableEffect("self.day", VariableScope.Character, VariableOperation.Set, 1)
                {
                    AmountFormula = "day",
                },
                new FormulaCondition("var.self.day == day"),
                "Come back tomorrow."),
            ReadyObjectKind.SharedChest => BuildChestPages(
                form,
                after,
                line,
                new SetVariableEffect("self.opened", VariableScope.World, VariableOperation.Set, 1),
                new VariableCondition("self.opened", VariableScope.World),
                "It is empty."),
            ReadyObjectKind.Pickup => BuildPickupPages(form, line),
            ReadyObjectKind.GatheringSpot => BuildGatheringPages(form, after, line),
            ReadyObjectKind.QuestBoard => BuildBoardPages(content, form, line),
            ReadyObjectKind.PressurePlate =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = form.Picture,
                    Commands =
                    [
                        new EffectsCommand(
                            [new SetVariableEffect(switchName, VariableScope.World, VariableOperation.Set, 1)]),
                    ],
                },
                new EventPage
                {
                    Conditions = [switchOn],
                    Trigger = EventTrigger.Leave,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = after,
                    Commands =
                    [
                        new EffectsCommand(
                            [new SetVariableEffect(switchName, VariableScope.World, VariableOperation.Set, 0)]),
                    ],
                },
            ],
            ReadyObjectKind.Teleporter =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = form.Picture,
                    Commands = [new EffectsCommand([new WarpEffect(form.TargetMap, form.TargetPosition)])],
                },
            ],
            ReadyObjectKind.Ladder => BuildLadderPages(form, line),
            ReadyObjectKind.HiddenPassage => BuildHiddenPassagePages(form, line),
            ReadyObjectKind.MonsterGate =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands = [new SayCommand(line(form.Text, "Monsters still guard the way.", "closed"))],
                },
                new EventPage
                {
                    Conditions = [new FormulaCondition("map.monsters == 0")],
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = after,
                },
            ],
            ReadyObjectKind.Rest =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands =
                    [
                        new EffectsCommand([new FullRestoreEffect()]),
                        new SayCommand(line(form.Text, "You rest and recover your strength.", "rest")),
                    ],
                },
            ],
            ReadyObjectKind.RespawnShrine =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands =
                    [
                        new EffectsCommand([new SetRespawnEffect(map.Id, ChooseShrineReturnTile(content, map, tile))]),
                        new SayCommand(line(form.Text, "You will return here if you fall.", "shrine")),
                    ],
                },
            ],
            ReadyObjectKind.Welcome =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Arrive,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Commands =
                    [
                        new EffectsCommand(
                        [
                            new GiveItemEffect(form.Item, form.Amount),
                            new SetVariableEffect("self.welcomed", VariableScope.Character, VariableOperation.Set, 1),
                        ]),
                        new SayCommand(line(form.Text, "Welcome! Here is something to start with.", "welcome")),
                    ],
                },
                new EventPage
                {
                    Conditions = [new VariableCondition("self.welcomed")],
                    Blocks = false,
                    Layer = EventLayer.Below,
                },
            ],
            ReadyObjectKind.Sign =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands = [new SayCommand(line(form.Text, "Nothing is written here.", "text"))],
                },
            ],
            ReadyObjectKind.Spikes =>
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Picture = form.Picture,
                    Commands = [new EffectsCommand([new DamageEffect(form.Amount)])],
                },
            ],
            ReadyObjectKind.LockedDoor =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands =
                    [
                        new IfCommand(
                            [new HasItemCondition(form.Item)],
                            [
                                new EffectsCommand(
                                [
                                    new SetVariableEffect(
                                        "self.opened", VariableScope.Character, VariableOperation.Set, 1),
                                ]),
                            ],
                            [new SayCommand(line(form.Text, "It is locked.", "locked"))]),
                    ],
                },
                new EventPage { Conditions = [opened], Blocks = false, Layer = EventLayer.Below, Picture = after },
            ],
            ReadyObjectKind.Lever =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands =
                    [
                        new EffectsCommand(
                            [new SetVariableEffect(switchName, VariableScope.World, VariableOperation.Set, 1)]),
                    ],
                },
                new EventPage
                {
                    Conditions = [switchOn],
                    Picture = after,
                    Blocks = true,
                    Commands = [new SayCommand(line(form.Text, "The lever does not move.", "stuck"))],
                },
            ],
            _ =>
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands = [new SayCommand(line(form.Text, "The gate is closed.", "closed"))],
                },
                new EventPage { Conditions = [switchOn], Blocks = false, Layer = EventLayer.Below, Picture = after },
            ],
        };
    }

    private static ImmutableArray<EventPage> BuildLadderPages(
        ReadyObject form,
        Func<string, string, string, LocalizationKey> line)
    {
        var commands = ImmutableArray.CreateBuilder<EventCommand>(2);
        commands.Add(new EffectsCommand([new WarpEffect(form.TargetMap, form.TargetPosition)]));
        if (!string.IsNullOrWhiteSpace(form.Text))
        {
            commands.Add(new NoticeCommand(line(form.Text, string.Empty, "climb")));
        }

        return
        [
            new EventPage
            {
                Trigger = EventTrigger.Talk,
                Picture = form.Picture,
                Blocks = true,
                Commands = commands.ToImmutable(),
            },
        ];
    }

    private static ImmutableArray<EventPage> BuildHiddenPassagePages(
        ReadyObject form,
        Func<string, string, string, LocalizationKey> line)
    {
        var commands = ImmutableArray.CreateBuilder<EventCommand>(2);
        commands.Add(new EffectsCommand(
            [new SetVariableEffect("self.found", VariableScope.Character, VariableOperation.Set, 1)]));
        if (!string.IsNullOrWhiteSpace(form.Text))
        {
            commands.Add(new NoticeCommand(line(form.Text, string.Empty, "passage")));
        }

        return
        [
            new EventPage
            {
                Trigger = EventTrigger.Enter,
                Blocks = false,
                Layer = EventLayer.Above,
                Picture = form.Picture,
                Commands = commands.ToImmutable(),
            },
            new EventPage
            {
                Conditions = [new VariableCondition("self.found")],
                Blocks = false,
                Layer = EventLayer.Below,
                Picture = form.PictureAfter,
            },
        ];
    }

    private static ImmutableArray<EventPage> BuildChestPages(
        ReadyObject form,
        AssetId after,
        Func<string, string, string, LocalizationKey> line,
        SetVariableEffect markOpened,
        Condition openedCondition,
        string emptyFallback)
    {
        // One command: a full bag leaves the chest closed, and a shared chest can never pay twice.
        ImmutableArray<EventCommand> openCommands =
        [
            new EffectsCommand(
            [
                new GiveItemEffect(form.Item, form.Amount),
                markOpened,
            ]),
            new SayCommand(line(
                form.Text,
                form.Key.IsEmpty ? "You open the chest." : "You unlock the chest.",
                "found")),
        ];

        var emptyPage = new EventPage
        {
            Conditions = [openedCondition],
            Picture = after,
            Blocks = true,
            Commands = [new SayCommand(line(string.Empty, emptyFallback, "empty"))],
        };

        if (form.Key.IsEmpty)
        {
            return
            [
                new EventPage
                {
                    Picture = form.Picture,
                    Blocks = true,
                    Commands = openCommands,
                },
                emptyPage,
            ];
        }

        return
        [
            new EventPage
            {
                Picture = form.Picture,
                Blocks = true,
                Commands = [new SayCommand(line(string.Empty, "It is locked.", "locked"))],
            },
            new EventPage
            {
                Conditions = [new HasItemCondition(form.Key)],
                Picture = form.Picture,
                Blocks = true,
                Commands = openCommands,
            },
            emptyPage,
        ];
    }

    private static ImmutableArray<EventPage> BuildPickupPages(
        ReadyObject form,
        Func<string, string, string, LocalizationKey> line)
    {
        var delay = string.Create(CultureInfo.InvariantCulture, $"{form.Seconds} * hertz");
        var commands = ImmutableArray.CreateBuilder<EventCommand>(2);
        commands.Add(new EffectsCommand(
        [
            new GiveItemEffect(form.Item, form.Amount),
            new SetVariableEffect("self.ready", VariableScope.World, VariableOperation.Set, 1)
            {
                AmountFormula = $"tick + {delay}",
            },
        ]));
        if (!string.IsNullOrWhiteSpace(form.Text))
        {
            commands.Add(new NoticeCommand(line(form.Text, string.Empty, "pickup")));
        }

        return
        [
            new EventPage
            {
                Trigger = EventTrigger.Enter,
                Blocks = false,
                Layer = EventLayer.Below,
                Picture = form.Picture,
                Commands = commands.ToImmutable(),
            },
            new EventPage
            {
                Conditions = [new FormulaCondition($"world.self.ready > tick && world.self.ready <= tick + {delay}")],
                Blocks = false,
                Layer = EventLayer.Below,
            },
        ];
    }

    private static ImmutableArray<EventPage> BuildGatheringPages(
        ReadyObject form,
        AssetId after,
        Func<string, string, string, LocalizationKey> line)
    {
        var delay = string.Create(CultureInfo.InvariantCulture, $"{form.Seconds} * hertz");
        return
        [
            new EventPage
            {
                Picture = form.Picture,
                Blocks = true,
                Commands =
                [
                    new EffectsCommand(
                    [
                        new GiveItemEffect(form.Item, form.Amount),
                        new SetVariableEffect("self.ready", VariableScope.Character, VariableOperation.Set, 1)
                        {
                            AmountFormula = $"tick + {delay}",
                        },
                    ]),
                    new SayCommand(line(form.Text, "You gather something.", "gathered")),
                ],
            },

            // The upper bound keeps a spot from staying empty when the server's clock starts again.
            new EventPage
            {
                Conditions = [new FormulaCondition($"var.self.ready > tick && var.self.ready <= tick + {delay}")],
                Picture = after,
                Blocks = true,
                Commands = [new SayCommand(line(string.Empty, "There is nothing to gather yet.", "waiting"))],
            },
        ];
    }

    private static ImmutableArray<EventPage> BuildBoardPages(
        ContentSnapshot content,
        ReadyObject form,
        Func<string, string, string, LocalizationKey> line)
    {
        var choices = ImmutableArray.CreateBuilder<EventChoice>();
        var taken = line(string.Empty, "You already took that one.", "taken");
        foreach (var id in new[] { form.Quest, form.SecondQuest, form.ThirdQuest }.Distinct())
        {
            if (content.Definitions.Quests.TryGet(id, out var quest))
            {
                choices.Add(new EventChoice(
                    quest.Name,
                    [],
                    [
                        new IfCommand(
                            [new QuestStateCondition(id, QuestState.Available)],
                            [new QuestCommand(id, Finish: false)],
                            [new SayCommand(taken)]),
                    ]));
            }
        }

        choices.Add(new EventChoice(line(string.Empty, "Not now", "leave"), [], []));
        return
        [
            new EventPage
            {
                Picture = form.Picture,
                Blocks = true,
                Commands =
                [
                    new ChoicesCommand(line(form.Text, "Notices", "board"), choices.ToImmutable()),
                ],
            },
        ];
    }

    private static TilePosition ChooseShrineReturnTile(
        ContentSnapshot content,
        MapDefinition map,
        TilePosition shrineTile)
    {
        content.Maps.TryGet(map.Id, out var mapContent);
        foreach (var direction in RespawnSearchOrder)
        {
            var delta = direction.Delta();
            var x = (long)shrineTile.X + delta.X;
            var y = (long)shrineTile.Y + delta.Y;
            if (x is < int.MinValue or > int.MaxValue || y is < int.MinValue or > int.MaxValue)
            {
                continue;
            }

            var candidate = new TilePosition((int)x, (int)y);
            if (map.Contains(candidate) && !IsTileBlocked(content, map, mapContent, candidate))
            {
                return candidate;
            }
        }

        return shrineTile;
    }
}
