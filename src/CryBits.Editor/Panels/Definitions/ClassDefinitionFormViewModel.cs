using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// The typed class form.
/// </summary>
/// <remarks>
/// Sprite references use the asset catalog, the start map uses the draft map catalog, and the starting
/// equipment array has no inline editor yet, so the form preserves the loaded stack list. The start
/// position stays an authored tile position; spatial validity is the content validator's rule.
/// </remarks>
public sealed class ClassDefinitionFormViewModel : ViewModelBase
{
    private ContentId<ClassDefinition> _id = ContentId<ClassDefinition>.Empty;
    private string _name = string.Empty;
    private LocalizationKey? _nameKey;
    private string _description = string.Empty;
    private LocalizationKey? _descriptionKey;
    private Gender _allowedGenders = Gender.Unisex;
    private int _strength;
    private int _endurance;
    private int _intelligence;
    private int _agility;
    private int _will;
    private int _hp;
    private int _mp;
    private int _maxHp;
    private int _maxMp;
    private int _startX;
    private int _startY;
    private Direction _startDirection = Direction.Down;
    private bool _isNew = true;
    private ImmutableArray<DefinitionFormIssue> _issues = [];
    private static readonly ImmutableArray<Direction> DirectionChoices =
        [Direction.Up, Direction.Right, Direction.Down, Direction.Left];

    /// <summary>Creates the class form.</summary>
    public ClassDefinitionFormViewModel()
    {
        Sprite = new AssetReferencePicker("Sprite");
        FemaleSprite = new AssetReferencePicker("Female sprite", allowsNone: true);
        StartMap = new MapReferencePicker("Start map");
    }

    /// <summary>The directions the start direction picker offers.</summary>
    public IReadOnlyList<Direction> Directions => DirectionChoices;

    /// <summary>Whether the class allows the male gender.</summary>
    public bool AllowsMale
    {
        get => AllowedGenders.HasFlag(Gender.Male);
        set => AllowedGenders = value ? AllowedGenders | Gender.Male : AllowedGenders & ~Gender.Male;
    }

    /// <summary>Whether the class allows the female gender.</summary>
    public bool AllowsFemale
    {
        get => AllowedGenders.HasFlag(Gender.Female);
        set => AllowedGenders = value ? AllowedGenders | Gender.Female : AllowedGenders & ~Gender.Female;
    }

    /// <summary>The identity the form edits.</summary>
    public ContentId<ClassDefinition> Id => _id;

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

    /// <summary>The male avatar sprite picker.</summary>
    public AssetReferencePicker Sprite { get; }

    /// <summary>The optional female avatar sprite picker.</summary>
    public AssetReferencePicker FemaleSprite { get; }

    /// <summary>The genders that may select the class.</summary>
    public Gender AllowedGenders
    {
        get => _allowedGenders;
        set
        {
            if (SetProperty(ref _allowedGenders, value))
            {
                OnPropertyChanged(nameof(AllowsMale));
                OnPropertyChanged(nameof(AllowsFemale));
            }
        }
    }

    /// <summary>The starting strength attribute.</summary>
    public int Strength
    {
        get => _strength;
        set => SetProperty(ref _strength, value);
    }

    /// <summary>The starting endurance attribute.</summary>
    public int Endurance
    {
        get => _endurance;
        set => SetProperty(ref _endurance, value);
    }

    /// <summary>The starting intelligence attribute.</summary>
    public int Intelligence
    {
        get => _intelligence;
        set => SetProperty(ref _intelligence, value);
    }

    /// <summary>The starting agility attribute.</summary>
    public int Agility
    {
        get => _agility;
        set => SetProperty(ref _agility, value);
    }

    /// <summary>The starting will attribute.</summary>
    public int Will
    {
        get => _will;
        set => SetProperty(ref _will, value);
    }

    /// <summary>The starting hit points.</summary>
    public int Hp
    {
        get => _hp;
        set => SetProperty(ref _hp, value);
    }

    /// <summary>The starting magic points.</summary>
    public int Mp
    {
        get => _mp;
        set => SetProperty(ref _mp, value);
    }

    /// <summary>The starting maximum hit points.</summary>
    public int MaxHp
    {
        get => _maxHp;
        set => SetProperty(ref _maxHp, value);
    }

    /// <summary>The starting maximum magic points.</summary>
    public int MaxMp
    {
        get => _maxMp;
        set => SetProperty(ref _maxMp, value);
    }

    /// <summary>The start map picker.</summary>
    public MapReferencePicker StartMap { get; }

    /// <summary>The start tile X coordinate.</summary>
    public int StartX
    {
        get => _startX;
        set => SetProperty(ref _startX, value);
    }

    /// <summary>The start tile Y coordinate.</summary>
    public int StartY
    {
        get => _startY;
        set => SetProperty(ref _startY, value);
    }

    /// <summary>The direction a new character faces on spawn.</summary>
    public Direction StartDirection
    {
        get => _startDirection;
        set => SetProperty(ref _startDirection, value);
    }

    /// <summary>The number of authored starting items, preserved while the array editor is absent.</summary>
    public int StartingItemCount => StartingItems.Rows.Count;

    /// <summary>What a new character carries: item and amount.</summary>
    public ItemRowList StartingItems { get; } = new(first: 1);

    /// <summary>The form issues of the last load or build attempt.</summary>
    public ImmutableArray<DefinitionFormIssue> Issues => _issues;

    /// <summary>Loads a definition, or starts a new one when <paramref name="definition"/> is <see langword="null"/>.</summary>
    /// <param name="definition">The definition to edit, or <see langword="null"/> for a new one.</param>
    /// <param name="draft">The draft snapshot that supplies the picker catalogs.</param>
    /// <exception cref="ArgumentNullException"><paramref name="draft"/> is <see langword="null"/>.</exception>
    public void Load(ClassDefinition? definition, ContentSnapshot draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        Sprite.Load(draft.Assets);
        FemaleSprite.Load(draft.Assets);
        StartMap.Load(draft.Maps.Items.Select(static map => map.Definition), draft.Localization);
        StartingItems.Load(
            draft,
            (definition?.StartingItems ?? []).Select(static stack => (stack.Item, stack.Amount, 0, 0)));

        Text.Load(draft.Localization);
        _nameKey = definition?.Name;
        _descriptionKey = definition?.Description;
        if (definition is null)
        {
            _id = ContentId<ClassDefinition>.New();
            _isNew = true;
            Name = string.Empty;
            Description = string.Empty;
            Sprite.Select(null);
            FemaleSprite.Select(null);
            AllowedGenders = Gender.Unisex;
            Strength = 0;
            Endurance = 0;
            Intelligence = 0;
            Agility = 0;
            Will = 0;
            Hp = 1;
            Mp = 0;
            MaxHp = 1;
            MaxMp = 0;
            StartX = 0;
            StartY = 0;
            StartDirection = Direction.Down;
        }
        else
        {
            _id = definition.Id;
            _isNew = false;
            Name = Text.Read(definition.Name);
            Description = Text.Read(definition.Description);
            Sprite.Select(definition.Sprite);
            FemaleSprite.Select(definition.FemaleSprite);
            AllowedGenders = definition.AllowedGenders;
            Strength = definition.BaseStats.Strength;
            Endurance = definition.BaseStats.Endurance;
            Intelligence = definition.BaseStats.Intelligence;
            Agility = definition.BaseStats.Agility;
            Will = definition.BaseStats.Will;
            Hp = definition.BaseVitals.Hp;
            Mp = definition.BaseVitals.Mp;
            MaxHp = definition.BaseVitals.MaxHp;
            MaxMp = definition.BaseVitals.MaxMp;
            StartMap.Select(definition.StartMap);
            StartX = definition.StartPosition.X;
            StartY = definition.StartPosition.Y;
            StartDirection = definition.StartDirection;
        }

        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(IdText));
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(StartingItemCount));
        ClearIssues();
    }

    /// <summary>Builds the immutable definition from the form values.</summary>
    /// <param name="definition">The built definition when the form is complete.</param>
    /// <param name="issues">The form issues that blocked the build.</param>
    /// <returns><see langword="true"/> when the form produced a definition.</returns>
    public bool TryBuild(out ClassDefinition? definition, out ImmutableArray<DefinitionFormIssue> issues)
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
            definition = new ClassDefinition
            {
                Id = _id,
                Name = Text.Write(_nameKey, Name, "class", "name")!.Value,
                Description = Text.Write(_descriptionKey, Description, "class", "description"),
                Sprite = Sprite.SelectedId!.Value,
                FemaleSprite = FemaleSprite.SelectedId,
                AllowedGenders = AllowedGenders,
                BaseStats = new StatBlock(Strength, Endurance, Intelligence, Agility, Will),
                BaseVitals = new Vitals(Hp, Mp, MaxHp, MaxMp),
                StartingItems = [.. StartingItems.Rows.Select(static row => new ItemStackDefinition(row.Item.SelectedId!.Value, row.First))],
                StartMap = StartMap.SelectedId!.Value,
                StartPosition = new TilePosition(StartX, StartY),
                StartDirection = StartDirection,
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
                "A class requires a non-empty name."));
        }

        if (Sprite.SelectedId is not { IsEmpty: false })
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.RequiredAsset,
                "A class requires a sprite asset."));
        }

        if (StartMap.SelectedId is not { IsEmpty: false })
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.RequiredReference,
                "A class requires a start map."));
        }

        if (MaxHp < 0 || MaxMp < 0)
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.InvalidValue,
                "The maximum vital pool must not be negative."));
        }

        if (StartingItems.IsIncomplete || StartingItems.Rows.Any(static row => row.First < 1))
        {
            builder.Add(new DefinitionFormIssue(
                DefinitionFormIssue.RequiredReference,
                "Every starting item needs an item and an amount of 1 or more."));
        }

        return builder;
    }
}
