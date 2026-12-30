using System.Collections;
using System.Reflection;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// A copy of a definition with a new identity and texts of its own, so that changing the copy's words
/// leaves the original's alone.
/// </summary>
internal static class DefinitionCopies
{
    public static (Guid Id, List<WorkspaceEdit> Edits) Of(
        object definition,
        ContentType type,
        LocalizationSet texts,
        string name
    )
    {
        var id = Guid.CreateVersion7();
        var edits = new List<WorkspaceEdit>();
        var copy = definition;
        foreach (var property in Editable(definition.GetType()))
        {
            var value = property.GetValue(definition);
            if (property.Name == "Id")
            {
                copy = RecordAccess.SetMember(
                    copy,
                    property.Name,
                    Activator.CreateInstance(typeof(ContentId<>).MakeGenericType(type.RecordType), id)
                );
            }
            else if (property.Name == "Name" && value is LocalizationKey key)
            {
                copy = RecordAccess.SetMember(copy, property.Name, Write(texts, name, "name", edits, key));
            }
            else if (property.Name == "Key" && value is string text)
            {
                copy = RecordAccess.SetMember(copy, property.Name, text + "_copy");
            }
            else if (value is not null && Rewrite(value, texts, edits) is { } rewritten && rewritten != value)
            {
                copy = RecordAccess.SetMember(copy, property.Name, rewritten);
            }
        }

        edits.Add(DefinitionEdit.Add(copy));
        return (id, edits);
    }

    private static LocalizationKey Write(
        LocalizationSet texts,
        string text,
        string suffix,
        List<WorkspaceEdit> edits,
        LocalizationKey source
    )
    {
        var prefix = source.Value.Split('.')[0];
        var (key, edit) = GameText.Write(texts, LocalizationKey.Empty, text, prefix, suffix);
        if (edit is not null)
        {
            edits.Add(edit);
        }

        return key;
    }

    // Gives every text key in a value a new key with the same words.
    private static object Rewrite(object value, LocalizationSet texts, List<WorkspaceEdit> edits)
    {
        if (value is LocalizationKey key)
        {
            return key.IsEmpty || !texts.TryGet(key, out var text) || text.Length == 0
                ? value
                : Write(texts, text, key.Value.Split('.')[^1], edits, key);
        }

        var type = value.GetType();
        if (value is string || type.IsPrimitive || type.IsEnum)
        {
            return value;
        }

        if (value is IEnumerable)
        {
            if (!type.IsGenericType)
            {
                return value;
            }

            var rows = RecordAccess.ReadList(value);
            var next = rows.Select(row => Rewrite(row, texts, edits)).ToArray();
            return next.SequenceEqual(rows)
                ? value
                : RecordAccess.CreateImmutableArray(type.GetGenericArguments()[0], next);
        }

        var result = value;
        foreach (var property in Editable(type))
        {
            if (property.GetValue(result) is { } member && Rewrite(member, texts, edits) is var changed)
            {
                if (!changed.Equals(member))
                {
                    result = RecordAccess.SetMember(result, property.Name, changed);
                }
            }
        }

        return result;
    }

    private static IEnumerable<PropertyInfo> Editable(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(static property =>
                property.GetIndexParameters().Length == 0 && property.SetMethod is { IsPublic: true }
            );
}
