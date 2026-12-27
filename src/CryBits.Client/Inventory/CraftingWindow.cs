using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Crafting;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Rendering.Views;

namespace CryBits.Client.Inventory;

/// <summary>The recipes of the open crafting place, what the chosen one needs, and making it.</summary>
public sealed class CraftingWindow : ClientWindow
{
    private static readonly LookTint Enough = new(90, 170, 90, 255);
    private static readonly LookTint Short = new(190, 70, 60, 255);

    private readonly ItemGrids _grids;
    private ContentId<RecipeDefinition> _selected;
    private bool _anywhere;
    private int _count = 1;
    private (CraftingJob Job, long Progress) _stamp;

    /// <summary>Creates the window.</summary>
    public CraftingWindow(ScreenContext context)
        : base(context) => _grids = ItemGrids.Of(context);

    private CraftingState State => Context.Game.Crafting;

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => State.Current is not null || _anywhere;
        set
        {
            if (value)
            {
                // Without a crafting place there is only something to show when a recipe needs none.
                _anywhere = Context.Content.Definitions.Recipes.Items.Any(static recipe => recipe.Station is null);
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
    public override void Update()
    {
        // A crafting place takes over from the window opened anywhere, so walking away closes it.
        if (State.Current is not null)
        {
            _anywhere = false;
        }

        var job = State.Job;
        var now = job.IsWorking ? Progress(job) : 0;
        if (IsOpen && _stamp != (job, now))
        {
            _stamp = (job, now);
            Context.Changed();
        }
    }

    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Items;

    /// <inheritdoc />
    public override void Bind(InterfaceBindings b)
    {
        b.Flags["window.crafting"] = () => IsOpen;
        b.Actions["rpg.close_crafting"] = () => IsOpen = false;
        b.Actions["rpg.toggle_crafting"] = () => IsOpen = !IsOpen;
        b.Actions["rpg.craft"] = () =>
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
        b.Actions["rpg.craft_less"] = () => Count(_count - 1);
        b.Actions["rpg.craft_more"] = () => Count(_count + 1);
        b.Values["crafting.title"] = Title;
        b.Values["crafting.chosen"] = () => Chosen() is { } recipe
            ? Context.Texts.Text(recipe.Name)
            : Context.Texts.Local("ui.crafting.none", "Nothing is made here.");
        b.Values["crafting.make"] = () => State.Job.IsWorking
            ? Context.Texts.Local("ui.crafting.stop", "Stop")
            : Wanted() > 1
                ? Context.Texts.Format("ui.crafting.make_many", "Make {0}", Wanted())
                : Context.Texts.Local("ui.crafting.make", "Make");
        b.Values["crafting.less"] = static () => "-";
        b.Values["crafting.more"] = static () => "+";
        b.Lists[ItemGridNames.Recipes] = Recipes;
        b.Lists["crafting.materials"] = Materials;
        _grids.Declare(b, ItemGridNames.Recipes, ItemGridKind.Crafting, "crafting",
            () => Context.Texts.Local("ui.crafting.hint", "Click to choose, click again to make."));
    }

    // At a crafting place its recipes and those needing none; away from one, only the latter.
    private IReadOnlyList<RecipeDefinition> Listed() =>
        IsOpen
            ? [.. Context.Content.Definitions.Recipes.Items
                .Where(recipe => recipe.Station is null || recipe.Station == State.Current)
                .OrderBy(recipe => Context.Texts.Text(recipe.Name), StringComparer.CurrentCulture)]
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

    // What the server would take from: a slot offered in a trade is not there to use.
    private int Held(ContentId<ItemDefinition> item)
    {
        long total = 0;
        if (Context.Self?.Inventory is { } inventory)
        {
            for (var index = 0; index < inventory.Slots.Length; index++)
            {
                InventorySlotView slot = inventory[index];
                if (!slot.IsEmpty && slot.Item == item && !State.IsOffered(index))
                {
                    total += slot.Amount;
                }
            }
        }

        return (int)Math.Min(total, int.MaxValue);
    }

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
    private int Affordable(RecipeDefinition recipe) =>
        recipe.Ingredients.GroupBy(static part => part.Item)
            .Select(parts => Held(parts.Key) / Math.Max(1L, parts.Sum(static part => (long)part.Amount)))
            .DefaultIfEmpty(CraftRecipe.MaxCount)
            .Min(static times => (int)Math.Min(times, CraftRecipe.MaxCount));

    private bool HasTool(RecipeDefinition recipe, RecipeItem tool) =>
        Wears(tool)
        || Held(tool.Item) - recipe.Ingredients.Where(part => part.Item == tool.Item).Sum(static part => (long)part.Amount)
            >= tool.Amount;

    private bool CanMake(RecipeDefinition recipe) =>
        Skilled(recipe) && !State.IsLocked(recipe.Id) && Affordable(recipe) > 0 && recipe.Tools.All(tool => HasTool(recipe, tool));

    private bool Skilled(RecipeDefinition recipe) =>
        recipe.Profession is not { } trade
        || recipe.ProfessionLevel <= 1
        || (Context.Content.Definitions.Professions.TryGet(trade, out var profession)
            && State.Practice(profession).Level >= recipe.ProfessionLevel);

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
            100);

    private IReadOnlyList<ListEntry> Recipes()
    {
        var chosen = Chosen();
        var rows = new List<ListEntry>();
        foreach (var recipe in Listed())
        {
            if (recipe.Results.IsEmpty
                || !Context.Content.Definitions.Items.TryGet(recipe.Results[0].Item, out var result))
            {
                continue;
            }

            var at = recipe;
            var selected = recipe.Id == chosen?.Id;
            var tooltip = string.Join('\n', new[] { Context.Texts.Text(recipe.Name) }
                .Concat(recipe.Ingredients.Select(Line))
                .Concat(recipe.Tools.Select(tool => Context.Texts.Format("ui.crafting.tool", "Tool: {0}", Context.Names.Item(tool.Item))))
                .Concat(recipe.Results.Select(part => Context.Texts.Format(
                    "ui.crafting.gives", "Gives {0} x{1}", Context.Names.Item(part.Item), part.Amount))));
            rows.Add(new ListEntry(
                Context.Texts.Text(recipe.Name),
                () => Choose(at),
                new ItemSlot(
                    result.Icon,
                    selected ? ">" : CanMake(recipe) ? string.Empty : "!",
                    tooltip,
                    ItemLooks.Rarity(Context.Content, result),
                    Accent: selected ? new LookTint(255, 215, 90, 255) : ItemLooks.Tint(Context.Content, result))));
        }

        return rows;
    }

    // Said in words as well as in colour.
    private string Line(RecipeItem part)
    {
        var held = Held(part.Item);
        var name = Context.Names.Item(part.Item);
        return held >= part.Amount
            ? Context.Texts.Format("ui.crafting.material", "{0}: have {1}, need {2}", name, held, part.Amount)
            : Context.Texts.Format("ui.crafting.material_missing", "{0}: have {1}, need {2} (missing)", name, held, part.Amount);
    }

    // What is running, then what the chosen recipe needs.
    private IReadOnlyList<ListEntry> Materials()
    {
        var rows = new List<ListEntry>();
        var job = State.Job;
        if (job.IsWorking && Context.Content.Definitions.Recipes.TryGet(job.Recipe, out var running))
        {
            rows.Add(Row(
                Context.Texts.Format("ui.crafting.working", "Making {0}: {1} left", Context.Texts.Text(running.Name), job.Remaining),
                Progress(job),
                Enough));
        }

        if (Chosen() is not { } recipe)
        {
            return rows;
        }

        if (recipe.Profession is { } trade && Context.Content.Definitions.Professions.TryGet(trade, out var profession))
        {
            var (level, into, step) = State.Practice(profession);
            var name = Context.Texts.Text(profession.Name);
            rows.Add(Row(
                Skilled(recipe)
                    ? Context.Texts.Format("ui.profession.level", "{0} level {1}", name, level)
                    : Context.Texts.Format(
                        "ui.profession.needs", "{0} level {1}, needs {2} (missing)", name, level, recipe.ProfessionLevel),
                step > 0 ? into * 100d / step : 100,
                Skilled(recipe) ? Enough : Short));
        }

        if (State.IsLocked(recipe.Id))
        {
            rows.Add(Row(Context.Texts.Local("ui.crafting.locked", "You do not meet the requirements (missing)"), 100, Short));
        }

        foreach (var part in recipe.Ingredients)
        {
            var held = Held(part.Item);
            rows.Add(Row(Line(part), held * 100d / Math.Max(1, part.Amount), held >= part.Amount ? Enough : Short));
        }

        foreach (var tool in recipe.Tools)
        {
            var has = HasTool(recipe, tool);
            var name = Context.Names.Item(tool.Item);
            rows.Add(Row(
                has
                    ? Context.Texts.Format("ui.crafting.tool", "Tool: {0}", name)
                    : Context.Texts.Format("ui.crafting.tool_missing", "Tool: {0} (missing)", name),
                100,
                has ? Enough : Short));
        }

        if (recipe.Chance < 100)
        {
            rows.Add(Row(
                recipe.KeepOnFailure
                    ? Context.Texts.Format("ui.crafting.chance_keep", "Chance {0}%, materials kept on failure", recipe.Chance)
                    : Context.Texts.Format("ui.crafting.chance", "Chance {0}%, materials lost on failure", recipe.Chance),
                recipe.Chance,
                Enough));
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
        Context.Changed();
    }

    private void Make(RecipeDefinition recipe)
    {
        if (!CanMake(recipe))
        {
            _grids.Say(ItemGridKind.Crafting, !Skilled(recipe)
                ? Context.Texts.Local("ui.refusal.profession_too_low", "Your profession level is too low for that.")
                : State.IsLocked(recipe.Id)
                ? Context.Texts.Local("ui.crafting.locked", "You do not meet the requirements (missing)")
                : Affordable(recipe) == 0
                ? Context.Texts.Local("ui.refusal.missing_ingredients", "You do not have the materials for that.")
                : Context.Texts.Local("ui.refusal.missing_tool", "You do not have the tool for that."));
            Context.Changed();
            return;
        }

        var command = new CraftRecipe(recipe.Id, Wanted());
        if (recipe.CraftTicks > 0)
        {
            // The bag only changes when the time is up; the progress bar is the answer until then.
            _ = Context.Requests.Run(async () => await Context.Session.Commands.SendModuleCommandAsync(command));
        }
        else
        {
            _grids.Send(
                [ItemGridKind.Crafting, ItemGridKind.Inventory],
                () => Context.Session.Commands.SendModuleCommandAsync(command));
        }
    }
}
