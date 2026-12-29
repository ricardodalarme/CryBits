using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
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

/// <summary>Reads, adds, changes and deletes definitions in a <see cref="ContentProject"/>.</summary>
internal sealed class ContentProjectDefinitions
{
    private readonly ContentProject _project;
    private readonly ContentVocabulary _effects;

    public ContentProjectDefinitions(ContentProject project, ContentVocabulary effects)
    {
        _project = project;
        _effects = effects;
    }

    public IEnumerable<ContentType> Types => ContentType.BuiltIn.Concat(ModuleTypes);

    internal IEnumerable<ContentType> ModuleTypes =>
        _project.Snapshot.Definitions.ModuleCatalogs.Select(static catalog => ContentType.Of(catalog.DefinitionType));

    public ContentType ResolveType(string? kind) =>
        ContentType.Find(kind, ModuleTypes)
        ?? throw new ContentToolException(
            "content.kind.unknown",
            FormattableString.Invariant(
                $"'{kind}' is not a content definition kind. Use one of: {string.Join(", ", Types.Select(static type => type.Name))}."
            )
        );

    public IReadOnlyList<DefinitionSummary> List(ContentType? type = null)
    {
        var snapshot = _project.Snapshot;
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

    public JsonObject Read(ContentType kind, Guid id)
    {
        var definition = Find(kind, id) ?? throw NotFound(kind, id);
        return ContentDocumentCodec.WriteDefinition(definition, _effects);
    }

    public ContentDefinitionChange Add(ContentType kind, JsonObject fields, Guid? id = null)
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
                    $"{_project.Root}:{kind}:{(string.IsNullOrWhiteSpace(seedName) ? copy.ToJsonString() : seedName)}"
                )
            );
        }

        var assigned = id.Value;
        copy["id"] = assigned.ToString("D");

        var parsed = ContentDocumentCodec.ParseDefinition(kind, copy, _effects, $"tool/{kind.Name}.json");
        var edit = DefinitionEdit.Add(parsed);
        var result = _project.ApplyEdits([edit]);
        return new ContentDefinitionChange(assigned, result);
    }

    public ContentEditResult Change(ContentType kind, Guid id, JsonObject changes)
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

        var current = Read(kind, id);
        ContentDocumentCodec.ApplyPatch(current, changes);
        current["id"] = id.ToString("D");
        var parsed = ContentDocumentCodec.ParseDefinition(kind, current, _effects, $"tool/{kind.Name}.json");
        var edit = DefinitionEdit.Update(id, parsed);
        return _project.ApplyEdits([edit]);
    }

    public ContentEditResult Delete(ContentType kind, Guid id)
    {
        if (Find(kind, id) is null)
        {
            throw NotFound(kind, id);
        }

        var edit = DefinitionEdit.Remove(kind, id);
        return _project.ApplyEdits([edit]);
    }

    private object? Find(ContentType type, Guid id) =>
        type.Items(_project.Snapshot.Definitions).FirstOrDefault(definition => type.IdOf(definition) == id);

    private static ContentToolException NotFound(ContentType kind, Guid id) =>
        new(
            "content.definition.not-found",
            FormattableString.Invariant(
                $"No {kind.Name} definition with id '{id:D}' exists. Use list_definitions to see the ids."
            )
        );
}
