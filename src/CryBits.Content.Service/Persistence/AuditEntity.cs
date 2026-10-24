namespace CryBits.Content.Service.Persistence;

/// <summary>
/// One audit record of a content-service action.
/// </summary>
/// <remarks>
/// Audit rows are append-only. They record the actor, the action, the revision when applicable, and a
/// small JSON detail document. Secrets and tokens are never written here.
/// </remarks>
public sealed class AuditEntity
{
    /// <summary>The generated row identity.</summary>
    public long Id { get; set; }

    /// <summary>The affected revision, when the action concerns one.</summary>
    public Guid? Revision { get; set; }

    /// <summary>The stable action name, such as <c>publish</c> or <c>promote</c>.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>The authenticated actor.</summary>
    public string Actor { get; set; } = string.Empty;

    /// <summary>When the action happened.</summary>
    public DateTimeOffset At { get; set; }

    /// <summary>A small JSON detail document; it never contains a secret.</summary>
    public string DetailJson { get; set; } = "{}";
}
