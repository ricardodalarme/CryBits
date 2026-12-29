using CryBits.Content.Definitions;
using CryBits.Content.Localization;

namespace CryBits.Content.Catalogs;

/// <summary>An id inside a definition that no catalog holds.</summary>
/// <param name="Field">The field that holds it, in the casing of the JSON file.</param>
/// <param name="Target">The definition type the id names.</param>
/// <param name="Id">The missing identity.</param>
public readonly record struct MissingReference(string Field, Type Target, Guid Id);

/// <summary>
/// Checks a definition of a module type: its own rules and the ids it names.
/// </summary>
/// <remarks>
/// The editor and the server use the same walk, so content the editor calls valid also starts. Ids of
/// a module type the set holds no catalog for are not checked: that module is not loaded.
/// </remarks>
public static class ModuleReferences
{
    /// <summary>Follows every record, list and dictionary of a definition to the ids inside it.</summary>
    /// <param name="definition">A definition of a module type.</param>
    /// <param name="content">The catalogs the ids must resolve in.</param>
    /// <returns>Each id that does not exist, in field order.</returns>
    public static IReadOnlyList<MissingReference> FindMissing(object definition, DefinitionSet content)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(content);
        var missing = new List<MissingReference>();
        ContentWalk.Visit(definition, site =>
        {
            if (!ContentWalk.IsDefinitionReference(site.Value, out var target, out var id))
            {
                return true;
            }

            if (content.Knows(target, id) == false)
            {
                missing.Add(new MissingReference(site.Field, target, id));
            }

            return false;
        });
        return missing;
    }

    /// <summary>An empty name, and what a definition that validates itself says is wrong with it.</summary>
    /// <param name="definition">A definition of a module type.</param>
    /// <returns>
    /// Each problem its <see cref="IValidatedDefinition.Validate"/> reports, or the message of what it
    /// threw; empty when there is nothing to report.
    /// </returns>
    public static IReadOnlyList<string> Problems(object definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        string[] unnamed = definition.GetType().GetProperty("Name")?.GetValue(definition)
            is LocalizationKey { IsEmpty: true }
            ? ["field 'name' is empty. Give it a text key."]
            : [];
        return [.. unnamed, .. ProblemsOf(definition)];
    }

    /// <summary>Each problem an <see cref="IValidatedDefinition"/> reports, without checking a name field.</summary>
    /// <param name="value">A definition, effect, condition, or event command.</param>
    /// <returns>
    /// Each problem its <see cref="IValidatedDefinition.Validate"/> reports, or the message of what it
    /// threw; empty when there is nothing to report.
    /// </returns>
    public static IReadOnlyList<string> ProblemsOf(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is not IValidatedDefinition validated)
        {
            return [];
        }

        try
        {
            // Enumerate here: an iterator method runs, and throws, only now.
            return [.. validated.Validate()];
        }
        catch (Exception exception)
        {
            // Module code reading a broken file must not end the editor or the game.
            return [$"its rules could not be checked: {exception.Message}"];
        }
    }
}
