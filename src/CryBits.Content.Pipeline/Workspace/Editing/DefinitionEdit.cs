using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using System.Reflection;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>Makes the typed definition edits for a content type that is only known at run time.</summary>
public static class DefinitionEdit
{
    private static readonly MethodInfo AddMethod = Method(nameof(AddCore));
    private static readonly MethodInfo UpdateMethod = Method(nameof(UpdateCore));
    private static readonly MethodInfo RemoveMethod = Method(nameof(RemoveCore));

    /// <summary>Adds a definition.</summary>
    /// <param name="definition">A content definition record.</param>
    public static WorkspaceEdit Add(object definition) => Invoke(AddMethod, definition.GetType(), [definition]);

    /// <summary>Replaces the definition with the identity.</summary>
    /// <param name="id">The identity being edited.</param>
    /// <param name="definition">The new record.</param>
    public static WorkspaceEdit Update(Guid id, object definition) =>
        Invoke(UpdateMethod, definition.GetType(), [id, definition]);

    /// <summary>Removes a definition.</summary>
    /// <param name="type">The content type.</param>
    /// <param name="id">The identity.</param>
    public static WorkspaceEdit Remove(ContentType type, Guid id)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Invoke(RemoveMethod, type.RecordType, [id]);
    }

    private static WorkspaceEdit Invoke(MethodInfo method, Type type, object[] arguments)
    {
        try
        {
            return (WorkspaceEdit)method.MakeGenericMethod(type).Invoke(null, arguments)!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            throw exception.InnerException;
        }
    }

    private static MethodInfo Method(string name) =>
        typeof(DefinitionEdit).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!;

    private static WorkspaceEdit AddCore<T>(T definition)
        where T : Definition<T> => new AddDefinitionEdit<T>(definition);

    private static WorkspaceEdit UpdateCore<T>(Guid id, T definition)
        where T : Definition<T> => new UpdateDefinitionEdit<T>(new ContentId<T>(id), definition);

    private static WorkspaceEdit RemoveCore<T>(Guid id)
        where T : Definition<T> => new RemoveDefinitionEdit<T>(new ContentId<T>(id));
}
