using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// The typed NPC form.
/// </summary>
/// <remarks>
/// The sprite is an asset reference, the shop is a phantom-typed shop reference, and the dialogue is a
/// localization key. The loot table has no inline editor yet, so the form preserves the loaded drops
/// instead of replacing the definition with an empty table.
/// </remarks>
public sealed class NpcDefinitionFormViewModel : ViewModelBase
{
    private ContentId<NpcDefinition> _id = ContentId<NpcDefinition>.Empty;
    private string _name = string.Empty;
    private LocalizationKey? _nameKey;
    private string _description = string.Empty;
    private LocalizationKey? _descriptionKey;
    private string _dialogue = string.Empty;
    private LocalizationKey? _dialogueKey;
    private NpcBehavior _behavior = NpcBehavior.Idle;
    private int _strength;
    private int _endurance;
    private int _intelligence;
    private int _agility;
    private int _will;
    private int _hp;
    private int _mp;
    private int _maxHp;
    private int _maxMp;
    private int _aggroRangeTiles;
    private int _movementSpeed;
    private long _experienceReward;
    private int _respawnSeconds;
    private bool _isNew = true;
    private ImmutableArray<DefinitionFormIssue> _issues = [];
    private static readonly ImmutableArray<NpcBehavior> BehaviorChoices =
        [NpcBehavior.Idle, NpcBehavior.Wander, NpcBehavior.Aggressive, NpcBehavior.Flee];

    /// <summary>Creates the NPC form.</summary>
    public NpcDefinitionFormViewModel()
    {
        Sprite = new AssetReferencePicker("Sprite");
        Shop = new DefinitionReferencePicker<ShopDefinition>("Shop", allowsNone: true);
        Conversation = new DefinitionReferencePicker<DialogueDefinition>("Conversation", allowsNone: true);
    }

    /// <summary>The behaviors the behavior picker offers.</summary>
    public IReadOnlyList<NpcBehavior> Behaviors => BehaviorChoices;

    /// <summary>The identity the form edits.</summary>
    public ContentId<NpcDefinition> Id => _id;

    /// <summary>Whether the definition does not exist in the draft yet.</summary>
    public bool IsNew => _isNew;

    /// <summary>The identity text.</summary>
    public string IdText => _id.Value.ToString("D");

    /// <summary>The texts of the form.</summary>
    public FormText Text { get; } = new();

    /// <summary>The display name.</summary>
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    /// <summary>The description, or empty.</summary>
    public string Description
    {
        get => _description;
        set => SetProperty(ref _description, value);
    }

    /// <summary>The NPC sprite picker.</summary>
    public AssetReferencePicker Sprite { get; }

    /// <summary>The decision policy.</summary>
    public NpcBehavior Behavior
    {
        get => _behavior;
        set => SetProperty(ref _behavior, value);
    }

    /// <summary>The strength attribute.</summary>
    public int Strength
    {
        get => _strength;
        set => SetProperty(ref _strength, value);
    }

    /// <summary>The endurance attribute.</summary>
    public int Endurance
    {
        get => _endurance;
        set => SetProperty(ref _endurance, value);
    }

    /// <summary>The intelligence attribute.</summary>
    public int Intelligence
    {
        get => _intelligence;
        set => SetProperty(ref _intelligence, value);
    }

    /// <summary>The agility attribute.</summary>
    public int Agility
    {
        get => _agility;
        set => SetProperty(ref _agility, value);
    }

    /// <summary>The will attribute.</summary>
    public int Will
    {
        get => _will;
        set => SetProperty(ref _will, value);
    }

    /// <summary>The initial hit points.</summary>
    public int Hp
    {
        get => _hp;
        set => SetProperty(ref _hp, value);
    }

    /// <summary>The initial magic points.</summary>
    public int Mp
    {
        get => _mp;
        set => SetProperty(ref _mp, value);
    }

    /// <summary>The maximum hit points.</summary>
    public int MaxHp
    {
        get => _maxHp;
        set => SetProperty(ref _maxHp, value);
    }

    /// <summary>The maximum magic points.</summary>
    public int MaxMp
    {
        get => _maxMp;
        set => SetProperty(ref _maxMp, value);
    }

    /// <summary>The distance in tiles at which the NPC notices a character.</summary>
    public int AggroRangeTiles
    {
        get => _aggroRangeTiles;
        set => SetProperty(ref _aggroRangeTiles, value);
    }

    /// <summary>The movement speed in world units per tick.</summary>
    public int MovementSpeed
    {
        get => _movementSpeed;
        set => SetProperty(ref _movementSpeed, value);
    }

    /// <summary>The experience reward granted on defeat.</summary>
    public long ExperienceReward
    {
        get => _experienceReward;
        set => SetProperty(ref _experienceReward, value);
    }

    /// <summary>The dialogue localization key, or empty when the NPC has no dialogue.</summary>
    public string Dialogue
    {
        get => _dialogue;
        set => SetProperty(ref _dialogue, value);
    }

    /// <summary>The conversation picker.</summary>
    public DefinitionReferencePicker<DialogueDefinition> Conversation { get; }

    /// <summary>The shop picker.</summary>
    public DefinitionReferencePicker<ShopDefinition> Shop { get; }

    /// <summary>The delay in seconds before the NPC respawns.</summary>
    public int RespawnSeconds
    {
        get => _respawnSeconds;
        set => SetProperty(ref _respawnSeconds, value);
    }

    /// <summary>The number of authored loot entries, preserved while the array editor is absent.</summary>
    public int DropCount => Loot.Rows.Count;

    /// <summary>The loot table: item, chance per thousand, smallest and largest amount.</summary>
    public ItemRowList Loot { get; } = new(first: 1000, second: 1, third: 1);

    /// <summary>The form issues of the last load or build attempt.</summary>
    public ImmutableArray<DefinitionFormIssue> Issues => _issues;

    /// <summary>Loads a definition, or starts a new one when <paramref name="definition"/> is <see langword="null"/>.</summary>
    /// <param name="definition">The definition to edit, or <see langword="null"/> for a new one.</param>
    /// <param name="draft">The draft snapshot that supplies the picker catalogs.</param>
    /// <exception cref="ArgumentNullException"><paramref name="draft"/> is <see langword="null"/>.</exception>
    public void Load(NpcDefinition? definition, ContentSnapshot draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        Sprite.Load(draft.Assets);
        Loot.Load(
            draft,
            (definition?.Drops ?? []).Select(static drop => (drop.Item, drop.ChancePerMille, drop.MinAmount, drop.MaxAmount)));
        Shop.Load(draft.Definitions.Shops, draft.Localization);
        Shop.Select(definition?.Shop);
        Conversation.Load(draft.Definitions.Get<DialogueDefinition>(), draft.Localization);
        Conversation.Select(definition?.Conversation);

        Text.Load(draft.Localization);
        _nameKey = definition?.Name;
        _descriptionKey = definition?.Description;
        _dialogueKey = definition?.Dialogue;
        if (definition is null)
        {
            _id = ContentId<NpcDefinition>.New();
            _isNew = true;
            Name = string.Empty;
            Description = string.Empty;
            Dialogue = string.Empty;
            Sprite.Select(null);
            Behavior = NpcBehavior.Idle;
            Strength = 0;
            Endurance = 0;
            Intelligence = 0;
            Agility = 0;
            Will = 0;
            Hp = 1;
            Mp = 0;
            MaxHp = 1;
            MaxMp = 0;
            AggroRangeTiles = 0;
            MovementSpeed = 1;
            ExperienceReward = 0;
            RespawnSeconds = 0;
        }
        else
        {
            _id = definition.Id;
            _isNew = false;
            Name = Text.Read(definition.Name);
            Description = Text.Read(definition.Description);
            Dialogue = Text.Read(definition.Dialogue);
            Sprite.Select(definition.Sprite);
            Behavior = definition.Behavior;
            Strength = definition.Stats.Strength;
            Endurance = definition.Stats.Endurance;
            Intelligence = definition.Stats.Intelligence;
            Agility = definition.Stats.Agility;
            Will = definition.Stats.Will;
            Hp = definition.Vitals.Hp;
            Mp = definition.Vitals.Mp;
            MaxHp = definition.Vitals.MaxHp;
            MaxMp = definition.Vitals.MaxMp;
            AggroRangeTiles = definition.AggroRangeTiles;
            MovementSpeed = definition.MovementSpeed;
            ExperienceReward = definition.ExperienceReward;
            RespawnSeconds = definition.RespawnSeconds;
        }

        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(IdText));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(DropCount));
        ClearIssues();
    }

    /// <summary>Builds the immutable definition from the form values.</summary>
    /// <param name="definition">The built definition when the form is complete.</param>
    /// <param name="issues">The form issues that blocked the build.</param>
    /// <returns><see langword="true"/> when the form produced a definition.</returns>
    public bool TryBuild(out NpcDefinition? definition, out ImmutableArray<DefinitionFormIssue> issues)
    {
        issues = SetIssues(CollectIssues());
        if (issues.Length > 0)
        {
            definition = null;
            return false;
        }

        try
        {
            Text.Begin();
            definition = new NpcDefinition
            {
                Id = _id,
                Name = Text.Write(_nameKey, Name, "npc", "name")!.Value,
                Description = Text.Write(_descriptionKey, Description, "npc", "description"),
                Sprite = Sprite.SelectedId!.Value,
                Behavior = Behavior,
                Stats = new StatBlock(Strength, Endurance, Intelligence, Agility, Will),
                Vitals = new Vitals(Hp, Mp, MaxHp, MaxMp),
                AggroRangeTiles = AggroRangeTiles,
                MovementSpeed = MovementSpeed,
                ExperienceReward = ExperienceReward,
                Drops = [.. Loot.Rows.Select(static row => new LootEntry(row.Item.SelectedId!.Value, row.First, row.Second, row.Third))],
                Dialogue = Text.Write(_dialogueKey, Dialogue, "npc", "dialogue"),
                Conversation = Conversation.SelectedId,
                Shop = Shop.SelectedId,
                RespawnSeconds = RespawnSeconds,
            };
            return true;
        }
        catch (ArgumentException exception)
        {
            var builder = CollectIssues();
            builder.Add(new DefinitionFormIssue(DefinitionFormIssue.InvalidValue, exception.Message));
            issues = SetIssues(builder);
            definition = null;
            return false;
        }
    }

    /// <summary>Marks the form as existing after its add edit was staged.</summary>
    public void MarkPersisted()
    {
        _isNew = false;
        OnPropertyChanged(nameof(IsNew));
    }

    private ImmutableArray<DefinitionFormIssue> SetIssues(ImmutableArray<DefinitionFormIssue>.Builder builder)
    {
        _issues = builder.ToImmutable();
        OnPropertyChanged(nameof(Issues));
        return _issues;
    }

    private void ClearIssues()
    {
        _issues = [];
        OnPropertyChanged(nameof(Issues));
    }

    private ImmutableArray<DefinitionFormIssue>.Builder CollectIssues()
    {
        var builder = ImmutableArray.CreateBuilder<DefinitionFormIssue>();
        if (Name.Trim().Length == 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.RequiredName,
                "An NPC requires a non-empty name."));
        }

        if (Sprite.SelectedId is not { IsEmpty: false })
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.RequiredAsset,
                "An NPC requires a sprite asset."));
        }

        if (ExperienceReward < 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "The experience reward must not be negative."));
        }

        if (MaxHp < 0 || MaxMp < 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "The maximum vital pool must not be negative."));
        }

        if (MovementSpeed < 1)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "The movement speed must be at least one world unit per tick."));
        }

        if (RespawnSeconds < 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "The respawn delay must not be negative."));
        }

        if (Loot.IsIncomplete)
        {
            builder.Add(new DefinitionFormIssue(DefinitionFormIssue.RequiredReference, "Choose an item on every loot row."));
        }

        if (Loot.Rows.Any(static row => row.First is < 0 or > 1000 || row.Second < 1 || row.Third < row.Second))
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "A drop needs a chance of 0 to 1000 and an amount range starting at 1 or more."));
        }

        return builder;
    }
}
