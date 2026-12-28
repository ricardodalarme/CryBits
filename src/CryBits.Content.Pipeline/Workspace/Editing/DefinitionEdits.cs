using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// Adds one definition to its catalog.
/// </summary>
/// <remarks>
/// The identity must be non-empty and must not already exist in the current draft. The definition
/// value is stored as-is and is never copied or mutated.
/// </remarks>
/// <typeparam name="T">The definition type.</typeparam>
/// <param name="Definition">The definition to add.</param>
public sealed record AddDefinitionEdit<T>(T Definition) : WorkspaceEdit
    where T : Definition<T>
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Definition(Definition.Id);

    /// <inheritdoc />
    internal override void Validate() => ArgumentNullException.ThrowIfNull(Definition);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        if (Definition.Id.IsEmpty)
        {
            throw EditValidation.Reject("An added definition requires a non-empty identity.");
        }

        if (context.TryGetDocument(Path, out _))
        {
            throw EditValidation.Reject(
                FormattableString.Invariant($"The definition '{Definition.Id.Value:D}' already exists.")
            );
        }

        return Definition;
    }
}

/// <summary>
/// Replaces an existing definition with a new value of the same identity.
/// </summary>
/// <typeparam name="T">The definition type.</typeparam>
/// <param name="Id">The identity of the definition to replace.</param>
/// <param name="Definition">The replacement value. Its identity must equal <paramref name="Id"/>.</param>
public sealed record UpdateDefinitionEdit<T>(ContentId<T> Id, T Definition) : WorkspaceEdit
    where T : Definition<T>
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Definition(Id);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        ArgumentNullException.ThrowIfNull(Definition);

        if (Id.IsEmpty)
        {
            throw EditValidation.Reject("An updated definition requires a non-empty identity.");
        }

        if (Definition.Id != Id)
        {
            throw EditValidation.Reject(
                FormattableString.Invariant(
                    $"The replacement definition identity '{Definition.Id.Value:D}' does not match the edited identity '{Id.Value:D}'."
                )
            );
        }

        if (!context.TryGetDocument(Path, out var existing) || existing is not T)
        {
            throw EditValidation.Reject(FormattableString.Invariant($"The definition '{Id.Value:D}' does not exist."));
        }

        return Definition;
    }
}

/// <summary>
/// Removes one definition from its catalog.
/// </summary>
/// <typeparam name="T">The definition type.</typeparam>
/// <param name="Id">The identity of the definition to remove.</param>
public sealed record RemoveDefinitionEdit<T>(ContentId<T> Id) : WorkspaceEdit
    where T : Definition<T>
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Definition(Id);

    /// <inheritdoc />
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current)
    {
        if (Id.IsEmpty)
        {
            throw EditValidation.Reject("A removed definition requires a non-empty identity.");
        }

        if (!context.TryGetDocument(Path, out var existing) || existing is not T)
        {
            throw EditValidation.Reject(FormattableString.Invariant($"The definition '{Id.Value:D}' does not exist."));
        }

        return null;
    }
}
