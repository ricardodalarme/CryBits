using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Text;
using CryBits.Editor.ViewModels;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>The form of one shop.</summary>
public sealed class ShopDefinitionFormViewModel : ViewModelBase
{
    private string _name = string.Empty;
    private string _description = string.Empty;
    private LocalizationKey? _nameKey;
    private LocalizationKey? _descriptionKey;

    /// <summary>The shop identity.</summary>
    public ContentId<ShopDefinition> Id { get; private set; } = ContentId<ShopDefinition>.Empty;

    /// <summary>Whether saving adds a new shop.</summary>
    public bool IsNew { get; private set; } = true;

    /// <summary>The identity as text.</summary>
    public string IdText => Id.Value.ToString("D");

    /// <summary>The texts of the form.</summary>
    public FormText Text { get; } = new();

    /// <summary>The name.</summary>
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

    /// <summary>What the shop trades: item, buy price and sell price.</summary>
    public ItemRowList Stock { get; } = new(first: 10, second: 5);

    /// <summary>What stops the form from being saved.</summary>
    public ImmutableArray<DefinitionFormIssue> Issues { get; private set; } = [];

    /// <summary>Shows a shop, or an empty form for a new one.</summary>
    public void Load(ShopDefinition? definition, ContentSnapshot draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Id = definition?.Id ?? ContentId<ShopDefinition>.New();
        IsNew = definition is null;
        Text.Load(draft.Localization);
        _nameKey = definition?.Name;
        _descriptionKey = definition?.Description;
        Name = Text.Read(_nameKey);
        Description = Text.Read(_descriptionKey);
        Stock.Load(draft, (definition?.Items ?? []).Select(static item => (item.Item, item.BuyPrice, item.SellPrice, 0)));
        Issues = [];
        OnPropertyChanged(nameof(IdText));
        OnPropertyChanged(nameof(IsNew));
    }

    /// <summary>Builds the shop the form describes.</summary>
    public bool TryBuild(out ShopDefinition? definition, out ImmutableArray<DefinitionFormIssue> issues)
    {
        var builder = ImmutableArray.CreateBuilder<DefinitionFormIssue>();
        Text.Begin();
        if (Name.Trim().Length == 0)
        {
            builder.Add(new DefinitionFormIssue(DefinitionFormIssue.RequiredName, "A shop requires a name."));
        }

        if (Stock.IsIncomplete)
        {
            builder.Add(new DefinitionFormIssue(DefinitionFormIssue.RequiredReference, "Choose an item on every row."));
        }

        if (Stock.Rows.Any(static row => row.First < 0 || row.Second < 0))
        {
            builder.Add(new DefinitionFormIssue(DefinitionFormIssue.InvalidValue, "Prices must not be negative."));
        }

        issues = Issues = builder.ToImmutable();
        definition = issues.Length > 0
            ? null
            : new ShopDefinition
            {
                Id = Id,
                Name = Text.Write(_nameKey, Name, "shop", "name")!.Value,
                Description = Text.Write(_descriptionKey, Description, "shop", "description"),
                Items = [.. Stock.Rows.Select(static row => new ShopItem(row.Item.SelectedId!.Value, row.First, row.Second))],
            };
        return definition is not null;
    }
}
