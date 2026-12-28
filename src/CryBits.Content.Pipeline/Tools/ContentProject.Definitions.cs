using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>A list row for one content definition.</summary>
/// <param name="Type">The content type.</param>
/// <param name="Id">The definition identity.</param>
/// <param name="NameKey">The display-name localization key.</param>
/// <param name="NameText">The resolved display text in the fallback locale.</param>
/// <param name="DescriptionKey">The optional description localization key.</param>
/// <param name="DescriptionText">The resolved description text, or <see langword="null"/>.</param>
public sealed record DefinitionSummary(
    ContentType Type,
    Guid Id,
    string NameKey,
    string NameText,
    string? DescriptionKey,
    string? DescriptionText
);

/// <summary>The identity and outcome of adding one definition.</summary>
/// <param name="Id">The identity assigned to the definition.</param>
/// <param name="Result">The save and validation outcome.</param>
public sealed record ContentDefinitionChange(Guid Id, ContentEditResult Result);

public sealed partial class ContentProject
{
    /// <summary>The content type a tool's kind text means.</summary>
    /// <param name="kind">A name such as <c>item</c>, <c>items</c> or <c>mygame.ore</c>.</param>
    /// <exception cref="ContentToolException">The text is not a definition kind.</exception>
    public ContentType ResolveType(string? kind) =>
        ContentType.Find(kind, ModuleTypes)
        ?? throw new ContentToolException(
            "content.kind.unknown",
            FormattableString.Invariant(
                $"'{kind}' is not a content definition kind. Use one of: {string.Join(", ", Types.Select(static type => type.Name))}."
            )
        );

    /// <summary>The content types of the project: the engine's and its modules'.</summary>
    public IEnumerable<ContentType> Types => ContentType.BuiltIn.Concat(ModuleTypes);

    private IEnumerable<ContentType> ModuleTypes =>
        Snapshot.Definitions.ModuleCatalogs.Select(static catalog => ContentType.Of(catalog.DefinitionType));

    /// <summary>Lists the definitions of the draft, optionally filtered by type.</summary>
    /// <param name="type">The type to list, or <see langword="null"/> for every type.</param>
    /// <returns>The summaries in deterministic type and identity order.</returns>
    public IReadOnlyList<DefinitionSummary> ListDefinitions(ContentType? type = null)
    {
        var snapshot = Snapshot;
        var rows = new List<DefinitionSummary>();
        foreach (var catalog in snapshot.Definitions.Catalogs)
        {
            var found = ContentType.Of(catalog.DefinitionType);
            if (type is not null && type != found)
            {
                continue;
            }

            foreach (var definition in catalog.Definitions)
            {
                var name = (LocalizationKey?)definition.GetType().GetProperty("Name")!.GetValue(definition) ?? default;
                var description = (LocalizationKey?)
                    definition.GetType().GetProperty("Description")?.GetValue(definition);
                rows.Add(
                    new DefinitionSummary(
                        found,
                        found.IdOf(definition),
                        name.Value,
                        name.IsEmpty ? string.Empty : snapshot.Localization.Get(name),
                        description?.Value,
                        description is { } key ? snapshot.Localization.Get(key) : null
                    )
                );
            }
        }

        return rows;
    }

    /// <summary>Reads one definition as authoring JSON.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <returns>The authoring JSON object.</returns>
    /// <exception cref="ContentToolException">No definition of that kind and identity exists.</exception>
    public JsonObject ReadDefinition(ContentType kind, Guid id)
    {
        var definition = FindDefinition(kind, id) ?? throw NotFound(kind, id);

        return ContentDocumentCodec.WriteDefinition(definition, _effects);
    }

    /// <summary>Adds one definition from authoring JSON fields.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="fields">The authoring fields; an absent <c>id</c> is derived deterministically.</param>
    /// <param name="id">An optional identity to assign or verify.</param>
    /// <returns>The new identity and save outcome.</returns>
    /// <exception cref="ContentToolException">The fields are invalid or the identity already exists.</exception>
    public ContentDefinitionChange AddDefinition(ContentType kind, JsonObject fields, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var copy = (JsonObject)fields.DeepClone();
        if (copy["id"] is { } existingNode)
        {
            if (!Guid.TryParse(existingNode.GetValue<string>(), out var existing) || existing == Guid.Empty)
            {
                throw new ContentToolException("content.id.invalid", "The field 'id' must be a non-empty UUID.");
            }

            if (id is { } requested && requested != existing)
            {
                throw new ContentToolException(
                    "content.id.mismatch",
                    FormattableString.Invariant(
                        $"The fields name id '{existing:D}' but the tool call requested '{requested:D}'."
                    )
                );
            }

            id = existing;
        }

        if (id == Guid.Empty)
        {
            throw new ContentToolException("content.id.invalid", "The definition identity must not be empty.");
        }

        if (id is null)
        {
            var seedName = copy["name"]?.GetValue<string>();
            id = ContentToolIds.Derive(
                FormattableString.Invariant(
                    $"{Root}:{kind}:{(string.IsNullOrWhiteSpace(seedName) ? copy.ToJsonString() : seedName)}"
                )
            );
        }

        var assigned = id.Value;
        copy["id"] = assigned.ToString("D");

        var parsed = ContentDocumentCodec.ParseDefinition(kind, copy, _effects, $"tool/{kind.Name}.json");
        var edit = DefinitionEdit.Add(parsed);
        var result = ApplyEdits([edit]);
        return new ContentDefinitionChange(assigned, result);
    }

    /// <summary>Changes some fields of one definition from a partial JSON object.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <param name="changes">The fields to change; null removes an optional field.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The definition is missing or the patched fields are invalid.</exception>
    public ContentEditResult ChangeDefinition(ContentType kind, Guid id, JsonObject changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ContentDocumentCodec.RequireKnownPatch(kind, changes);
        if (changes["id"] is { } idNode)
        {
            if (!Guid.TryParse(idNode.GetValue<string>(), out var changedId) || changedId != id)
            {
                throw new ContentToolException(
                    "content.definition.id-immutable",
                    "Change definition cannot change the identity; delete and create instead."
                );
            }
        }

        var current = ReadDefinition(kind, id);
        ContentDocumentCodec.ApplyPatch(current, changes);
        current["id"] = id.ToString("D");
        var parsed = ContentDocumentCodec.ParseDefinition(kind, current, _effects, $"tool/{kind.Name}.json");
        var edit = DefinitionEdit.Update(id, parsed);
        return ApplyEdits([edit]);
    }

    /// <summary>Removes one definition from its catalog.</summary>
    /// <param name="kind">The definition kind.</param>
    /// <param name="id">The definition identity.</param>
    /// <returns>The save and validation outcome.</returns>
    /// <exception cref="ContentToolException">The definition does not exist.</exception>
    public ContentEditResult DeleteDefinition(ContentType kind, Guid id)
    {
        if (FindDefinition(kind, id) is null)
        {
            throw NotFound(kind, id);
        }

        var edit = DefinitionEdit.Remove(kind, id);
        return ApplyEdits([edit]);
    }

    private object? FindDefinition(ContentType type, Guid id) =>
        type.Items(Snapshot.Definitions).FirstOrDefault(definition => type.IdOf(definition) == id);

    private static ContentToolException NotFound(ContentType kind, Guid id) =>
        new(
            "content.definition.not-found",
            FormattableString.Invariant(
                $"No {kind.Name} definition with id '{id:D}' exists. Use list_definitions to see the ids."
            )
        );
}
