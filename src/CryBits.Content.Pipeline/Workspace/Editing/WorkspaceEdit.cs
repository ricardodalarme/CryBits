using CryBits.Content.Pipeline.Workspace.Documents;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>
/// One typed, reversible modification of a workspace draft.
/// </summary>
/// <remarks>
/// <para>
/// An edit is an immutable command. <see cref="Path"/> names the single document the edit touches and
/// <c>ApplyTo</c> computes the new document value from the current value. The same edit instance can
/// therefore be applied to different drafts and replayed by undo and redo without holding mutable
/// state.
/// </para>
/// <para>
/// Applying an edit validates its shape — empty identities, missing maps, out-of-bounds tiles, invalid
/// chunk coordinates, undefined enum values, and missing current documents — and throws
/// <see cref="ArgumentException"/> when the edit is not applicable. A rejected edit never changes the
/// overlay, the undo stack, the redo stack, or the dirty set.
/// </para>
/// </remarks>
public abstract record WorkspaceEdit
{
    /// <summary>The document this edit modifies.</summary>
    public abstract DocumentPath Path { get; }

    /// <summary>Validates the edit payload before its <see cref="Path"/> is read.</summary>
    /// <remarks>
    /// An edit that carries a required reference overrides this to reject a null payload with an
    /// <see cref="ArgumentNullException"/>. The workspace calls it before touching the path, so a null
    /// payload never surfaces as a <see cref="NullReferenceException"/>.
    /// </remarks>
    internal virtual void Validate()
    {
    }

    /// <summary>Computes the new value of the edited document.</summary>
    /// <param name="context">The current document lookup.</param>
    /// <param name="current">The current value, or <see langword="null"/> when the document is absent.</param>
    /// <returns>The new value, or <see langword="null"/> to remove the document.</returns>
    internal abstract object? ApplyTo(IWorkspaceEditContext context, object? current);
}
