using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Formulas;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Validation;

/// <summary>
/// Gameplay rules: starting inventory, stack limits, loot ranges, shop prices, and rule tunables.
/// </summary>
/// <remarks>
/// These rules encode the balance invariants a definition can hold without any cross-catalog lookup.
/// Reference existence is reported by <see cref="ReferenceRules"/>; this group only judges the values
/// once the reference resolves.
/// <para>
/// Zero versus positive follows whether zero has a meaningful reading. Zero is accepted where it
/// means "absent" or "off": aggro range, respawn delay, loot chance, regeneration amounts and
/// interval, critical chance, attack cooldown, experience growth, and stat points per level. A value
/// must be positive where zero would make the mechanic unusable: walk speed, diagonal costs, base
/// experience, attack range, and max level. Damage and defense scale only need to be non-negative
/// because zero is a valid "no bonus" tuning.
/// </para>
/// </remarks>
internal static class GameplayRules
{
    /// <summary>Runs the gameplay rules.</summary>
    /// <param name="context">The validation context.</param>
    internal static void Validate(ValidationContext context)
    {
        foreach (var definition in context.Definitions.Classes.All)
        {
            ValidateClass(context, definition);
        }

        foreach (var definition in context.Definitions.Items.All)
        {
            ValidateItem(context, definition);
        }

        foreach (var table in context.Definitions.LootTables.All)
        {
            ValidateLootTable(context, table);
        }

        foreach (var definition in context.Definitions.Npcs.All)
        {
            ValidateNpc(context, definition);
        }

        foreach (var definition in context.Definitions.Shops.All)
        {
            ValidateShop(context, definition);
        }

        foreach (var definition in context.Definitions.Banks.All)
        {
            Check(
                context,
                definition.TabSlots is >= 1 and <= BankDefinition.MaxTabSlots
                    && definition.Tabs is >= 1
                    && definition.SharedTabs >= 0
                    && definition.BuyableTabs >= 0
                    && definition.TabPrice >= 0
                    && definition.StackSize >= 0
                    && definition.Fee >= 0
                    && Math.Max(definition.Tabs, definition.SharedTabs) + definition.BuyableTabs
                        <= BankDefinition.MaxTabs,
                ValidationSources.Definition("bank", definition.Id.Value),
                FormattableString.Invariant(
                    $"tabSlots must be 1 to {BankDefinition.MaxTabSlots}, tabs at least 1, and free plus bought tabs at most {BankDefinition.MaxTabs}"
                )
            );
        }

        foreach (var definition in context.Definitions.Recipes.All)
        {
            var at = ValidationSources.Definition("recipe", definition.Id.Value);
            Check(
                context,
                definition.Ingredients.Length is >= 1 and <= RecipeDefinition.MaxItems,
                at,
                FormattableString.Invariant($"materials must list 1 to {RecipeDefinition.MaxItems} items")
            );
            Check(
                context,
                definition.Results.Length is >= 1 and <= RecipeDefinition.MaxItems,
                at,
                FormattableString.Invariant($"results must list 1 to {RecipeDefinition.MaxItems} items")
            );
            Check(
                context,
                definition
                    .Ingredients.Select(static part => part.Amount)
                    .Concat(definition.Results.Select(static part => part.Amount))
                    .All(static amount => amount is >= 1 and <= RecipeDefinition.MaxAmount),
                at,
                FormattableString.Invariant($"every amount must be 1 to {RecipeDefinition.MaxAmount}")
            );
            Check(
                context,
                definition.Tools.Length <= RecipeDefinition.MaxItems
                    && definition.Tools.All(static part => part.Amount is >= 1 and <= RecipeDefinition.MaxAmount),
                at,
                FormattableString.Invariant($"tools must list at most {RecipeDefinition.MaxItems} items")
            );
            Check(
                context,
                definition.Ingredients.All(static part => part.Item is null != part.Category is null),
                at,
                "every material names an item or a category, not both"
            );
            Check(
                context,
                definition.Ingredients.All(part =>
                    part.Category is not { } category || context.Definitions.ItemCategories.Contains(category.Value)
                ),
                at,
                "a material names a category that does not exist"
            );
            Check(context, definition.Chance is >= 1 and <= 100, at, "the chance must be 1 to 100");
            Check(
                context,
                definition.CraftTicks is >= 0 and <= RecipeDefinition.MaxCraftTicks,
                at,
                FormattableString.Invariant($"the time must be 0 to {RecipeDefinition.MaxCraftTicks} ticks")
            );
            ConditionRules.Validate(context, definition.Conditions, at, "conditions");
            if (
                definition
                    .Results.GroupBy(static part => part.Item)
                    .Any(made =>
                    {
                        var used = definition
                            .Ingredients.Where(part => Uses(context.Definitions, part, made.Key))
                            .Sum(static part => (long)part.Amount);
                        return used > 0 && made.Sum(static part => (long)part.Amount) > used;
                    })
            )
            {
                context.Warning(
                    ValidationCodes.RecipeMakesItsMaterial,
                    "The recipe gives back one of its own materials in a larger amount, so players can make it without end.",
                    at
                );
            }
        }

        Check(
            context,
            context.Definitions.Recipes.Items.Count(static recipe => recipe.MustBeLearned)
                <= RecipeDefinition.MaxLearned,
            ValidationSources.Definition(
                "recipe",
                context.Definitions.Recipes.Items.FirstOrDefault()?.Id.Value ?? default
            ),
            FormattableString.Invariant($"at most {RecipeDefinition.MaxLearned} recipes can have 'Must be learned' on")
        );

        foreach (var npc in context.Definitions.Npcs.All)
        {
            if (npc.Gathering is not null)
            {
                // Otherwise it could be killed or walk off while gathered from, or talk instead of being gathered.
                Check(
                    context,
                    npc is { Unattackable: true, Behavior: NpcBehavior.Idle, Conversation: null },
                    ValidationSources.Definition("npc", npc.Id.Value),
                    "a gathering spot cannot be attacked, stands idle and has no conversation"
                );
            }
        }

        var professions = context.Definitions.Professions;
        foreach (var definition in professions.All)
        {
            var at = ValidationSources.Definition("profession", definition.Id.Value);
            Check(
                context,
                definition.MaxLevel is >= 1 and <= ProfessionDefinition.HighestLevel,
                at,
                FormattableString.Invariant($"the highest level must be 1 to {ProfessionDefinition.HighestLevel}")
            );
            Check(
                context,
                definition.ExperienceStep is >= 1 and <= ProfessionDefinition.MaxStep,
                at,
                FormattableString.Invariant($"the experience step must be 1 to {ProfessionDefinition.MaxStep}")
            );
        }

        if (professions.All.Length > ProfessionDefinition.MaxProfessions)
        {
            Check(
                context,
                false,
                ValidationSources.Definition("profession", professions.All[^1].Id.Value),
                FormattableString.Invariant($"a game has at most {ProfessionDefinition.MaxProfessions} professions")
            );
        }

        foreach (var definition in context.Definitions.Recipes.All)
        {
            CheckPractice(
                context,
                ValidationSources.Definition("recipe", definition.Id.Value),
                definition.Profession,
                definition.ProfessionLevel,
                definition.ProfessionExperience
            );
        }

        foreach (var definition in context.Definitions.GatheringSpots.All)
        {
            CheckPractice(
                context,
                ValidationSources.Definition("gathering spot", definition.Id.Value),
                definition.Profession,
                definition.ProfessionLevel,
                definition.ProfessionExperience
            );
        }

        foreach (var definition in context.Definitions.GatheringSpots.All)
        {
            var at = ValidationSources.Definition("gathering spot", definition.Id.Value);
            Check(
                context,
                definition.Ticks is >= 1 and <= GatheringDefinition.MaxTicks,
                at,
                FormattableString.Invariant($"the time must be 1 to {GatheringDefinition.MaxTicks} ticks")
            );
            Check(
                context,
                definition.Uses is >= 1 and <= GatheringDefinition.MaxUses,
                at,
                FormattableString.Invariant($"the uses must be 1 to {GatheringDefinition.MaxUses}")
            );
            Check(
                context,
                definition.BackSeconds is >= 1 and <= GatheringDefinition.MaxBackSeconds,
                at,
                FormattableString.Invariant($"it must be back after 1 to {GatheringDefinition.MaxBackSeconds} seconds")
            );
            Check(
                context,
                definition.Results.Length <= RecipeDefinition.MaxItems
                    && definition.Results.All(static part => part.Amount is >= 1 and <= RecipeDefinition.MaxAmount),
                at,
                FormattableString.Invariant(
                    $"it gives at most {RecipeDefinition.MaxItems} items, each 1 to {RecipeDefinition.MaxAmount}"
                )
            );
            Check(context, !definition.Results.IsEmpty || definition.Loot is not null, at, "it must give something");
            ConditionRules.Validate(context, definition.Conditions, at, "conditions");
        }

        ValidateStaffRoles(context);
        ValidatePlayableClass(context);
        ValidateTileSizes(context);
        ValidateRules(context);
    }

    private static void ValidateStaffRoles(ValidationContext context)
    {
        foreach (var definition in context.Definitions.StaffRoles.All)
        {
            var at = ValidationSources.Definition("staff role", definition.Id.Value);
            void Fail(string message) => context.Error(ValidationCodes.InvalidDefinition, message, at);

            if (definition.Mark.Length > StaffRoleDefinition.MaxMarkLength)
            {
                Fail(
                    FormattableString.Invariant(
                        $"The mark must be at most {StaffRoleDefinition.MaxMarkLength} characters."
                    )
                );
            }

            if (definition.MaxBanHours is < 0 or > StaffRoleDefinition.MaxBanHoursLimit)
            {
                Fail(
                    FormattableString.Invariant(
                        $"Longest ban must be 0 to {StaffRoleDefinition.MaxBanHoursLimit} hours."
                    )
                );
            }

            if (definition.MaxMuteHours is < 0 or > StaffRoleDefinition.MaxMuteHoursLimit)
            {
                Fail(
                    FormattableString.Invariant(
                        $"Longest mute must be 0 to {StaffRoleDefinition.MaxMuteHoursLimit} hours."
                    )
                );
            }

            var rights = (int)definition.Rights;
            var known = (int)(
                StaffRight.ReadStatus
                | StaffRight.Kick
                | StaffRight.Ban
                | StaffRight.Mute
                | StaffRight.Teleport
                | StaffRight.Announce
                | StaffRight.SaveAll
                | StaffRight.ReloadContent
                | StaffRight.ResetAccount
                | StaffRight.Development
                | StaffRight.ReadReports
                | StaffRight.AssignRoles
            );
            if ((rights & ~known) != 0)
            {
                Fail("The rights carry a value the staff right list does not define; remove it.");
            }
        }
    }

    private static void ValidateTileSizes(ValidationContext context)
    {
        var size = context.Rules.TileSize;
        foreach (var tileset in context.Definitions.Tilesets.Items)
        {
            if (tileset.TileWidth != size || tileset.TileHeight != size)
            {
                context.Warning(
                    ValidationCodes.TilesetTileSize,
                    FormattableString.Invariant(
                        $"The tileset is cut into {tileset.TileWidth}x{tileset.TileHeight} tiles, but the game uses {size}x{size}."
                    ),
                    ValidationSources.Definition("tileset", tileset.Id.Value)
                );
            }
        }
    }

    private static void ValidateClass(ValidationContext context, ClassDefinition definition)
    {
        var source = ValidationSources.Definition("class", definition.Id.Value);

        ValidateClassGrowth(context, definition, source);

        foreach (var stack in definition.StartingItems)
        {
            if (stack.Amount <= 0)
            {
                context.Error(
                    ValidationCodes.InvalidStartingItem,
                    FormattableString.Invariant(
                        $"A starting item amount must be positive, but the stack of '{stack.Item.Value:D}' carries {stack.Amount}."
                    ),
                    source
                );
                continue;
            }

            if (!context.TryGetItem(stack.Item, out var item))
            {
                continue;
            }

            if (stack.Amount > item.MaxStack)
            {
                context.Error(
                    ValidationCodes.InvalidStartingItem,
                    FormattableString.Invariant(
                        $"The starting stack of '{stack.Item.Value:D}' carries {stack.Amount} but the item max stack is {item.MaxStack}."
                    ),
                    source
                );
            }

            if (item.Kind == ItemKind.Equipment && item.EquipSlot is null && item.EquipSlotId is null)
            {
                context.Error(
                    ValidationCodes.InvalidStartingItem,
                    FormattableString.Invariant(
                        $"The starting equipment item '{stack.Item.Value:D}' does not declare an equipment slot."
                    ),
                    source
                );
            }
        }
    }

    private static void ValidatePlayableClass(ValidationContext context)
    {
        ClassDefinition? locked = null;
        foreach (var definition in context.Definitions.Classes.All)
        {
            if (!definition.Locked)
            {
                return;
            }

            locked = definition;
        }

        if (locked is not null)
        {
            context.Error(
                ValidationCodes.InvalidClassGrowth,
                "Every class is locked, so no character can be created. Unlock at least one class.",
                ValidationSources.Definition("class", locked.Id.Value)
            );
        }
    }

    private static void ValidateClassGrowth(ValidationContext context, ClassDefinition definition, string source)
    {
        void Fail(string message) => context.Error(ValidationCodes.InvalidClassGrowth, message, source);

        var maxLevel = context.Rules.Progression.MaxLevel;
        if (definition.RequiredLevel < 0 || definition.RequiredLevel > maxLevel)
        {
            Fail(FormattableString.Invariant($"The field 'requiredLevel' must be between 0 and {maxLevel}."));
        }

        if (definition.StatPointsPerLevel < 0)
        {
            Fail("The field 'statPointsPerLevel' must not be negative.");
        }

        var previous = 0L;
        for (var index = 0; index < definition.ExperienceTable.Length; index++)
        {
            if (definition.ExperienceTable[index] <= previous)
            {
                Fail(
                    FormattableString.Invariant(
                        $"The experience table must grow: level {index + 2} needs more than {previous} experience."
                    )
                );
                break;
            }

            previous = definition.ExperienceTable[index];
        }

        if (!string.IsNullOrWhiteSpace(definition.ExperienceFormula))
        {
            if (!Formula.TryParse(definition.ExperienceFormula, out var formula, out var error))
            {
                Fail(FormattableString.Invariant($"The experience formula is invalid: {error?.Message}"));
            }
            else if (formula.Identifiers.FirstOrDefault(static name => name is not ("level" or "base")) is { } unknown)
            {
                Fail(
                    FormattableString.Invariant(
                        $"The experience formula reads '{unknown}'. Only 'level' and 'base' are available."
                    )
                );
            }
        }

        var levels = new HashSet<int>();
        foreach (var reward in definition.LevelRewards)
        {
            if (reward.Level < 2 || reward.Level > maxLevel)
            {
                Fail(
                    FormattableString.Invariant(
                        $"A level reward must be for a level from 2 to {maxLevel}, not {reward.Level}."
                    )
                );
            }
            else if (!levels.Add(reward.Level))
            {
                Fail(FormattableString.Invariant($"Level {reward.Level} has two rewards. Join them into one."));
            }

            if (reward.StatPoints < 0)
            {
                Fail(
                    FormattableString.Invariant($"The reward of level {reward.Level} must not take stat points away.")
                );
            }
        }
    }

    private static void ValidateItem(ValidationContext context, ItemDefinition definition)
    {
        var source = ValidationSources.Definition("item", definition.Id.Value);

        if (definition.MaxStack < 1)
        {
            context.Error(
                ValidationCodes.InvalidMaxStack,
                FormattableString.Invariant($"The item max stack must be at least 1, but it is {definition.MaxStack}."),
                source
            );
            return;
        }

        if (definition.Stackable && definition.MaxStack <= 1)
        {
            context.Error(
                ValidationCodes.InvalidMaxStack,
                "A stackable item must have a max stack greater than 1.",
                source
            );
        }

        if (definition.Weapon is not { } weapon)
        {
            return;
        }

        Check(
            context,
            definition.EquipSlot == EquipmentSlot.Weapon,
            source,
            "only an item worn in the weapon slot may set how it attacks"
        );
        CheckWeapon(context, weapon, source);
    }

    private static void CheckWeapon(ValidationContext context, WeaponProfile weapon, string source)
    {
        Check(context, Enum.IsDefined(weapon.Shape), source, "the weapon shape is not defined");
        Check(
            context,
            weapon.RangeTiles is >= 1 and <= WeaponProfile.MaxTiles,
            source,
            "the weapon reach must be 1 to 32 tiles"
        );
        Check(
            context,
            weapon.WindUpTicks >= 0 && weapon.HitTicks >= 0 && weapon.RecoveryTicks >= 0 && weapon.MaxTargets >= 0,
            source,
            "the attack wind-up, hit, recovery and most targets must not be negative"
        );
        Check(
            context,
            (long)weapon.WindUpTicks + weapon.HitTicks + weapon.RecoveryTicks <= int.MaxValue,
            source,
            "the attack wind-up, hit and recovery must fit in a whole number of ticks"
        );
        Check(context, weapon.DamagePercent is >= 1 and <= 1000, source, "the weapon damage must be 1 to 1000 percent");
        Check(
            context,
            weapon.Shape == WeaponShape.Projectile ? weapon.ProjectileSpeed > 0 : weapon.ProjectileSpeed == 0,
            source,
            "a projectile weapon needs a projectile speed, and other shapes must leave it at zero"
        );
    }

    private static void CheckPractice(
        ValidationContext context,
        string at,
        ContentId<ProfessionDefinition>? profession,
        int level,
        int experience
    )
    {
        var known = profession is { } id && context.Definitions.Professions.TryGet(id, out _);
        Check(context, profession is null || known, at, "its profession does not exist");
        Check(
            context,
            experience is >= 0 and <= ProfessionDefinition.MaxStep,
            at,
            FormattableString.Invariant($"the profession experience must be 0 to {ProfessionDefinition.MaxStep}")
        );
        var highest =
            profession is { } named && context.Definitions.Professions.TryGet(named, out var definition)
                ? definition.MaxLevel
                : 1;
        Check(
            context,
            level >= 1 && level <= highest,
            at,
            "the profession level needed must be 1 or more, and no higher than the profession goes"
        );
    }

    private static void ValidateNpc(ValidationContext context, NpcDefinition definition)
    {
        var source = ValidationSources.Definition("npc", definition.Id.Value);

        if (definition.Weapon is { } weapon)
        {
            CheckWeapon(context, weapon, source);
        }

        foreach (var enemy in definition.Enemies)
        {
            if (!context.Definitions.Npcs.All.ToArray().Any(other => other.Faction == enemy))
            {
                context.Warning(
                    ValidationCodes.InvalidDefinition,
                    FormattableString.Invariant($"No NPC belongs to the faction '{enemy}' it attacks."),
                    source
                );
            }
        }

        Check(context, definition.LeashTiles >= 0, source, "the distance to give up after must not be negative");
        Check(
            context,
            definition.RareChancePerMille is >= 0 and <= 1000,
            source,
            "the rare chance must be 0 to 1000 per mille"
        );
        Check(
            context,
            definition.Rules.Length <= BehaviorRule.MaxRules,
            source,
            "an NPC holds at most 12 behaviour rules"
        );
        foreach (var rule in definition.Rules)
        {
            Check(
                context,
                Enum.IsDefined(rule.When) && Enum.IsDefined(rule.Do),
                source,
                "a behaviour rule is of an unknown kind"
            );
            Check(
                context,
                rule.Value >= 0 && rule.Amount >= 0 && rule.CooldownSeconds >= 0,
                source,
                "a behaviour rule number must not be negative"
            );
            Check(
                context,
                rule.Do is not (BehaviorDo.CastSpell or BehaviorDo.HealAlly) || rule.Spell is not null,
                source,
                "a behaviour rule that casts needs a spell"
            );
            Check(
                context,
                rule.Do != BehaviorDo.Summon
                    || (rule.Npc is not null && rule.Amount is >= 1 and <= BehaviorRule.MaxSummons),
                source,
                "a behaviour rule that summons needs a helper and an amount of 1 to 8"
            );
            Check(
                context,
                rule.Do != BehaviorDo.Say || !rule.Text.IsEmpty,
                source,
                "a behaviour rule that speaks needs a text"
            );
        }

        var known = new Dictionary<ContentId<LootTableDefinition>, LootUse>();
        long stacks = definition.Drops.Length;
        long steps = 0;
        foreach (var id in definition.LootTables)
        {
            if (context.Definitions.LootTables.TryGet(id, out var table))
            {
                var use = WorstUse(context, table, known);
                stacks = Cap(stacks + use.Stacks);
                steps = Cap(steps + use.Steps);
            }
        }

        if (stacks > LootRoller.MaxStacks || steps > LootRoller.MaxSteps)
        {
            context.Error(
                ValidationCodes.InvalidLootRange,
                FormattableString.Invariant(
                    $"One defeat can make {steps} picks and give {stacks} stacks; the limits are {LootRoller.MaxSteps} and {LootRoller.MaxStacks}."
                ),
                source
            );
        }

        foreach (var drop in definition.Drops)
        {
            if (drop.ChancePerMille is < 0 or > 1000)
            {
                context.Error(
                    ValidationCodes.InvalidLootChance,
                    FormattableString.Invariant(
                        $"The loot chance must be between 0 and 1000 per mille, but it is {drop.ChancePerMille}."
                    ),
                    source
                );
            }

            if (drop.MinAmount <= 0 || drop.MinAmount > drop.MaxAmount)
            {
                context.Error(
                    ValidationCodes.InvalidLootRange,
                    FormattableString.Invariant(
                        $"The loot amount range {drop.MinAmount}..{drop.MaxAmount} must be positive and non-empty."
                    ),
                    source
                );
            }
        }
    }

    private static void ValidateLootTable(ValidationContext context, LootTableDefinition table)
    {
        var source = ValidationSources.Definition("loot table", table.Id.Value);
        Check(context, table.Rolls is >= 0 and <= LootTableDefinition.MaxRolls, source, "the picks must be 0 to 20");
        Check(
            context,
            table.Entries.Length <= LootTableDefinition.MaxEntries,
            source,
            "a loot table holds at most 100 entries"
        );

        for (var index = 0; index < table.Entries.Length; index++)
        {
            var entry = table.Entries[index];
            ConditionRules.Validate(
                context,
                entry.Conditions,
                source,
                FormattableString.Invariant($"entries[{index}].conditions")
            );
            if (entry.ChancePerMille is < 0 or > 1000)
            {
                context.Error(
                    ValidationCodes.InvalidLootChance,
                    FormattableString.Invariant(
                        $"The loot chance must be between 0 and 1000 per mille, but it is {entry.ChancePerMille}."
                    ),
                    source
                );
            }

            if (entry.MinAmount <= 0 || entry.MinAmount > entry.MaxAmount)
            {
                context.Error(
                    ValidationCodes.InvalidLootRange,
                    FormattableString.Invariant(
                        $"The loot amount range {entry.MinAmount}..{entry.MaxAmount} must be positive and non-empty."
                    ),
                    source
                );
            }

            Check(context, entry.Weight >= 0, source, "a loot weight must not be negative");
            Check(
                context,
                entry.Item is null || entry.Table is null,
                source,
                "a loot entry gives an item or a table, not both"
            );
            if (entry.Weight == 0 && entry.ChancePerMille == 0)
            {
                context.Warning(
                    ValidationCodes.InvalidLootChance,
                    "A loot entry without a weight has a chance of zero, so it can never drop.",
                    source
                );
            }
        }

        var worst = WorstUse(context, table, []);
        if (worst.Loops)
        {
            context.Error(ValidationCodes.InvalidLootRange, "A loot table contains itself.", source);
        }
        else if (worst.Height > LootTableDefinition.MaxDepth)
        {
            context.Error(
                ValidationCodes.InvalidLootRange,
                FormattableString.Invariant($"Loot tables are nested more than {LootTableDefinition.MaxDepth} deep."),
                source
            );
        }
        else if (worst.Stacks > LootRoller.MaxStacks || worst.Steps > LootRoller.MaxSteps)
        {
            context.Error(
                ValidationCodes.InvalidLootRange,
                FormattableString.Invariant(
                    $"One use can make {worst.Steps} picks and give {worst.Stacks} stacks; the limits are {LootRoller.MaxSteps} and {LootRoller.MaxStacks}."
                ),
                source
            );
        }
    }

    // The most one use of a table can do, counted the way the roller spends its budget.
    private static LootUse WorstUse(
        ValidationContext context,
        LootTableDefinition table,
        Dictionary<ContentId<LootTableDefinition>, LootUse> known
    )
    {
        if (known.TryGetValue(table.Id, out var done))
        {
            return done;
        }

        // Reaching a table that is still being counted means it contains itself.
        known[table.Id] = new LootUse(0, 0, 0, Loops: true);

        long stacks = 0;
        long steps = 1;
        var height = 1;
        var loops = false;
        var weighted = new List<LootUse>();
        foreach (var entry in table.Entries)
        {
            var use = new LootUse(entry.Item is null ? 0 : 1, 0, 0, Loops: false);
            if (entry.Table is { } nested && context.Definitions.LootTables.TryGet(nested, out var inner))
            {
                use = WorstUse(context, inner, known);
                height = Math.Max(height, use.Height + 1);
                loops |= use.Loops;
            }

            if (entry.Weight > 0)
            {
                weighted.Add(use);
                continue;
            }

            stacks = Cap(stacks + use.Stacks);
            steps = Cap(steps + 1 + use.Steps);
        }

        var rolls = Math.Clamp(table.Rolls, 0, LootTableDefinition.MaxRolls);
        if (weighted.Count > 0)
        {
            stacks = Cap(
                stacks
                    + (
                        table.NoRepeats
                            ? weighted.Select(static use => use.Stacks).OrderDescending().Take(rolls).Sum()
                            : rolls * weighted.Max(static use => use.Stacks)
                    )
            );
            var picks = table.NoRepeats ? Math.Min(rolls, weighted.Count) : rolls;
            steps = Cap(
                steps
                    + (
                        table.NoRepeats
                            ? picks + weighted.Select(static use => use.Steps).OrderDescending().Take(picks).Sum()
                            : picks * (1 + weighted.Max(static use => use.Steps))
                    )
            );
        }

        return known[table.Id] = new LootUse(stacks, steps, height, loops);
    }

    private static long Cap(long value) => Math.Min(value, 1_000_000_000);

    private readonly record struct LootUse(long Stacks, long Steps, int Height, bool Loops);

    private static void ValidateShop(ValidationContext context, ShopDefinition definition)
    {
        var source = ValidationSources.Definition("shop", definition.Id.Value);

        Check(
            context,
            definition.OpenHour is >= 0 and <= 23 && definition.CloseHour is >= 0 and <= 23,
            source,
            "openHour and closeHour must be 0 to 23"
        );

        foreach (var entry in definition.Items)
        {
            if (entry.BuyPrice < 0 || entry.SellPrice < 0)
            {
                context.Error(
                    ValidationCodes.InvalidShopPrice,
                    FormattableString.Invariant(
                        $"The shop prices for '{entry.Item.Value:D}' must not be negative, but buy is {entry.BuyPrice} and sell is {entry.SellPrice}."
                    ),
                    source
                );
                continue;
            }

            if (entry.SellPrice > entry.BuyPrice)
            {
                context.Error(
                    ValidationCodes.InvalidShopPrice,
                    FormattableString.Invariant(
                        $"The sell price {entry.SellPrice} of '{entry.Item.Value:D}' exceeds the buy price {entry.BuyPrice}."
                    ),
                    source
                );
            }
        }
    }

    private static void ValidateRules(ValidationContext context)
    {
        var rules = context.Rules;

        ValidateMovement(context, rules.Movement);
        ValidateCombat(context, rules.Combat);
        ValidateVitals(context, rules.Vitals);
        ValidateProgression(context, rules.Progression);
        ValidateLoot(context, rules.Loot);
        ValidateShops(context, rules.Shops);
    }

    private static void ValidateMovement(ValidationContext context, MovementRules movement)
    {
        var source = ValidationSources.Rules("movement");

        Check(context, movement.WalkUnitsPerTick > 0, source, "the walk speed must be positive");
        Check(
            context,
            movement.RunUnitsPerTick >= movement.WalkUnitsPerTick,
            source,
            "the run speed must not be below the walk speed"
        );
        Check(
            context,
            movement.WalkUnitsPerTick <= WorldUnits.MaxSpeedPerTick
                && movement.RunUnitsPerTick <= WorldUnits.MaxSpeedPerTick,
            source,
            "the walk and run speeds must not exceed 16 tiles per tick"
        );
        Check(context, movement.DiagonalCostNumerator > 0, source, "the diagonal cost numerator must be positive");
        Check(context, movement.DiagonalCostDenominator > 0, source, "the diagonal cost denominator must be positive");
    }

    private static void ValidateCombat(ValidationContext context, CombatRules combat)
    {
        var source = ValidationSources.Rules("combat");

        Check(context, combat.BaseDamage >= 0, source, "the base damage must not be negative");
        Check(context, combat.DefenseScale >= 0, source, "the defense scale must not be negative");
        Check(
            context,
            combat.CriticalChancePerMille is >= 0 and <= 1000,
            source,
            "the critical chance must be between 0 and 1000 per mille"
        );
        Check(
            context,
            combat.CriticalMultiplierPerMille >= 1000,
            source,
            "the critical multiplier must be at least 1000 per mille"
        );
        Check(
            context,
            combat.AttackWindUpTicks >= 0 && combat.AttackRecoveryTicks >= 0,
            source,
            "the attack wind-up and recovery must not be negative"
        );
        Check(context, combat.AttackHitTicks >= 1, source, "the attack hit must be at least one tick");
        Check(
            context,
            (long)combat.AttackWindUpTicks + combat.AttackHitTicks + combat.AttackRecoveryTicks <= int.MaxValue,
            source,
            "the attack wind-up, hit and recovery must fit in a whole number of ticks"
        );
        Check(context, combat.AttackRangeTiles > 0, source, "the attack range must be positive");
        Check(context, Enum.IsDefined(combat.AttackShape), source, "the attack shape is not defined");
        Check(
            context,
            combat.AttackShape != WeaponShape.Projectile,
            source,
            "the attack shape in the rules must be target, arc, line or circle; only a weapon fires a shot"
        );

        FormulaError? error = null;
        Formula? damage = null;
        var parses = combat.DamageFormula is not { } formula || Formula.TryParse(formula, out damage, out error);
        Check(context, parses, source, $"the damage formula is invalid: {error?.Message}");
        foreach (var name in damage is null ? [] : FormulaNames.UnknownInDamage(damage))
        {
            Check(
                context,
                false,
                source,
                $"the damage formula reads '{name}', which nothing provides. Check the spelling"
            );
        }
    }

    private static void ValidateVitals(ValidationContext context, VitalsRules vitals)
    {
        var source = ValidationSources.Rules("vitals");

        Check(context, vitals.RegenIntervalTicks >= 0, source, "the regeneration interval must not be negative");
        Check(context, vitals.HpPerRegen >= 0, source, "the hit points per regeneration pass must not be negative");
        Check(context, vitals.MpPerRegen >= 0, source, "the magic points per regeneration pass must not be negative");
    }

    private static void ValidateProgression(ValidationContext context, ProgressionRules progression)
    {
        var source = ValidationSources.Rules("progression");

        Check(context, progression.BaseExperience > 0, source, "the base experience must be positive");
        Check(context, progression.ExperienceGrowthPerMille >= 0, source, "the experience growth must not be negative");
        Check(
            context,
            progression.MaxLevel is >= 1 and <= ProgressionRules.MaxSupportedLevel,
            source,
            "the maximum level must be between 1 and the supported maximum"
        );
        Check(context, progression.StatPointsPerLevel >= 0, source, "the stat points per level must not be negative");
        Check(
            context,
            progression.PartySharePercent is >= 0 and <= 100,
            source,
            "the party share percentage must be between 0 and 100"
        );
        Check(
            context,
            progression.LevelDifferenceScalePercent is >= 0 and <= 100,
            source,
            "the level difference scale must be between 0 and 100 percent"
        );
        Check(
            context,
            progression.ExperienceBonusPerMille is >= 0 and <= 100000,
            source,
            "the experience bonus must be between 0 and 100000 per mille"
        );
        Check(
            context,
            progression.PartyBonusPerMemberPerMille is >= 0 and <= 100000,
            source,
            "the party bonus must be between 0 and 100000 per mille"
        );
    }

    private static void ValidateLoot(ValidationContext context, LootRules loot)
    {
        Check(
            context,
            loot.GlobalChanceMultiplierPerMille >= 0,
            ValidationSources.Rules("loot"),
            "the global chance multiplier must not be negative"
        );
    }

    private static void ValidateShops(ValidationContext context, ShopRules shops)
    {
        var source = ValidationSources.Rules("shops");

        Check(context, shops.BuyMultiplierPerMille >= 0, source, "the buy multiplier must not be negative");
        Check(context, shops.SellMultiplierPerMille >= 0, source, "the sell multiplier must not be negative");
    }

    private static void Check(ValidationContext context, bool condition, string source, string requirement)
    {
        if (!condition)
        {
            context.Error(
                ValidationCodes.InvalidRules,
                FormattableString.Invariant($"Invalid game rule: {requirement}."),
                source
            );
        }
    }

    // Whether a material takes the item, by name or through its category.
    private static bool Uses(DefinitionSet definitions, RecipeMaterial material, ContentId<ItemDefinition> item) =>
        material.Item == item
        || (
            material.Category is { } category
            && definitions.Items.TryGet(item, out var made)
            && made.Category is { } own
            && ItemCategoryRules.IsSameOrDescendant(definitions, own, category)
        );
}
