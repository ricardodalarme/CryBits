using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>Finds the fields of a definition form that still need a value.</summary>
internal static class DefinitionFormIssues
{
    internal static ImmutableArray<DefinitionFormIssue> Collect(
        object record,
        DefinitionFormSchema schema,
        ContentSnapshot? draft,
        FormReferenceChoices choices
    )
    {
        var builder = ImmutableArray.CreateBuilder<DefinitionFormIssue>();
        builder.AddRange(
            ModuleReferences
                .Problems(record)
                .Select(static problem => new DefinitionFormIssue(DefinitionFormIssue.InvalidValue, problem))
        );
        foreach (var spec in schema.Fields)
        {
            var value = spec.Getter(record);
            switch (spec.Kind)
            {
                case DefinitionFieldKind.LocalizationText when spec.IsRequired:
                    if (value is LocalizationKey key && key.IsEmpty)
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                DefinitionFormIssue.RequiredName,
                                FormattableString.Invariant($"{spec.DisplayName} is required.")
                            )
                        );
                    }

                    break;

                case DefinitionFieldKind.Text when spec.IsRequired:
                    if (string.IsNullOrWhiteSpace(value as string))
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                DefinitionFormIssue.InvalidValue,
                                FormattableString.Invariant($"{spec.DisplayName} is required.")
                            )
                        );
                    }

                    break;

                case DefinitionFieldKind.Reference when spec.IsRequired || !spec.OptionalReference:
                    if (value is null || FormReferenceChoices.IsEmptyIdentity(value))
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                spec.ReferenceKind == DefinitionReferenceKind.Asset
                                    ? DefinitionFormIssue.RequiredAsset
                                    : DefinitionFormIssue.RequiredReference,
                                FormattableString.Invariant($"{spec.DisplayName} is required.")
                            )
                        );
                    }

                    break;

                case DefinitionFieldKind.Reference
                    when !FormReferenceChoices.IsEmptyIdentity(value) && value is not null:
                {
                    var id = FormReferenceChoices.IdentityToString(value);
                    var known = choices.Knows(spec, id);
                    if (!known && draft is not null)
                    {
                        builder.Add(
                            new DefinitionFormIssue(
                                DefinitionFormIssue.MissingReference,
                                FormattableString.Invariant(
                                    $"{spec.DisplayName} refers to a definition that does not exist."
                                )
                            )
                        );
                    }

                    break;
                }

                case DefinitionFieldKind.List:
                    foreach (var row in RecordAccess.ReadList(value))
                    {
                        CheckListColumns(spec.ListColumns, row, spec.DisplayName);
                    }

                    break;
            }
        }

        return builder.ToImmutable();

        void CheckListColumns(IReadOnlyList<DefinitionListColumn> columns, object row, string listDisplay)
        {
            foreach (var column in columns)
            {
                if (column.Kind == DefinitionFieldKind.List && column.NestedColumns.Count > 0)
                {
                    foreach (var nestedRow in RecordAccess.ReadList(column.Read(row)))
                    {
                        CheckListColumns(column.NestedColumns, nestedRow, listDisplay);
                    }

                    continue;
                }

                var columnValue = column.Read(row);
                if (
                    !column.Optional
                    && column.Kind == DefinitionFieldKind.Reference
                    && FormReferenceChoices.IsEmptyIdentity(columnValue)
                )
                {
                    builder.Add(
                        new DefinitionFormIssue(
                            DefinitionFormIssue.RequiredReference,
                            FormattableString.Invariant(
                                $"Choose an item on every {listDisplay.ToLowerInvariant()} row."
                            )
                        )
                    );
                }
            }
        }
    }
}
