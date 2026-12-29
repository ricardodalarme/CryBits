using CryBits.Core.Results;
using CryBits.Server.Admin.Roles;

namespace CryBits.Server.Admin.Commands;

/// <summary>One administrative command: its name, the permission it needs, and what it does.</summary>
internal abstract class AdminCommandHandler
{
    /// <summary>The name an operator types.</summary>
    public abstract string Name { get; }

    /// <summary>What a requester must hold to run it.</summary>
    public abstract AdminPermission Permission { get; }

    /// <summary>Whether another member of staff must approve the same command within five minutes.</summary>
    public virtual bool IsStrongAction => false;

    /// <summary>Runs the command for an authorized requester.</summary>
    public abstract Task<Result<AdminResult>> RunAsync(AdminCommand command, CancellationToken cancellationToken);
}
