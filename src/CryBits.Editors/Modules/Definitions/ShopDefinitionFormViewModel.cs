using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Editors.ViewModels;
using System.Collections.Immutable;

namespace CryBits.Editors.Modules.Definitions;

/// <summary>The form of one shop.</summary>
public sealed class ShopDefinitionFormViewModel : ViewModelBase
{
    private string _nameKey = string.Empty;
    private string _descriptionKey = string.Empty;

    /// <summary>The shop identity.</summary>
    public ContentId<ShopDefinition> Id { get; private set; } = ContentId<ShopDefinition>.Empty;

    /// <summary>Whether saving adds a new shop.</summary>
    public bool IsNew { get; private set; } = true;

    /// <summary>The identity as text.</summary>
    public string IdText => Id.Value.ToString("D");

    /// <summary>The localization key of the name.</summary>
    public string NameKey
    {
        get => _nameKey;
        set => SetProperty(ref _nameKey, value);
    }

    /// <summary>The localization key of the description.</summary>
    public string DescriptionKey
    {
        get => _descriptionKey;
        set => SetProperty(ref _descriptionKey, value);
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
        NameKey = definition?.Name.Value ?? string.Empty;
        DescriptionKey = definition?.Description?.Value ?? string.Empty;
        Stock.Load(draft, (definition?.Items ?? []).Select(static item => (item.Item, item.BuyPrice, item.SellPrice, 0)));
        Issues = [];
        OnPropertyChanged(nameof(IdText));
        OnPropertyChanged(nameof(IsNew));
    }

    /// <summary>Builds the shop the form describes.</summary>
    public bool TryBuild(out ShopDefinition? definition, out ImmutableArray<DefinitionFormIssue> issues)
    {
        var builder = ImmutableArray.CreateBuilder<DefinitionFormIssue>();
        if (NameKey.Trim().Length == 0)
        {
            builder.Add(new DefinitionFormIssue(DefinitionFormIssue.RequiredName, "A shop requires a name key."));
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
                Name = new LocalizationKey(NameKey.Trim()),
                Description = DescriptionKey.Trim().Length == 0 ? null : new LocalizationKey(DescriptionKey.Trim()),
                Items = [.. Stock.Rows.Select(static row => new ShopItem(row.Item.SelectedId!.Value, row.First, row.Second))],
            };
        return definition is not null;
    }
}
