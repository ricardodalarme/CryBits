using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Items;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;
using Gum.Forms.Controls;
using Microsoft.Xna.Framework.Input;

namespace CryBits.Client.Crafting;

/// <summary>The recipes of the open crafting place, what the chosen one needs, and making it.</summary>
public sealed class CraftingWindow : ClientWindow
{
    private static readonly LookTint Enough = new(90, 170, 90, 255);
    private static readonly LookTint Short = new(190, 70, 60, 255);

    private readonly ItemGrids _grids;
    private ContentId<RecipeDefinition> _selected;
    private bool _anywhere;
    private bool _ready;
    private bool _wasTyping;
    private string _search = string.Empty;
    private TextBox? _box;
    private int _count = 1;
    private (CraftingJob Job, long Progress, int Learned) _stamp;

    /// <summary>Creates the window.</summary>
    public CraftingWindow(ScreenContext context)
        : base(context)
    {
        _grids = ItemGrids.Of(context);
    }

    private CraftingState State => Context.State<CraftingState>();

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => State.Current is not null || _anywhere;
        set
        {
            if (value)
            {
                // Without a crafting place there is only something to show when a recipe needs none.
                _anywhere = Context.Content.Definitions.Recipes.Items.Any(recipe =>
                    recipe.Station is null && State.Knows(recipe)
                );
                if (_anywhere)
                {
                    State.Check();
                }
            }
            else if (IsOpen)
            {
                _anywhere = false;
                State.Leave();
            }

            Context.Changed();
        }
    }

    /// <inheritdoc />
    public override InputAction ToggleAction => InputAction.Crafting;

    /// <inheritdoc />
    public override void Shown(string screen, GumInterface ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        _box = screen == "Hud" && ui.ElementOrNull("CraftingSearch") is not null ? ui.TextBox("CraftingSearch") : null;
    }

    /// <inheritdoc />
    public override bool ReadCapturedKeys(ScreenKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);

        // A box the player is typing in keeps every key. It gives up the focus on Enter before this runs, and
        // that Enter must not also open the chat.
        if (!IsOpen || _box is not { } box || !(box.IsFocused || _wasTyping))
        {
            return false;
        }

        if (keys.Pressed(Keys.Escape) || keys.Pressed(Keys.Enter))
        {
            box.IsFocused = false;
            _wasTyping = false;
            return true;
        }

        return box.IsFocused;
    }

    /// <inheritdoc />
    public override void Update()
    {
        // A crafting place takes over from the window opened anywhere, so walking away closes it.
        if (State.Current is not null)
        {
            _anywhere = false;
        }

        ReadSearch();
        if (!IsOpen)
        {
            return;
        }

        var job = State.Job;
        var now = job.IsWorking ? Progress(job) : 0;
        var learned = State.Learned.Count;
        if (_stamp != (job, now, learned))
        {
            _stamp = (job, now, learned);
            Context.Changed();
        }
    }

    // The box holds the search only while the window is open.
    private void ReadSearch()
    {
        if (_box is not { } box)
        {
            return;
        }

        _wasTyping = box.IsFocused;
        if (!IsOpen)
        {
            box.IsFocused = false;
            box.Text = _search = string.Empty;
        }
        else if ((box.Text ?? string.Empty) is var typed && typed != _search)
        {
            _search = typed;
            Context.Changed();
        }
    }

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Items;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.crafting"] = () => IsOpen;
        bindings.Actions["rpg.close_crafting"] = () => IsOpen = false;
        bindings.Actions["rpg.toggle_crafting"] = () => IsOpen = !IsOpen;
        bindings.Actions["rpg.craft"] = () =>
        {
            if (State.Job.IsWorking)
            {
                State.Stop();
            }
            else if (Chosen() is { } recipe)
            {
                Make(recipe);
            }
        };
        bindings.Actions["rpg.craft_less"] = () => Count(_count - 1);
        bindings.Actions["rpg.craft_more"] = () => Count(_count + 1);
        bindings.Values["crafting.title"] = Title;
        bindings.Values["crafting.chosen"] = () =>
            Chosen() is { } recipe ? Context.Texts.Text(recipe.Name)
            : _search.Trim().Length > 0 || _ready ? Context.Texts.Local("ui.crafting.no_match", "No recipe matches.")
            : Context.Texts.Local("ui.crafting.none", "Nothing is made here.");
        bindings.Values["crafting.make"] = () =>
            State.Job.IsWorking ? Context.Texts.Local("ui.crafting.stop", "Stop")
            : Wanted() > 1 ? Context.Texts.Format("ui.crafting.make_many", "Make {0}", Wanted())
            : Context.Texts.Local("ui.crafting.make", "Make");
        bindings.Actions["rpg.craft_ready"] = () =>
        {
            _ready = !_ready;
            Context.Changed();
        };
        bindings.Values["crafting.ready"] = () =>
            _ready
                ? Context.Texts.Local("ui.crafting.ready_only", "Can make now")
                : Context.Texts.Local("ui.crafting.all", "All recipes");
        bindings.Values["crafting.search"] = () => Context.Texts.Local("ui.crafting.search", "Search recipes");
        bindings.Values["crafting.less"] = static () => "-";
        bindings.Values["crafting.more"] = static () => "+";
        bindings.Lists[ItemGridNames.Recipes] = Recipes;
        bindings.Lists["crafting.materials"] = Materials;
        _grids.Declare(bindings, ItemGridNames.Recipes, ItemGridKind.Crafting, "crafting", () =>
            Context.Texts.Local("ui.crafting.hint", "Click to choose, click again to make.")
        );
    }

    // At a crafting place its recipes and those needing none; away from one, only the latter.
    private IReadOnlyList<RecipeDefinition> Listed() =>
        IsOpen
            ?
            [
                .. Context
                    .Content.Definitions.Recipes.Items.Where(recipe =>
                        (recipe.Station is null || recipe.Station == State.Current)
                        && State.Knows(recipe)
                        && Found(recipe)
                        && (!_ready || CanMake(recipe))
                    )
                    .OrderBy(recipe => Context.Texts.Text(recipe.Name), StringComparer.CurrentCulture),
            ]
            : [];

    private RecipeDefinition? Chosen()
    {
        var listed = Listed();
        return listed.FirstOrDefault(recipe => recipe.Id == _selected) ?? (listed.Count > 0 ? listed[0] : null);
    }

    private string Title() =>
        State.Current is { } id && Context.Content.Definitions.CraftingStations.TryGet(id, out var station)
            ? Context.Texts.Text(station.Name)
            : Context.Texts.Local("ui.crafting.title", "Crafting");

    // The search looks at the recipe's name and at the names of what it gives.
    private bool Found(RecipeDefinition recipe)
    {
        var search = _search.Trim();
        return search.Length == 0
            || Context.Texts.Text(recipe.Name).Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || recipe.Results.Any(part =>
                Context.Names.Item(part.Item).Contains(search, StringComparison.CurrentCultureIgnoreCase)
            );
    }

    // What the server would take from: a slot offered in a trade is not there to use.
    private ItemStack[] Usable()
    {
        var usable = new ItemStack[InventoryState.Capacity];
        if (Context.Self?.Inventory is { } inventory)
        {
            for (var index = 0; index < inventory.Slots.Length && index < usable.Length; index++)
            {
                var slot = inventory[index];
                if (!slot.IsEmpty && !State.IsOffered(index))
                {
                    usable[index] = new ItemStack(slot.Item, slot.Amount);
                }
            }
        }

        return usable;
    }

    private static int Total(ItemStack[] bag, Func<ContentId<ItemDefinition>, bool> wanted) =>
        (int)Math.Min(bag.Sum(stack => !stack.IsEmpty && wanted(stack.Item) ? (long)stack.Amount : 0), int.MaxValue);

    private bool Wears(RecipeItem tool)
    {
        if (tool.Amount == 1 && Context.Self is { } self)
        {
            foreach (var worn in self.Get<EquipmentState>().Slots)
            {
                if (worn.Item == tool.Item)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // How many the materials in the bag are enough for.
    private int Affordable(RecipeDefinition recipe)
    {
        var bag = Usable();
        var (least, most) = (0, CraftRecipe.MaxCount);
        while (least < most)
        {
            var times = (least + most + 1) / 2;
            if (MaterialPicking.Take(Context.Content.Definitions, recipe, (ItemStack[])bag.Clone(), times, default))
            {
                least = times;
            }
            else
            {
                most = times - 1;
            }
        }

        return least;
    }

    // A tool is looked for in what the materials of one leave, as the server does.
    private bool HasTool(RecipeDefinition recipe, RecipeItem tool)
    {
        if (Wears(tool))
        {
            return true;
        }

        var left = Usable();
        _ = MaterialPicking.Take(Context.Content.Definitions, recipe, left, 1, default);
        return Total(left, item => item == tool.Item) >= tool.Amount;
    }

    private bool CanMake(RecipeDefinition recipe) =>
        Skilled(recipe)
        && !State.IsLocked(recipe.Id)
        && Affordable(recipe) > 0
        && recipe.Tools.All(tool => HasTool(recipe, tool));

    private bool Skilled(RecipeDefinition recipe) =>
        recipe.Profession is not { } trade
        || recipe.ProfessionLevel <= 1
        || (
            Context.Content.Definitions.Professions.TryGet(trade, out var profession)
            && State.Practice(profession).Level >= recipe.ProfessionLevel
        );

    // The number asked for, never more than the bag is enough for now.
    private int Wanted() => Math.Clamp(_count, 1, Chosen() is { } recipe ? Math.Max(1, Affordable(recipe)) : 1);

    private void Count(int count)
    {
        _count = count;
        _count = Wanted();
        Context.Changed();
    }

    // How far the running one is, from 0 to 100.
    private long Progress(CraftingJob job) =>
        Math.Clamp(
            ((long)Context.World.LastServerTick - job.StartTick) * 100 / Math.Max(1, job.FinishTick - job.StartTick),
            0,
            100
        );

    private List<ListEntry> Recipes()
    {
        var chosen = Chosen();
        var rows = new List<ListEntry>();
        foreach (var recipe in Listed())
        {
            if (
                recipe.Results.IsEmpty
                || !Context.Content.Definitions.Items.TryGet(recipe.Results[0].Item, out var result)
            )
            {
                continue;
            }

            var at = recipe;
            var selected = recipe.Id == chosen?.Id;
            var tooltip = string.Join(
                '\n',
                new[] { Context.Texts.Text(recipe.Name) }
                    .Concat(
                        recipe.Ingredients.Select(part =>
                            Context.Texts.Format("ui.crafting.takes", "Uses {0} x{1}", Material(part), part.Amount)
                        )
                    )
                    .Concat(
                        recipe.Tools.Select(tool =>
                            Context.Texts.Format("ui.crafting.tool", "Tool: {0}", Context.Names.Item(tool.Item))
                        )
                    )
                    .Concat(
                        recipe.Results.Select(part =>
                            Context.Texts.Format(
                                "ui.crafting.gives",
                                "Gives {0} x{1}",
                                Context.Names.Item(part.Item),
                                part.Amount
                            )
                        )
                    )
            );
            rows.Add(
                new ListEntry(
                    Context.Texts.Text(recipe.Name),
                    () => Choose(at),
                    new ItemSlot(
                        result.Icon,
                        selected ? ">"
                            : CanMake(recipe) ? string.Empty
                            : "!",
                        tooltip,
                        ItemLooks.Rarity(Context.Content, result),
                        Accent: selected ? new LookTint(255, 215, 90, 255) : ItemLooks.Tint(Context.Content, result)
                    )
                )
            );
        }

        return rows;
    }

    private string Material(RecipeMaterial part) =>
        part.Item is { } item ? Context.Names.Item(item)
        : part.Category is { } id && Context.Content.Definitions.ItemCategories.TryGet(id, out var category)
            ? Context.Texts.Format("ui.crafting.any", "Any {0}", Context.Texts.Text(category.Name))
        : "?";

    // Said in words as well as in colour.
    private ListEntry Needed(RecipeMaterial part, long missing)
    {
        var held = Total(Usable(), item => MaterialPicking.Matches(Context.Content.Definitions, part, item));
        var text =
            missing == 0
                ? Context.Texts.Format(
                    "ui.crafting.material",
                    "{0}: have {1}, need {2}",
                    Material(part),
                    held,
                    part.Amount
                )
                : Context.Texts.Format(
                    "ui.crafting.material_missing",
                    "{0}: have {1}, need {2} (missing)",
                    Material(part),
                    held,
                    part.Amount
                );
        return Row(text, (part.Amount - missing) * 100d / Math.Max(1, part.Amount), missing == 0 ? Enough : Short);
    }

    // What is running, then what the chosen recipe needs.
    private List<ListEntry> Materials()
    {
        var rows = new List<ListEntry>();
        var job = State.Job;
        if (job.IsWorking && Context.Content.Definitions.Recipes.TryGet(job.Recipe, out var running))
        {
            rows.Add(
                Row(
                    Context.Texts.Format(
                        "ui.crafting.working",
                        "Making {0}: {1} left",
                        Context.Texts.Text(running.Name),
                        job.Remaining
                    ),
                    Progress(job),
                    Enough
                )
            );
        }

        if (Chosen() is not { } recipe)
        {
            return rows;
        }

        if (recipe.Profession is { } trade && Context.Content.Definitions.Professions.TryGet(trade, out var profession))
        {
            var (level, into, step) = State.Practice(profession);
            var name = Context.Texts.Text(profession.Name);
            rows.Add(
                Row(
                    Skilled(recipe)
                        ? Context.Texts.Format("ui.profession.level", "{0} level {1}", name, level)
                        : Context.Texts.Format(
                            "ui.profession.needs",
                            "{0} level {1}, needs {2} (missing)",
                            name,
                            level,
                            recipe.ProfessionLevel
                        ),
                    step > 0 ? into * 100d / step : 100,
                    Skilled(recipe) ? Enough : Short
                )
            );
        }

        if (State.IsLocked(recipe.Id))
        {
            rows.Add(
                Row(Context.Texts.Local("ui.crafting.locked", "You do not meet the requirements (missing)"), 100, Short)
            );
        }

        var missing = new long[recipe.Ingredients.Length];
        _ = MaterialPicking.Take(Context.Content.Definitions, recipe, Usable(), 1, missing);
        for (var index = 0; index < recipe.Ingredients.Length; index++)
        {
            rows.Add(Needed(recipe.Ingredients[index], missing[index]));
        }

        foreach (var tool in recipe.Tools)
        {
            var has = HasTool(recipe, tool);
            var name = Context.Names.Item(tool.Item);
            rows.Add(
                Row(
                    has
                        ? Context.Texts.Format("ui.crafting.tool", "Tool: {0}", name)
                        : Context.Texts.Format("ui.crafting.tool_missing", "Tool: {0} (missing)", name),
                    100,
                    has ? Enough : Short
                )
            );
        }

        if (recipe.Chance < 100)
        {
            rows.Add(
                Row(
                    recipe.KeepOnFailure
                        ? Context.Texts.Format(
                            "ui.crafting.chance_keep",
                            "Chance {0}%, materials kept on failure",
                            recipe.Chance
                        )
                        : Context.Texts.Format(
                            "ui.crafting.chance",
                            "Chance {0}%, materials lost on failure",
                            recipe.Chance
                        ),
                    recipe.Chance,
                    Enough
                )
            );
        }

        return rows;
    }

    private static ListEntry Row(string text, double percent, LookTint color) =>
        new(text, static () => { }, Bar: new ListBar(Math.Min(100d, percent), color));

    private void Choose(RecipeDefinition recipe)
    {
        if (Chosen()?.Id == recipe.Id && _selected == recipe.Id)
        {
            Make(recipe);
            return;
        }

        _selected = recipe.Id;
        _count = 1;
        // What was said about the recipe chosen before does not hold for this one.
        _grids.Say(ItemGridKind.Crafting, string.Empty);
        Context.Changed();
    }

    private void Make(RecipeDefinition recipe)
    {
        if (!CanMake(recipe))
        {
            _grids.Say(
                ItemGridKind.Crafting,
                !Skilled(recipe)
                        ? Context.Texts.Local(
                            "ui.refusal.profession_too_low",
                            "Your profession level is too low for that."
                        )
                    : State.IsLocked(recipe.Id)
                        ? Context.Texts.Local("ui.crafting.locked", "You do not meet the requirements (missing)")
                    : Affordable(recipe) == 0
                        ? Context.Texts.Local(
                            "ui.refusal.missing_ingredients",
                            "You do not have the materials for that."
                        )
                    : Context.Texts.Local("ui.refusal.missing_tool", "You do not have the tool for that.")
            );
            Context.Changed();
            return;
        }

        _grids.Say(ItemGridKind.Crafting, string.Empty);
        var command = new CraftRecipe(recipe.Id, Wanted());
        if (recipe.CraftTicks > 0)
        {
            // The bag only changes when the time is up; the progress bar is the answer until then.
            _ = Context.Requests.Run(async () => await Context.Session.Commands.SendModuleCommandAsync(command));
        }
        else
        {
            _grids.Send([ItemGridKind.Crafting, ItemGridKind.Inventory], () =>
                Context.Session.Commands.SendModuleCommandAsync(command)
            );
        }
    }
}
