namespace CryBits.Content.Pipeline.Workspace.Serialization;

/// <summary>
/// The stable failure codes of the workspace edit-log codec.
/// </summary>
/// <remarks>
/// The codec is shared by the content service and client so a persisted draft has exactly one
/// definition. The codes describe the edit log itself; a host maps them to its own transport error.
/// </remarks>
public static class WorkspaceEditErrors
{
    /// <summary>The persisted edit log cannot be parsed or replayed.</summary>
    public const string InvalidEditLog = "content.workspace.invalid-edit-log";

    /// <summary>One transport edit message has an unknown kind or an invalid payload.</summary>
    public const string InvalidEditPayload = "content.workspace.invalid-edit-payload";
}
