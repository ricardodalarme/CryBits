using System.Reflection;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>Offers the choices of a form's reference field from the open draft.</summary>
internal sealed class FormReferenceChoices
{
    private readonly Func<ContentSnapshot?> _draft;
    private readonly Func<AssetId, string?>? _assetName;
    private readonly Func<AssetId, string?>? _assetThumbnail;
    private readonly Func<DefinitionFieldSpec, ReferenceChoice[]?>? _overrideChoices;

    /// <summary>Creates the choice source over the open snapshot and asset names.</summary>
    internal FormReferenceChoices(
        Func<ContentSnapshot?> draft,
        Func<AssetId, string?>? assetName,
        Func<AssetId, string?>? assetThumbnail,
        Func<DefinitionFieldSpec, ReferenceChoice[]?>? overrideChoices = null
    )
    {
        _draft = draft;
        _assetName = assetName;
        _assetThumbnail = assetThumbnail;
        _overrideChoices = overrideChoices;
    }

    internal ReferenceChoice[] ColumnChoices(DefinitionListColumn column) =>
        Choices(
            new DefinitionFieldSpec
            {
                Name = column.Name,
                DisplayName = column.DisplayName,
                ValueType = column.ValueType,
                Kind = DefinitionFieldKind.Reference,
                Getter = static _ => null,
                Setter = static (record, _) => record,
                ReferenceKind = column.ReferenceKind,
                ReferenceType = column.ReferenceType,
                AssetKind = column.AssetKind,
                Assets = column.Assets,
                OptionalReference = column.Optional,
            }
        );

    internal ReferenceChoice[] Choices(DefinitionFieldSpec spec) =>
        _overrideChoices?.Invoke(spec)
        ?? [.. spec.OptionalReference ? [ReferenceChoice.None] : Array.Empty<ReferenceChoice>(), .. Known(spec)];

    internal bool Knows(DefinitionFieldSpec spec, string id) =>
        Known(spec).Any(choice => string.Equals(choice.Id, id, StringComparison.OrdinalIgnoreCase));

    private static bool Takes(DefinitionFieldSpec spec, AssetKind kind) =>
        spec.AssetKind is { } only
            ? kind == only
            : spec.Assets switch
            {
                AssetFamily.Image => kind
                    is AssetKind.Texture
                        or AssetKind.SpriteSheet
                        or AssetKind.Animation
                        or AssetKind.UiAtlas,
                AssetFamily.Audio => kind is AssetKind.Sound or AssetKind.Music,
                _ => true,
            };

    private IEnumerable<ReferenceChoice> Known(DefinitionFieldSpec spec)
    {
        if (_draft() is not { } draft)
        {
            yield break;
        }

        switch (spec.ReferenceKind)
        {
            case DefinitionReferenceKind.Asset:
                foreach (var asset in draft.Assets.Items)
                {
                    if (asset.Id.IsEmpty || !Takes(spec, asset.Kind))
                    {
                        continue;
                    }

                    var label = _assetName?.Invoke(asset.Id)
                        ?? FormattableString.Invariant($"{asset.Kind} · {asset.Id.Value:D}");
                    var thumbnail = _assetThumbnail?.Invoke(asset.Id);
                    yield return new ReferenceChoice(asset.Id.Value.ToString("D"), label, thumbnail);
                }

                break;

            case DefinitionReferenceKind.Map:
                foreach (var map in draft.Maps.Items)
                {
                    if (map.Definition.Id.IsEmpty)
                    {
                        continue;
                    }

                    yield return new ReferenceChoice(
                        map.Definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(map.Definition.Id.Value, map.Definition.Name, draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Class:
                foreach (var definition in draft.Definitions.Classes.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Item:
                foreach (var definition in draft.Definitions.Items.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Npc:
                foreach (var definition in draft.Definitions.Npcs.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Shop:
                foreach (var definition in draft.Definitions.Shops.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Tileset:
                foreach (var definition in draft.Definitions.Tilesets.Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Dialogue:
                foreach (var definition in draft.Definitions.Get<DialogueDefinition>().Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DialogueLabel.For(definition, draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Quest:
                foreach (var definition in draft.Definitions.Get<QuestDefinition>().Items)
                {
                    yield return new ReferenceChoice(
                        definition.Id.Value.ToString("D"),
                        DefinitionLabel.For(definition.Id.Value, definition.Name, draft.Localization)
                    );
                }

                break;

            case DefinitionReferenceKind.Definition when spec.ReferenceType is { } target:
                foreach (var definition in ContentType.Of(target).Items(draft.Definitions))
                {
                    var id = DefinitionForm.ReadId(definition);
                    var name = DefinitionForm.ReadName(definition);
                    var label = DefinitionLabel.For(id, name, draft.Localization);
                    yield return new ReferenceChoice(id.ToString("D"), label);
                }

                break;
        }
    }

    internal static ReferenceChoice ChoiceForReference(
        DefinitionFieldSpec spec,
        object? raw,
        IReadOnlyList<ReferenceChoice> choices
    )
    {
        if (raw is null || IsEmptyIdentity(raw))
        {
            return ReferenceChoice.None;
        }

        return ReferenceChoiceForIdentity(raw, choices, spec.DisplayName);
    }

    internal static ReferenceChoice ReferenceChoiceForIdentity(
        object raw,
        IReadOnlyList<ReferenceChoice> choices,
        string displayName
    )
    {
        var id = IdentityToString(raw);
        var existing = choices.FirstOrDefault(choice =>
            string.Equals(choice.Id, id, StringComparison.OrdinalIgnoreCase)
        );
        if (existing is not null)
        {
            return existing;
        }

        // A new row has not named anything yet, which is not the same as naming something that is gone.
        if (Guid.TryParse(id, out var guid) && guid == Guid.Empty)
        {
            return ReferenceChoice.None;
        }

        return new ReferenceChoice(
            id,
            FormattableString.Invariant($"Missing {displayName.ToLowerInvariant()} {ShortId(id)}")
        );
    }

    private static string ShortId(string id) => id.Length > 8 ? id[..8] : id;

    internal static object? ReferenceToTarget(
        Type targetType,
        ReferenceChoice choice,
        bool optional,
        string displayName
    )
    {
        var nullable = Nullable.GetUnderlyingType(targetType);
        var effective = nullable ?? targetType;
        if (choice.IsNone)
        {
            if (!optional)
            {
                throw new ArgumentException(FormattableString.Invariant($"Choose a value for {displayName}."));
            }

            return nullable is not null ? null : EmptyIdentity(effective);
        }

        var id = Guid.Parse(choice.Id!);
        object value;
        if (effective == typeof(AssetId))
        {
            value = new AssetId(id);
        }
        else if (effective == typeof(MapId))
        {
            value = new MapId(id);
        }
        else
        {
            value = Activator.CreateInstance(effective, id)
                ?? throw new InvalidOperationException(
                    FormattableString.Invariant($"Cannot create '{effective.Name}' from an identity.")
                );
        }

        return value;
    }

    private static object EmptyIdentity(Type idType) =>
        idType.GetField("Empty", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
        ?? Activator.CreateInstance(idType)!;

    internal static IEnumerable<ReferenceChoice> NullableEnumChoices(Type valueType)
    {
        var underlying = Nullable.GetUnderlyingType(valueType) ?? valueType;
        yield return ReferenceChoice.None;
        foreach (var name in Enum.GetNames(underlying))
        {
            yield return IdChoice(name);
        }
    }

    internal static ReferenceChoice IdChoice(string id) => new(id, DefinitionFormSchema.Humanize(id));

    internal static ReferenceChoice ChoiceForEnum(object? raw)
    {
        if (raw is null)
        {
            return ReferenceChoice.None;
        }

        var name = raw.ToString() ?? string.Empty;
        return new ReferenceChoice(name, DefinitionFormSchema.Humanize(name));
    }

    internal static bool IsEmptyIdentity(object? value)
    {
        if (value is null)
        {
            return true;
        }

        if (value is AssetId asset)
        {
            return asset.IsEmpty;
        }

        if (value is MapId map)
        {
            return map.IsEmpty;
        }

        if (
            value
            is ContentId<ClassDefinition>
                or ContentId<ItemDefinition>
                or ContentId<NpcDefinition>
                or ContentId<ShopDefinition>
                or ContentId<TilesetDefinition>
                or ContentId<DialogueDefinition>
                or ContentId<QuestDefinition>
        )
        {
            return (bool)(value.GetType().GetProperty("IsEmpty")!.GetValue(value) ?? true);
        }

        if (value.GetType().IsGenericType && value.GetType().GetGenericTypeDefinition() == typeof(ContentId<>))
        {
            return (bool)(value.GetType().GetProperty("IsEmpty")!.GetValue(value) ?? true);
        }

        return false;
    }

    internal static string IdentityToString(object value)
    {
        if (value is AssetId asset)
        {
            return asset.Value.ToString("D");
        }

        if (value is MapId map)
        {
            return map.Value.ToString("D");
        }

        var property = value.GetType().GetProperty("Value");
        return property?.GetValue(value) is Guid id ? id.ToString("D") : value.ToString() ?? string.Empty;
    }
}
